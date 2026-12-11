// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using EnsureThat;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    /// <summary>
    /// The server's S3-compatible object store (SeaweedFS on Azure Local): one bucket, with each export or import
    /// container as a key prefix (<c>&lt;container&gt;/&lt;file&gt;</c>) and anonymization configuration under
    /// <c>anonymization/</c>. Objects are addressed path-style, <c>&lt;endpoint&gt;/&lt;bucket&gt;/&lt;key&gt;</c>.
    /// </summary>
    /// <remarks>
    /// Owns one <see cref="IAmazonS3"/> client, signed with the access keys from <see cref="S3ObjectStorageOptions"/>
    /// (Signature V4, region <c>us-east-1</c>). TLS uses the platform trust store, so the site CA comes from
    /// <c>SSL_CERT_FILE</c>; certificate validation is never relaxed. No Azure client or credential is used, and the
    /// endpoint can't be redirected by AWS environment settings.
    /// </remarks>
    public sealed class S3ObjectStore : IDisposable
    {
        /// <summary>
        /// The size of each multipart-upload part and of each ranged read, as the Azure Blob implementation uses for reads.
        /// </summary>
        public const int PartSizeInBytes = 8 * 1024 * 1024;

        /// <summary>
        /// The S3 signing region. SeaweedFS accepts any region; the AWS SDK needs one to sign.
        /// </summary>
        public const string AuthenticationRegion = "us-east-1";

        private const int MaxObjectKeyBytes = 1024;

        private readonly string _endpointBase;
        private readonly bool _ownsClient;

        /// <summary>
        /// Initializes a new instance of the <see cref="S3ObjectStore"/> class.
        /// </summary>
        /// <param name="options">The validated store settings.</param>
        /// <param name="client">The S3 client; disposed with the store when <paramref name="ownsClient"/> is true.</param>
        /// <param name="ownsClient">Whether the store disposes the client.</param>
        public S3ObjectStore(S3ObjectStorageOptions options, IAmazonS3 client, bool ownsClient = true)
        {
            EnsureArg.IsNotNull(options, nameof(options));
            EnsureArg.IsNotNull(client, nameof(client));

            Endpoint = options.Endpoint;
            BucketName = options.BucketName;
            Client = client;
            _ownsClient = ownsClient;
            _endpointBase = options.Endpoint.GetLeftPart(UriPartial.Authority);
        }

        /// <summary>
        /// Gets the S3 client.
        /// </summary>
        public IAmazonS3 Client { get; }

        /// <summary>
        /// Gets the bucket name.
        /// </summary>
        public string BucketName { get; }

        /// <summary>
        /// Gets the store endpoint.
        /// </summary>
        public Uri Endpoint { get; }

        /// <summary>
        /// Creates the S3 client for the store: path-style addressing, Signature V4 with the configured access keys,
        /// and checksums only where the S3 API requires them (S3-compatible stores differ in their support for the
        /// newer default integrity checksums).
        /// </summary>
        /// <param name="options">The validated store settings.</param>
        /// <param name="httpClientFactory">
        /// An optional transport factory. Production leaves it unset, so the SDK's default <see cref="HttpClient"/> is used.
        /// </param>
        /// <returns>The client.</returns>
        public static IAmazonS3 CreateClient(S3ObjectStorageOptions options, HttpClientFactory httpClientFactory = null)
        {
            EnsureArg.IsNotNull(options, nameof(options));

            var config = new AmazonS3Config
            {
                ServiceURL = options.Endpoint.GetLeftPart(UriPartial.Authority),
                ForcePathStyle = true,
                AuthenticationRegion = AuthenticationRegion,
                IgnoreConfiguredEndpointUrls = true,
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
                DisableLogging = true,
            };

            if (httpClientFactory != null)
            {
                config.HttpClientFactory = httpClientFactory;
            }

            return new AmazonS3Client(new BasicAWSCredentials(options.AccessKeyId, options.SecretAccessKey), config);
        }

        /// <summary>
        /// Gets the path-style URI of an object, with each key segment percent-encoded.
        /// </summary>
        /// <param name="key">The object key.</param>
        /// <returns>The object URI.</returns>
        public Uri GetObjectUri(string key)
        {
            EnsureArg.IsNotNull(key, nameof(key));

            string escapedKey = string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
            return new Uri($"{_endpointBase}/{BucketName}/{escapedKey}");
        }

        /// <summary>
        /// Gets the object key a URI refers to, when the URI is a path-style URI of this store and bucket.
        /// </summary>
        /// <param name="uri">The URI.</param>
        /// <param name="key">The unescaped object key.</param>
        /// <returns>True when the URI refers to an object in this store's bucket with a valid key.</returns>
        public bool TryGetObjectKey(Uri uri, out string key)
        {
            key = null;
            if (uri == null
                || !uri.IsAbsoluteUri
                || !string.Equals(uri.Scheme, Endpoint.Scheme, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(uri.IdnHost, Endpoint.IdnHost, StringComparison.OrdinalIgnoreCase)
                || uri.Port != Endpoint.Port)
            {
                return false;
            }

            string bucketPrefix = "/" + BucketName + "/";
            string path = uri.AbsolutePath;
            if (!path.StartsWith(bucketPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            string candidate = Uri.UnescapeDataString(path[bucketPrefix.Length..]);
            if (!IsValidObjectKey(candidate))
            {
                return false;
            }

            key = candidate;
            return true;
        }

        /// <summary>
        /// Checks that the bucket exists and creates it when it is missing. Called when a destination is connected or
        /// prepared (as the Blob implementation creates its container), never for each write.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A task.</returns>
        public async Task EnsureBucketAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Client.HeadBucketAsync(new HeadBucketRequest { BucketName = BucketName }, cancellationToken);
                return;
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Missing: create it below.
            }

            try
            {
                await Client.PutBucketAsync(new PutBucketRequest { BucketName = BucketName }, cancellationToken);
            }
            catch (AmazonS3Exception ex) when (
                string.Equals(ex.ErrorCode, "BucketAlreadyOwnedByYou", StringComparison.Ordinal)
                || string.Equals(ex.ErrorCode, "BucketAlreadyExists", StringComparison.Ordinal))
            {
                // Created concurrently by another instance.
            }
        }

        /// <summary>
        /// Checks an object key: not empty, at most 1,024 UTF-8 bytes, and without <c>.</c> or <c>..</c> segments, which URIs
        /// would normalize to another key.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>True when the key is usable.</returns>
        public static bool IsValidObjectKey(string key)
        {
            if (string.IsNullOrEmpty(key) || System.Text.Encoding.UTF8.GetByteCount(key) > MaxObjectKeyBytes)
            {
                return false;
            }

            return !key.Split('/').Any(segment => segment == "." || segment == "..");
        }

        /// <summary>
        /// Gets the error message for a container name that the Azure Blob implementation would reject, so both
        /// implementations accept the same names: 3 to 63 lower-case letters, digits and single hyphens, starting and
        /// ending with a letter or digit.
        /// </summary>
        /// <param name="containerName">The container name.</param>
        /// <returns>The error message, or <c>null</c> when the name is valid.</returns>
        public static string GetContainerNameError(string containerName)
        {
            if (string.IsNullOrEmpty(containerName) || containerName.Length < 3 || containerName.Length > 63)
            {
                return Resources.S3InvalidResourceNameLength;
            }

            bool valid = IsLowerLetterOrDigit(containerName[0])
                && IsLowerLetterOrDigit(containerName[^1])
                && containerName.All(c => IsLowerLetterOrDigit(c) || c == '-')
                && !containerName.Contains("--", StringComparison.Ordinal);

            return valid ? null : Resources.S3InvalidResourceNameCharacters;
        }

        /// <summary>
        /// Gets the HTTP status of an error response from the store.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="statusCode">The status code.</param>
        /// <returns>True when the store answered with an error status.</returns>
        public static bool TryGetServiceStatusCode(Exception exception, out HttpStatusCode statusCode)
        {
            if (exception is AmazonServiceException serviceException && (int)serviceException.StatusCode >= 100)
            {
                statusCode = serviceException.StatusCode;
                return true;
            }

            statusCode = default;
            return false;
        }

        /// <summary>
        /// Gets whether a failure means that the store could not be reached or did not answer (connection, DNS, TLS or
        /// timeout), as opposed to an error response or a cancellation requested by the caller.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="cancellationToken">The caller's cancellation token.</param>
        /// <returns>True for a transport failure.</returns>
        public static bool IsTransportFailure(Exception exception, CancellationToken cancellationToken)
        {
            if (exception == null || TryGetServiceStatusCode(exception, out _))
            {
                return false;
            }

            if (exception is OperationCanceledException)
            {
                return !cancellationToken.IsCancellationRequested;
            }

            return exception is HttpRequestException
                || (exception is IOException && exception is not FileNotFoundException && exception is not DirectoryNotFoundException)
                || exception is SocketException
                || exception is TimeoutException
                || exception is AmazonServiceException
                || exception is AmazonClientException
                || (exception is AggregateException aggregate && aggregate.InnerExceptions.Any(inner => IsTransportFailure(inner, cancellationToken)));
        }

        /// <summary>
        /// Gets whether a failure is worth retrying: transport failures, throttling and server errors.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="cancellationToken">The caller's cancellation token; a requested cancellation is never retried.</param>
        /// <returns>True when retrying may succeed.</returns>
        public static bool IsTransient(Exception exception, CancellationToken cancellationToken)
        {
            if (TryGetServiceStatusCode(exception, out HttpStatusCode statusCode))
            {
                return (int)statusCode >= 500 || statusCode == HttpStatusCode.TooManyRequests || statusCode == HttpStatusCode.RequestTimeout;
            }

            return IsTransportFailure(exception, cancellationToken);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_ownsClient)
            {
                Client.Dispose();
            }
        }

        private static bool IsLowerLetterOrDigit(char c)
        {
            return char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c);
        }
    }
}
