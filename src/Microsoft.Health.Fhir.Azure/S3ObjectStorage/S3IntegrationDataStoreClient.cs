// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using EnsureThat;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Azure.IntegrationDataStore;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Exceptions;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Polly;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    /// <summary>
    /// The <c>$import</c> integration data store on the server's S3 object store: reads import sources and writes import
    /// error files. Resource URIs are path-style URIs of the store's bucket (<c>&lt;endpoint&gt;/&lt;bucket&gt;/&lt;key&gt;</c>);
    /// URIs of any other host or bucket are refused with 400 without contacting them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Properties are the object's <c>ETag</c> (as the store returns it, quoted) and <c>Length</c>, as with Blob. Reads use
    /// ranged GETs (<see cref="S3SourceStream"/>). Blocks are staged as hidden objects under
    /// <c>.fhir-staged-blocks/&lt;key&gt;/</c>; a commit writes the object from them (an append commit from the current
    /// object followed by them, since S3 can't append) and then removes every staged block of the object, as Blob discards
    /// uncommitted blocks.
    /// </para>
    /// <para>
    /// S3 has no leases: <see cref="TryAcquireLeaseAsync"/> returns a lease ID without locking the object, and releasing
    /// does nothing. Store failures surface as <see cref="IntegrationDataStoreException"/> with the store's HTTP status
    /// (access denied wrapped in <see cref="InsufficientAccessException"/>, as for Blob); an unreachable store as 503.
    /// </para>
    /// </remarks>
    public sealed class S3IntegrationDataStoreClient : IIntegrationDataStoreClient
    {
        internal const string StagedBlocksPrefix = ".fhir-staged-blocks/";

        private readonly S3ObjectStore _store;
        private readonly IntegrationDataStoreConfiguration _configuration;
        private readonly ILogger<S3IntegrationDataStoreClient> _logger;

        public S3IntegrationDataStoreClient(
            S3ObjectStore store,
            IOptions<IntegrationDataStoreConfiguration> integrationDataStoreConfiguration,
            ILogger<S3IntegrationDataStoreClient> logger)
        {
            EnsureArg.IsNotNull(store, nameof(store));
            EnsureArg.IsNotNull(integrationDataStoreConfiguration?.Value, nameof(integrationDataStoreConfiguration));
            EnsureArg.IsNotNull(logger, nameof(logger));

            _store = store;
            _configuration = integrationDataStoreConfiguration.Value;
            _logger = logger;
        }

        /// <inheritdoc />
        public Stream DownloadResource(Uri resourceUri, long startOffset, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));

            if (InMemoryTestDataSource.IsTestSourceUri(resourceUri))
            {
                return InMemoryTestDataSource.GetStream(startOffset);
            }

            string key = GetObjectKey(resourceUri);
            return new S3SourceStream(_store, key, startOffset, _logger, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<Uri> PrepareResourceAsync(string containerId, string fileName, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNullOrEmpty(containerId, nameof(containerId));
            EnsureArg.IsNotNullOrEmpty(fileName, nameof(fileName));

            string containerError = S3ObjectStore.GetContainerNameError(containerId);
            if (containerError != null)
            {
                throw new IntegrationDataStoreException(containerError, HttpStatusCode.BadRequest);
            }

            string key = containerId + "/" + fileName;
            if (!S3ObjectStore.IsValidObjectKey(key))
            {
                throw new IntegrationDataStoreException(Resources.S3InvalidObjectName, HttpStatusCode.BadRequest);
            }

            try
            {
                await ExecuteWithRetryAsync(
                    async ct =>
                    {
                        await _store.EnsureBucketAsync(ct);
                        return true;
                    },
                    cancellationToken);
            }
            catch (Exception ex) when (TryGetStoreException(ex, "prepare", $"Failed to create container for {containerId}:{fileName}", cancellationToken, out IntegrationDataStoreException storeException))
            {
                throw storeException;
            }

            return _store.GetObjectUri(key);
        }

        /// <inheritdoc />
        public async Task UploadBlockAsync(Uri resourceUri, Stream stream, string blockId, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));
            EnsureArg.IsNotNull(stream, nameof(stream));
            EnsureArg.IsNotNullOrEmpty(blockId, nameof(blockId));

            string stagedBlockKey = GetStagedBlockKey(GetObjectKey(resourceUri), blockId);

            // Buffered once, so every attempt sends the same bytes.
            byte[] content;
            using (var buffer = new MemoryStream())
            {
                await stream.CopyToAsync(buffer, cancellationToken);
                content = buffer.ToArray();
            }

            try
            {
                await ExecuteWithRetryAsync(
                    ct => _store.Client.PutObjectAsync(
                        new PutObjectRequest
                        {
                            BucketName = _store.BucketName,
                            Key = stagedBlockKey,
                            InputStream = new MemoryStream(content, writable: false),
                            UseChunkEncoding = false,
                        },
                        ct),
                    cancellationToken);
            }
            catch (Exception ex) when (TryGetStoreException(ex, "upload block", $"Failed to upload data for {resourceUri}", cancellationToken, out IntegrationDataStoreException storeException))
            {
                throw storeException;
            }
        }

        /// <inheritdoc />
        public async Task CommitAsync(Uri resourceUri, string[] blockIds, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));
            EnsureArg.IsNotNull(blockIds, nameof(blockIds));

            string key = GetObjectKey(resourceUri);

            try
            {
                await ExecuteWithRetryAsync(ct => WriteObjectFromBlocksAsync(key, blockIds, appendToExisting: false, ct), cancellationToken);
            }
            catch (Exception ex) when (TryGetStoreException(ex, "commit", $"Failed to commit for {resourceUri}", cancellationToken, out IntegrationDataStoreException storeException))
            {
                throw storeException;
            }

            await DeleteStagedBlocksAsync(key, cancellationToken);
        }

        /// <inheritdoc />
        public async Task AppendCommitAsync(Uri resourceUri, string[] blockIds, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));
            EnsureArg.IsNotNull(blockIds, nameof(blockIds));

            string key = GetObjectKey(resourceUri);

            try
            {
                await ExecuteWithRetryAsync(ct => WriteObjectFromBlocksAsync(key, blockIds, appendToExisting: true, ct), cancellationToken);
            }
            catch (Exception ex) when (TryGetStoreException(ex, "append commit", $"Failed to append commit for {resourceUri}", cancellationToken, out IntegrationDataStoreException storeException))
            {
                throw storeException;
            }

            await DeleteStagedBlocksAsync(key, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<Dictionary<string, object>> GetPropertiesAsync(Uri resourceUri, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));

            if (InMemoryTestDataSource.IsTestSourceUri(resourceUri))
            {
                return InMemoryTestDataSource.GetProperties();
            }

            string key = GetObjectKey(resourceUri);

            try
            {
                GetObjectMetadataResponse metadata = await ExecuteWithRetryAsync(
                    ct => _store.Client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = _store.BucketName, Key = key }, ct),
                    cancellationToken);

                return new Dictionary<string, object>
                {
                    [IntegrationDataStoreClientConstants.BlobPropertyETag] = metadata.ETag,
                    [IntegrationDataStoreClientConstants.BlobPropertyLength] = metadata.ContentLength,
                };
            }
            catch (Exception ex) when (TryGetStoreException(ex, "get properties", $"Failed to get properties of blob {resourceUri}", cancellationToken, out IntegrationDataStoreException storeException))
            {
                throw storeException;
            }
        }

        /// <inheritdoc />
        public Task<string> TryAcquireLeaseAsync(Uri resourceUri, string proposedLeaseId, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));

            if (InMemoryTestDataSource.IsTestSourceUri(resourceUri))
            {
                return Task.FromResult(InMemoryTestDataSource.AcquireLease());
            }

            if (!_store.TryGetObjectKey(resourceUri, out _))
            {
                _logger.LogInformation("No lease was acquired: the resource URI does not refer to the S3 object store.");
                return Task.FromResult<string>(null);
            }

            // S3 has no leases, so the object is not locked while it is imported; the returned ID only lets the caller pair
            // acquire and release calls as with Blob.
            return Task.FromResult(string.IsNullOrEmpty(proposedLeaseId) ? Guid.NewGuid().ToString("N") : proposedLeaseId);
        }

        /// <inheritdoc />
        public Task TryReleaseLeaseAsync(Uri resourceUri, string leaseId, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));

            // S3 has no leases; nothing was locked.
            return Task.CompletedTask;
        }

        internal static string GetStagedBlockKey(string key, string blockId)
        {
            return GetStagedBlocksPrefix(key) + Convert.ToHexString(Encoding.UTF8.GetBytes(blockId));
        }

        private static string GetStagedBlocksPrefix(string key)
        {
            return StagedBlocksPrefix + key + "/";
        }

        private string GetObjectKey(Uri resourceUri)
        {
            if (!_store.TryGetObjectKey(resourceUri, out string key))
            {
                _logger.LogInformation("The resource URI does not refer to an object in the S3 object store's bucket.");
                throw new IntegrationDataStoreException(Resources.S3ForeignResourceUri, HttpStatusCode.BadRequest);
            }

            return key;
        }

        private async Task<bool> WriteObjectFromBlocksAsync(string key, string[] blockIds, bool appendToExisting, CancellationToken cancellationToken)
        {
            using var upload = new S3MultipartUploadStream(_store.Client, _store.BucketName, key);

            if (appendToExisting)
            {
                try
                {
                    using GetObjectResponse existing = await _store.Client.GetObjectAsync(_store.BucketName, key, cancellationToken);
                    await existing.ResponseStream.CopyToAsync(upload, cancellationToken);
                }
                catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    // Nothing committed yet: the object starts with the new blocks.
                }
            }

            foreach (string blockId in blockIds)
            {
                GetObjectResponse block;
                try
                {
                    block = await _store.Client.GetObjectAsync(_store.BucketName, GetStagedBlockKey(key, blockId), cancellationToken);
                }
                catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new IntegrationDataStoreException(Resources.S3InvalidBlockList, HttpStatusCode.BadRequest);
                }

                using (block)
                {
                    await block.ResponseStream.CopyToAsync(upload, cancellationToken);
                }
            }

            await upload.CompleteAsync(cancellationToken);
            return true;
        }

        /// <summary>
        /// Removes every staged block of an object once it is committed. A failure here only leaves hidden objects behind,
        /// so it is logged and not reported: the commit itself succeeded and must not be repeated.
        /// </summary>
        private async Task DeleteStagedBlocksAsync(string key, CancellationToken cancellationToken)
        {
            try
            {
                var request = new ListObjectsV2Request { BucketName = _store.BucketName, Prefix = GetStagedBlocksPrefix(key) };
                ListObjectsV2Response response;
                do
                {
                    response = await _store.Client.ListObjectsV2Async(request, cancellationToken);
                    foreach (S3Object stagedBlock in response.S3Objects ?? new List<S3Object>())
                    {
                        await _store.Client.DeleteObjectAsync(_store.BucketName, stagedBlock.Key, cancellationToken);
                    }

                    request.ContinuationToken = response.NextContinuationToken;
                }
                while (response.IsTruncated == true && !string.IsNullOrEmpty(response.NextContinuationToken));
            }
            catch (Exception ex) when (ex is AmazonServiceException || S3ObjectStore.IsTransportFailure(ex, cancellationToken))
            {
                _logger.LogWarning("Staged blocks of a committed object could not be removed from the S3 object store ({ExceptionType}).", ex.GetType().Name);
            }
        }

        private Task<T> ExecuteWithRetryAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
        {
            DateTime retryDeadline = _configuration.MaxWaitTimeInSeconds == -1
                ? DateTime.MaxValue
                : DateTime.UtcNow.AddSeconds(_configuration.MaxWaitTimeInSeconds);

            return Policy
                .Handle<Exception>(ex => S3ObjectStore.IsTransient(ex, cancellationToken) && DateTime.UtcNow < retryDeadline)
                .WaitAndRetryAsync(
                    retryCount: _configuration.MaxRetryCount,
                    sleepDurationProvider: _ => TimeSpan.FromSeconds(_configuration.RetryInternalInSecondes))
                .ExecuteAsync(action, cancellationToken);
        }

        private bool TryGetStoreException(Exception exception, string operation, string message, CancellationToken cancellationToken, out IntegrationDataStoreException storeException)
        {
            if (S3ObjectStore.TryGetServiceStatusCode(exception, out HttpStatusCode statusCode))
            {
                string errorCode = (exception as AmazonServiceException)?.ErrorCode;
                Exception finalException = exception;

                // As for Blob, access failures get a specific type so that they are recognized as non-actionable.
                if (statusCode == HttpStatusCode.Forbidden || string.Equals(errorCode, "AccessDenied", StringComparison.OrdinalIgnoreCase))
                {
                    finalException = new InsufficientAccessException(message, exception);
                }

                _logger.LogInformation("The S3 object store answered the {Operation} request with status {StatusCode} ({ErrorCode}).", operation, (int)statusCode, errorCode);
                storeException = new IntegrationDataStoreException(finalException, statusCode);
                return true;
            }

            if (S3ObjectStore.IsTransportFailure(exception, cancellationToken))
            {
                _logger.LogWarning("The S3 object store could not be reached for the {Operation} request ({ExceptionType}).", operation, exception.GetType().Name);
                storeException = new IntegrationDataStoreException(Resources.S3ObjectStoreUnreachable, HttpStatusCode.ServiceUnavailable);
                return true;
            }

            storeException = null;
            return false;
        }
    }
}
