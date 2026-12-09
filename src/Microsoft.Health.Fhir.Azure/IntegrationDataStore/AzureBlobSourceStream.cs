// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using EnsureThat;
using Microsoft.Extensions.Logging;
using Microsoft.IO;
using Polly;

namespace Microsoft.Health.Fhir.Azure.IntegrationDataStore
{
    public class AzureBlobSourceStream : Stream
    {
        private const int BlobSizeThresholdWarningInBytes = 1000000; // 1MB threshold.
        private const int DefaultConcurrentCount = 3;
        public const int DefaultBlockBufferSize = 8 * 1024 * 1024;

        private static readonly RecyclableMemoryStreamManager MemoryStreamManager = new RecyclableMemoryStreamManager(
            new RecyclableMemoryStreamManager.Options
            {
                MaximumSmallPoolFreeBytes = DefaultBlockBufferSize * DefaultConcurrentCount,
            });

        private readonly Func<Task<BlobClient>> _blobClientFactory;
        private readonly ILogger _logger;
        private readonly CancellationTokenSource _disposeCts;
        private readonly CancellationToken _disposeToken;
        private readonly Queue<Task<Stream>> _downloadTasks = new Queue<Task<Stream>>();

        private long _startOffset;
        private long _position;
        private long _totalLength = -1;
        private volatile BlobClient _blobClient;
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="AzureBlobSourceStream"/> class.
        /// </summary>
        /// <param name="blobClientFactory">Factory that creates an authorized <see cref="BlobClient"/>.</param>
        /// <param name="startOffset">Optional starting byte offset within the blob.</param>
        /// <param name="logger">The logger.</param>
        public AzureBlobSourceStream(Func<Task<BlobClient>> blobClientFactory, long? startOffset, ILogger logger)
            : this(blobClientFactory, startOffset, logger, CancellationToken.None)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AzureBlobSourceStream"/> class.
        /// </summary>
        /// <param name="blobClientFactory">Factory that creates an authorized <see cref="BlobClient"/>.</param>
        /// <param name="startOffset">Optional starting byte offset within the blob.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="cancellationToken">A cancellation token that cancels in-flight blob operations.</param>
        public AzureBlobSourceStream(Func<Task<BlobClient>> blobClientFactory, long? startOffset, ILogger logger, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(blobClientFactory, nameof(blobClientFactory));
            EnsureArg.IsNotNull(logger, nameof(logger));

            _blobClientFactory = blobClientFactory;
            _startOffset = startOffset ?? 0;
            _position = _startOffset;
            _logger = logger;
            _disposeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _disposeToken = _disposeCts.Token;
        }

        public int ConcurrentCount
        {
            get;
            set;
        }

        = DefaultConcurrentCount;

        public int BlockBufferSize
        {
            get;
            set;
        }

        = DefaultBlockBufferSize;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

#pragma warning disable CA1065 // Do not raise exceptions in unexpected locations
        public override long Length => throw new NotImplementedException();
#pragma warning restore CA1065 // Do not raise exceptions in unexpected locations

        public override long Position
        {
            get
            {
                return _position;
            }

            set => throw new NotImplementedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ValidateBufferArguments(buffer, offset, count);
            _disposeToken.ThrowIfCancellationRequested();

            if (count == 0)
            {
                return 0;
            }

            int totalBytesRead = 0;
            InitializeBlobClientAndLength();

            while (count > 0)
            {
                _disposeToken.ThrowIfCancellationRequested();
                EnqueuePrefetchTasks();

                if (_downloadTasks.Count > 0)
                {
                    Task<Stream> downloadTask = _downloadTasks.Peek();
                    Stream contentStream = downloadTask.GetAwaiter().GetResult();

                    int bytesRead = contentStream.Read(buffer, offset, count);
                    if (bytesRead == 0)
                    {
                        contentStream.Dispose();
                        _downloadTasks.Dequeue();
                        continue;
                    }

                    totalBytesRead += bytesRead;
                    _position += bytesRead;
                    offset += bytesRead;
                    count -= bytesRead;
                }
                else
                {
                    break;
                }
            }

            return totalBytesRead;
        }

        public override void Flush()
        {
            throw new NotImplementedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotImplementedException();
        }

        public override void SetLength(long value)
        {
            throw new NotImplementedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotImplementedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (disposing)
            {
                try
                {
                    _disposeCts.Cancel();
                }
                finally
                {
                    while (_downloadTasks.Count > 0)
                    {
                        _ = _downloadTasks.Dequeue().ContinueWith(
                            static t =>
                            {
                                if (t.IsCompletedSuccessfully)
                                {
                                    t.Result.Dispose();
                                }
                                else if (t.IsFaulted)
                                {
                                    _ = t.Exception;
                                }
                            },
                            CancellationToken.None,
                            TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default);
                    }

                    _disposeCts.Dispose();
                }
            }

            base.Dispose(disposing);
        }

        private void EnqueuePrefetchTasks()
        {
            while (_downloadTasks.Count < ConcurrentCount && _startOffset < _totalLength)
            {
                long offset = _startOffset;
                long length = Math.Min(_totalLength - _startOffset, BlockBufferSize);
                if (length <= 0)
                {
                    break;
                }

                _startOffset += length;
                _downloadTasks.Enqueue(DownloadBlobAsync(offset, length));
            }
        }

        private async Task<Stream> DownloadBlobAsync(long offset, long length)
        {
            return await Policy.Handle<RequestFailedException>()
                    .WaitAndRetryAsync(
                        retryCount: 3,
                        sleepDurationProvider: (retryCount) => TimeSpan.FromSeconds(5 * (retryCount - 1)),
                        onRetryAsync: async (exception, retryCount) =>
                        {
                            _logger.LogWarning(exception, "Error while download blobs.");

                            await RefreshBlobClientAsync();
                        })
                    .ExecuteAsync(ct => DownloadDataFunc(offset, length, ct), _disposeToken);
        }

        private void InitializeBlobClientAndLength()
        {
            if (_blobClient == null)
            {
                _blobClient = _blobClientFactory().GetAwaiter().GetResult();
            }

            if (_totalLength < 0)
            {
                _totalLength = _blobClient.GetProperties(cancellationToken: _disposeToken).Value.ContentLength;
            }
        }

        private async Task RefreshBlobClientAsync()
        {
            _blobClient = await _blobClientFactory();
        }

        private async Task<Stream> DownloadDataFunc(long offset, long length, CancellationToken cancellationToken)
        {
            var options = new BlobDownloadOptions { Range = new HttpRange(offset, length) };

            Response<BlobDownloadStreamingResult> response = await _blobClient.DownloadStreamingAsync(options, cancellationToken);
            using BlobDownloadStreamingResult downloadResult = response.Value;

            // Stream is returned to the caller, which disposes it after draining or on stream disposal.
            var stream = MemoryStreamManager.GetStream(nameof(AzureBlobSourceStream), length);
            try
            {
                await downloadResult.Content.CopyToAsync(stream, cancellationToken);
                stream.Position = 0;
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }

            if (stream.Length >= BlobSizeThresholdWarningInBytes)
            {
                _logger.LogInformation(
                    "{Origin} - MemoryWatch - Heavy blob downloaded. Blob size: {BlobSize}. Current memory in use: {MemoryInUse}.",
                    nameof(AzureBlobSourceStream),
                    stream.Length,
                    GC.GetTotalMemory(forceFullCollection: false));
            }

            return stream;
        }
    }
}
