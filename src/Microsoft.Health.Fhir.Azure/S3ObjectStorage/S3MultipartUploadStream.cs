// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using EnsureThat;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    /// <summary>
    /// A write-only stream that stores what is written as one S3 object when <see cref="CompleteAsync"/> is called,
    /// as a Blob block-upload stream commits its block list. Up to one part of data is buffered: an object that fits
    /// in one part is written with a single PUT, a larger one with a multipart upload whose parts (all but the last)
    /// are <see cref="S3ObjectStore.PartSizeInBytes"/> long. A failed or abandoned multipart upload is aborted, so no
    /// incomplete upload is left behind. Nothing is visible in the bucket until the upload completes.
    /// </summary>
    internal sealed class S3MultipartUploadStream : Stream
    {
        private readonly IAmazonS3 _client;
        private readonly string _bucketName;
        private readonly string _key;
        private readonly int _partSize;
        private readonly List<PartETag> _parts = new List<PartETag>();
        private MemoryStream _buffer;
        private string _uploadId;
        private long _length;
        private bool _completed;
        private bool _aborted;
        private bool _disposed;

        public S3MultipartUploadStream(IAmazonS3 client, string bucketName, string key, int partSize = S3ObjectStore.PartSizeInBytes)
        {
            EnsureArg.IsNotNull(client, nameof(client));
            EnsureArg.IsNotNullOrEmpty(bucketName, nameof(bucketName));
            EnsureArg.IsNotNullOrEmpty(key, nameof(key));

            // S3 requires every part except the last to be at least 5 MiB.
            EnsureArg.IsGte(partSize, 5 * 1024 * 1024, nameof(partSize));

            _client = client;
            _bucketName = bucketName;
            _key = key;
            _partSize = partSize;
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => !_completed && !_aborted && !_disposed;

        /// <summary>
        /// Gets the number of bytes written so far.
        /// </summary>
        public override long Length => _length;

        public override long Position
        {
            get => _length;
            set => throw new NotSupportedException();
        }

        /// <summary>
        /// Gets whether a multipart upload was started.
        /// </summary>
        internal bool IsMultipart => _uploadId != null;

        public override void Write(byte[] buffer, int offset, int count)
        {
            WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty)
            {
                return;
            }

            EnsureWritable();

            while (!buffer.IsEmpty)
            {
                _buffer ??= new MemoryStream();
                int count = (int)Math.Min(buffer.Length, _partSize - _buffer.Length);
                _buffer.Write(buffer.Span.Slice(0, count));
                buffer = buffer.Slice(count);
                _length += count;

                if (_buffer.Length >= _partSize)
                {
                    await UploadPartAsync(isLastPart: false, cancellationToken);
                }
            }
        }

        /// <summary>
        /// Data is buffered until a part is full or the upload completes: S3 parts can't be smaller than 5 MiB.
        /// </summary>
        public override void Flush()
        {
        }

        /// <summary>
        /// Stores the object: one PUT, or the last part and the completion of the multipart upload.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The ETag of the stored object.</returns>
        public async Task<string> CompleteAsync(CancellationToken cancellationToken)
        {
            EnsureWritable();

            try
            {
                if (_uploadId == null)
                {
                    using MemoryStream content = CreatePartContent();
                    PutObjectResponse response = await _client.PutObjectAsync(
                        new PutObjectRequest
                        {
                            BucketName = _bucketName,
                            Key = _key,
                            InputStream = content,
                            AutoCloseStream = false,
                            UseChunkEncoding = false,
                        },
                        cancellationToken);

                    _completed = true;
                    return response.ETag;
                }

                if (_buffer != null && _buffer.Length > 0)
                {
                    await UploadPartAsync(isLastPart: true, cancellationToken);
                }

                CompleteMultipartUploadResponse completeResponse = await _client.CompleteMultipartUploadAsync(
                    new CompleteMultipartUploadRequest
                    {
                        BucketName = _bucketName,
                        Key = _key,
                        UploadId = _uploadId,
                        PartETags = new List<PartETag>(_parts),
                    },
                    cancellationToken);

                _completed = true;
                return completeResponse.ETag;
            }
            catch (Exception)
            {
                await AbortAsync();
                throw;
            }
        }

        /// <summary>
        /// Aborts the multipart upload, if one was started and not completed. Best effort: the failure that caused the
        /// abort is what the caller sees.
        /// </summary>
        /// <returns>A task.</returns>
        public async Task AbortAsync()
        {
            _aborted = true;

            if (_uploadId == null || _completed)
            {
                return;
            }

            string uploadId = _uploadId;
            _uploadId = null;

            try
            {
                await _client.AbortMultipartUploadAsync(
                    new AbortMultipartUploadRequest { BucketName = _bucketName, Key = _key, UploadId = uploadId },
                    CancellationToken.None);
            }
#pragma warning disable CA1031 // Best effort: an abort failure must not hide the original failure. Store lifecycle rules remove leftovers.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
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

        protected override void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _disposed = true;

                if (!_completed && _uploadId != null)
                {
                    AbortAsync().GetAwaiter().GetResult();
                }

                _buffer?.Dispose();
                _buffer = null;
            }

            base.Dispose(disposing);
        }

        private async Task UploadPartAsync(bool isLastPart, CancellationToken cancellationToken)
        {
            try
            {
                if (_uploadId == null)
                {
                    InitiateMultipartUploadResponse initiateResponse = await _client.InitiateMultipartUploadAsync(
                        new InitiateMultipartUploadRequest { BucketName = _bucketName, Key = _key },
                        cancellationToken);
                    _uploadId = initiateResponse.UploadId;
                }

                int partNumber = _parts.Count + 1;
                using MemoryStream content = CreatePartContent();
                UploadPartResponse response = await _client.UploadPartAsync(
                    new UploadPartRequest
                    {
                        BucketName = _bucketName,
                        Key = _key,
                        UploadId = _uploadId,
                        PartNumber = partNumber,
                        InputStream = content,
                        IsLastPart = isLastPart,
                        UseChunkEncoding = false,
                    },
                    cancellationToken);

                _parts.Add(new PartETag { PartNumber = partNumber, ETag = response.ETag });
                _buffer.SetLength(0);
            }
            catch (Exception)
            {
                await AbortAsync();
                throw;
            }
        }

        private MemoryStream CreatePartContent()
        {
            // A read-only view of the buffer, so the SDK can't close or change the buffer itself.
            if (_buffer == null || _buffer.Length == 0)
            {
                return new MemoryStream(Array.Empty<byte>(), writable: false);
            }

            return new MemoryStream(_buffer.GetBuffer(), 0, (int)_buffer.Length, writable: false);
        }

        private void EnsureWritable()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_completed || _aborted)
            {
                throw new InvalidOperationException("The upload is already completed or aborted.");
            }
        }
    }
}
