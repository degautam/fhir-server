// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3.Model;
using EnsureThat;
using Microsoft.Extensions.Logging;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.IO;
using Polly;
using Polly.Retry;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    /// <summary>
    /// A read-only stream over an S3 object from a start offset, read with ranged GETs of at most
    /// <see cref="S3ObjectStore.PartSizeInBytes"/> bytes, up to three at a time, as <c>AzureBlobSourceStream</c> reads blobs.
    /// </summary>
    /// <remarks>
    /// The object length is read once (HEAD) when reading starts. Store failures surface as
    /// <see cref="IntegrationDataStoreException"/>: access denied and missing objects with the messages the import
    /// processing job reports for Blob, other errors with the store's status, and an unreachable store as 503.
    /// </remarks>
    public sealed class S3SourceStream : Stream
    {
        private const int BlobSizeThresholdWarningInBytes = 1000000;
        private const int DefaultConcurrentCount = 3;
        private const int DownloadRetryCount = 3;

        private readonly S3ObjectStore _store;
        private readonly string _key;
        private readonly ILogger _logger;
        private readonly CancellationToken _cancellationToken;
        private readonly RecyclableMemoryStreamManager _recyclableMemoryStreamManager = new RecyclableMemoryStreamManager();
        private readonly Queue<Task<Stream>> _downloadTasks = new Queue<Task<Stream>>();
        private long _nextOffset;
        private long _position;
        private long? _objectLength;

        public S3SourceStream(S3ObjectStore store, string key, long startOffset, ILogger logger, CancellationToken cancellationToken = default)
        {
            EnsureArg.IsNotNull(store, nameof(store));
            EnsureArg.IsNotNullOrEmpty(key, nameof(key));
            EnsureArg.IsGte(startOffset, 0, nameof(startOffset));
            EnsureArg.IsNotNull(logger, nameof(logger));

            _store = store;
            _key = key;
            _nextOffset = startOffset;
            _position = startOffset;
            _logger = logger;
            _cancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets or sets how many ranges are downloaded at the same time.
        /// </summary>
        public int ConcurrentCount { get; set; } = DefaultConcurrentCount;

        /// <summary>
        /// Gets or sets the length of each ranged read.
        /// </summary>
        public int BlockBufferSize { get; set; } = S3ObjectStore.PartSizeInBytes;

        /// <summary>
        /// Gets or sets the delay unit between download retries (the retries wait 0, 1 and 2 units).
        /// </summary>
        public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int totalBytesRead = 0;

            if (_objectLength == null)
            {
                _objectLength = await GetObjectLengthAsync();
            }

            while (buffer.Length > 0)
            {
                StartDownloads();

                if (_downloadTasks.Count == 0)
                {
                    break;
                }

                Stream content = await _downloadTasks.Peek();
                int bytesRead = await content.ReadAsync(buffer, cancellationToken);
                if (bytesRead == 0)
                {
                    await content.DisposeAsync();
                    _downloadTasks.Dequeue().Dispose();
                    continue;
                }

                totalBytesRead += bytesRead;
                buffer = buffer.Slice(bytesRead);
            }

            _position += totalBytesRead;
            return totalBytesRead;
        }

        public override void Flush()
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                while (_downloadTasks.Count > 0)
                {
                    Task<Stream> task = _downloadTasks.Dequeue();
                    if (task.IsCompletedSuccessfully)
                    {
                        task.Result.Dispose();
                    }
                }
            }

            base.Dispose(disposing);
        }

        private void StartDownloads()
        {
            while (_downloadTasks.Count < ConcurrentCount && _nextOffset < _objectLength)
            {
                long length = Math.Min(_objectLength.Value - _nextOffset, BlockBufferSize);
                _downloadTasks.Enqueue(DownloadRangeAsync(_nextOffset, length));
                _nextOffset += length;
            }
        }

        private async Task<long> GetObjectLengthAsync()
        {
            try
            {
                GetObjectMetadataResponse metadata = await CreateRetryPolicy().ExecuteAsync(
                    () => _store.Client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = _store.BucketName, Key = _key }, _cancellationToken));
                return metadata.ContentLength;
            }
            catch (Exception ex) when (TryGetIntegrationDataStoreException(ex, out IntegrationDataStoreException storeException))
            {
                throw storeException;
            }
        }

        private async Task<Stream> DownloadRangeAsync(long offset, long length)
        {
            try
            {
                return await CreateRetryPolicy().ExecuteAsync(() => DownloadRangeCoreAsync(offset, length));
            }
            catch (Exception ex) when (TryGetIntegrationDataStoreException(ex, out IntegrationDataStoreException storeException))
            {
                throw storeException;
            }
        }

        private async Task<Stream> DownloadRangeCoreAsync(long offset, long length)
        {
            var stream = new RecyclableMemoryStream(_recyclableMemoryStreamManager, tag: nameof(S3SourceStream));
            try
            {
                using GetObjectResponse response = await _store.Client.GetObjectAsync(
                    new GetObjectRequest
                    {
                        BucketName = _store.BucketName,
                        Key = _key,
                        ByteRange = new ByteRange(offset, offset + length - 1),
                    },
                    _cancellationToken);

                await response.ResponseStream.CopyToAsync(stream, _cancellationToken);
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }

            stream.Position = 0;
            if (stream.Length >= BlobSizeThresholdWarningInBytes)
            {
                _logger.LogInformation(
                    "{Origin} - MemoryWatch - Heavy blob downloaded. Blob size: {BlobSize}. Current memory in use: {MemoryInUse}.",
                    nameof(S3SourceStream),
                    stream.Length,
                    GC.GetTotalMemory(forceFullCollection: false));
            }

            return stream;
        }

        private AsyncRetryPolicy CreateRetryPolicy()
        {
            return Policy
                .Handle<Exception>(ex => S3ObjectStore.IsTransient(ex, _cancellationToken))
                .WaitAndRetryAsync(
                    retryCount: DownloadRetryCount,
                    sleepDurationProvider: retryCount => RetryDelay * (retryCount - 1),
                    onRetry: (exception, _) => _logger.LogWarning("Error while downloading an object from the S3 object store ({ExceptionType}); retrying.", exception.GetType().Name));
        }

        private bool TryGetIntegrationDataStoreException(Exception exception, out IntegrationDataStoreException storeException)
        {
            if (S3ObjectStore.TryGetServiceStatusCode(exception, out HttpStatusCode statusCode))
            {
                storeException = statusCode switch
                {
                    HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => new IntegrationDataStoreException(Resources.S3ImportSourceUnauthorized, HttpStatusCode.BadRequest),
                    HttpStatusCode.NotFound => new IntegrationDataStoreException(Resources.S3ImportSourceNotFound, HttpStatusCode.BadRequest),
                    _ => new IntegrationDataStoreException(exception, statusCode),
                };

                _logger.LogWarning("The S3 object store rejected an import read with status {StatusCode}.", (int)statusCode);
                return true;
            }

            if (S3ObjectStore.IsTransportFailure(exception, _cancellationToken))
            {
                _logger.LogWarning("The S3 object store could not be reached for an import read ({ExceptionType}).", exception.GetType().Name);
                storeException = new IntegrationDataStoreException(Resources.S3ObjectStoreUnreachable, HttpStatusCode.ServiceUnavailable);
                return true;
            }

            storeException = null;
            return false;
        }
    }
}
