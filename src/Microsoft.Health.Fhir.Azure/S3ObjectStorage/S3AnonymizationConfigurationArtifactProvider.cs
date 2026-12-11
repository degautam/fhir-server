// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using EnsureThat;
using Microsoft.Extensions.Logging;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.Models;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    /// <summary>
    /// Fetches the anonymization configuration of a de-identified <c>$export</c> from the server's S3 object store, where it
    /// is the object <c>anonymization/&lt;name&gt;</c> (the Blob implementation reads the blob <c>&lt;name&gt;</c> of the
    /// container <c>anonymization</c>).
    /// </summary>
    /// <remarks>
    /// Behaves as the Blob implementation: a configuration over 1 MB is refused from its metadata, before it is downloaded;
    /// a missing one raises <see cref="FileNotFoundException"/>; with an ETag, the download is conditional (<c>If-Match</c>)
    /// and a mismatch raises <see cref="AnonymizationConfigurationFetchException"/>. Configuration collections from a
    /// container registry are not available with the S3 store (container registry features are turned off on Azure
    /// Local), so no registry is contacted.
    /// </remarks>
    public sealed class S3AnonymizationConfigurationArtifactProvider : IArtifactProvider
    {
        /// <summary>
        /// The key prefix of anonymization configurations in the bucket.
        /// </summary>
        public const string AnonymizationPrefix = "anonymization/";

        private const long MaxConfigurationSizeInBytes = 1 * 1024 * 1024;

        private readonly S3ObjectStore _store;
        private readonly ILogger<S3AnonymizationConfigurationArtifactProvider> _logger;

        public S3AnonymizationConfigurationArtifactProvider(S3ObjectStore store, ILogger<S3AnonymizationConfigurationArtifactProvider> logger)
        {
            EnsureArg.IsNotNull(store, nameof(store));
            EnsureArg.IsNotNull(logger, nameof(logger));

            _store = store;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task FetchAsync(ExportJobRecord exportJobRecord, Stream targetStream, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(exportJobRecord, nameof(exportJobRecord));
            EnsureArg.IsNotNullOrEmpty(exportJobRecord.AnonymizationConfigurationLocation, nameof(exportJobRecord.AnonymizationConfigurationLocation));
            EnsureArg.IsNotNull(targetStream, nameof(targetStream));

            if (!string.IsNullOrEmpty(exportJobRecord.AnonymizationConfigurationCollectionReference))
            {
                throw new AnonymizationConfigurationFetchException(Resources.S3AnonymizationCollectionNotSupported);
            }

            string configName = exportJobRecord.AnonymizationConfigurationLocation;
            string eTag = AddDoubleQuotesIfMissing(exportJobRecord.AnonymizationConfigurationFileETag);
            string key = AnonymizationPrefix + configName;
            if (!S3ObjectStore.IsValidObjectKey(key))
            {
                throw new FileNotFoundException(message: string.Format(CultureInfo.InvariantCulture, Resources.AnonymizationConfigurationNotFound, configName));
            }

            try
            {
                GetObjectMetadataResponse metadata;
                try
                {
                    metadata = await _store.Client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = _store.BucketName, Key = key }, cancellationToken);
                }
                catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new FileNotFoundException(message: string.Format(CultureInfo.InvariantCulture, Resources.AnonymizationConfigurationNotFound, configName));
                }

                if (metadata.ContentLength > MaxConfigurationSizeInBytes)
                {
                    throw new AnonymizationConfigurationFetchException(Resources.AnonymizationConfigurationTooLarge);
                }

                var request = new GetObjectRequest { BucketName = _store.BucketName, Key = key };
                if (string.IsNullOrEmpty(eTag))
                {
                    await DownloadAsync(request, targetStream, cancellationToken);
                }
                else
                {
                    request.EtagToMatch = eTag;
                    try
                    {
                        await DownloadAsync(request, targetStream, cancellationToken);
                    }
                    catch (AmazonS3Exception ex)
                    {
                        throw new AnonymizationConfigurationFetchException(ex.Message, ex);
                    }
                }
            }
            catch (Exception ex) when (S3ObjectStore.IsTransportFailure(ex, cancellationToken))
            {
                // The exception text can name the endpoint, so it is not passed on.
                _logger.LogWarning("The S3 object store could not be reached for the anonymization configuration ({ExceptionType}).", ex.GetType().Name);
                throw new AnonymizationConfigurationFetchException(Resources.S3ObjectStoreUnreachable);
            }
        }

        private async Task DownloadAsync(GetObjectRequest request, Stream targetStream, CancellationToken cancellationToken)
        {
            using GetObjectResponse response = await _store.Client.GetObjectAsync(request, cancellationToken);
            await response.ResponseStream.CopyToAsync(targetStream, cancellationToken);
        }

        private static string AddDoubleQuotesIfMissing(string eTag)
        {
            if (string.IsNullOrWhiteSpace(eTag) || eTag.StartsWith("\"", StringComparison.Ordinal))
            {
                return eTag;
            }

            return $"\"{eTag}\"";
        }
    }
}
