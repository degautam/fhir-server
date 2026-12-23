// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using EnsureThat;
using Microsoft.Extensions.Logging;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    /// <summary>
    /// Writes <c>$export</c> files to the server's S3 object store. The export container becomes a key prefix in the
    /// store's bucket (<c>&lt;container&gt;/&lt;file&gt;</c>), and each file is one object with the same bytes the Azure
    /// Blob implementation writes: every part followed by <see cref="Environment.NewLine"/>, UTF-8 without a byte order mark.
    /// </summary>
    /// <remarks>
    /// A file is uploaded when it is committed (one PUT), or in 8 MiB multipart-upload parts while it is written when it
    /// is larger; it becomes visible only when it is committed. Store failures surface as
    /// <see cref="DestinationConnectionException"/> with the store's HTTP status, as the Blob implementation's do; an
    /// unreachable store surfaces as 503. The access keys are never logged.
    /// </remarks>
    public sealed class S3ExportDestinationClient : IExportDestinationClient, IDisposable
    {
        private readonly S3ObjectStore _store;
        private readonly ILogger<S3ExportDestinationClient> _logger;
        private readonly Dictionary<string, ExportFile> _files = new Dictionary<string, ExportFile>();
        private string _keyPrefix;
        private bool _connected;

        public S3ExportDestinationClient(S3ObjectStore store, ILogger<S3ExportDestinationClient> logger)
        {
            EnsureArg.IsNotNull(store, nameof(store));
            EnsureArg.IsNotNull(logger, nameof(logger));

            _store = store;
            _logger = logger;
        }

        /// <inheritdoc />
        public Task ConnectAsync(CancellationToken cancellationToken, string containerId = null)
        {
            return ConnectCoreAsync(containerId, cancellationToken);
        }

        /// <inheritdoc />
        public Task ConnectAsync(ExportJobConfiguration exportJobConfiguration, CancellationToken cancellationToken, string containerId = null)
        {
            // A job queued while the server used an Azure storage account can't be continued in the S3 store.
            if (!string.IsNullOrWhiteSpace(exportJobConfiguration?.StorageAccountUri) || !string.IsNullOrWhiteSpace(exportJobConfiguration?.StorageAccountConnection))
            {
                throw new DestinationConnectionException(Resources.S3ExportJobCreatedForAzureStorage, HttpStatusCode.BadRequest);
            }

            return ConnectCoreAsync(containerId, cancellationToken);
        }

        /// <inheritdoc />
        public void WriteFilePart(string fileName, string data)
        {
            EnsureArg.IsNotNull(fileName, nameof(fileName));
            EnsureArg.IsNotNull(data, nameof(data));
            CheckIfClientIsConnected();

            if (!_files.TryGetValue(fileName, out ExportFile file))
            {
                string key = _keyPrefix + fileName;
                if (!S3ObjectStore.IsValidObjectKey(key))
                {
                    throw new DestinationConnectionException(Resources.S3InvalidObjectName, HttpStatusCode.BadRequest);
                }

                file = new ExportFile(new S3MultipartUploadStream(_store.Client, _store.BucketName, key), _store.GetObjectUri(key));
                _files.Add(fileName, file);
            }

            try
            {
                file.Writer.WriteLine(data);
            }
            catch (Exception ex) when (TryGetDestinationException(ex, "write", out DestinationConnectionException destinationException))
            {
                Discard(fileName, file);
                throw destinationException;
            }
        }

        /// <inheritdoc />
        public IDictionary<string, Uri> Commit()
        {
            var uris = new Dictionary<string, Uri>();

            foreach (string fileName in _files.Keys.ToList())
            {
                uris.Add(fileName, CommitFile(fileName));
            }

            return uris;
        }

        /// <inheritdoc />
        public Uri CommitFile(string fileName)
        {
            if (fileName == null || !_files.TryGetValue(fileName, out ExportFile file))
            {
                throw new ArgumentException($"Cannot commit non-existant file {fileName}");
            }

            try
            {
                file.Writer.Flush();
                file.Stream.CompleteAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (TryGetDestinationException(ex, "commit", out DestinationConnectionException destinationException))
            {
                Discard(fileName, file);
                throw destinationException;
            }

            Discard(fileName, file);
            return file.Uri;
        }

        /// <summary>
        /// Aborts the uploads of files that were never committed.
        /// </summary>
        public void Dispose()
        {
            foreach (ExportFile file in _files.Values)
            {
                file.Dispose();
            }

            _files.Clear();
        }

        private async Task ConnectCoreAsync(string containerId, CancellationToken cancellationToken)
        {
            string keyPrefix = string.Empty;
            if (!string.IsNullOrEmpty(containerId))
            {
                string containerError = S3ObjectStore.GetContainerNameError(containerId);
                if (containerError != null)
                {
                    throw new DestinationConnectionException(containerError, HttpStatusCode.BadRequest);
                }

                keyPrefix = containerId + "/";
            }

            try
            {
                await _store.EnsureBucketAsync(cancellationToken);
            }
            catch (Exception ex) when (TryGetDestinationException(ex, "connect", out DestinationConnectionException destinationException, cancellationToken))
            {
                throw destinationException;
            }

            _keyPrefix = keyPrefix;
            _connected = true;
        }

        private void CheckIfClientIsConnected()
        {
            if (!_connected)
            {
                throw new DestinationConnectionException(Resources.DestinationClientNotConnected, HttpStatusCode.InternalServerError);
            }
        }

        private void Discard(string fileName, ExportFile file)
        {
            _files.Remove(fileName);
            file.Dispose();
        }

        private bool TryGetDestinationException(Exception exception, string operation, out DestinationConnectionException destinationException, CancellationToken cancellationToken = default)
        {
            if (S3ObjectStore.TryGetServiceStatusCode(exception, out HttpStatusCode statusCode))
            {
                string errorCode = (exception as AmazonServiceException)?.ErrorCode;
                _logger.LogWarning("The S3 object store rejected the export {Operation} request with status {StatusCode} ({ErrorCode}).", operation, (int)statusCode, errorCode);

                string message = string.IsNullOrWhiteSpace(exception.Message)
                    ? string.Format(CultureInfo.InvariantCulture, "The S3 object store returned status {0}.", (int)statusCode)
                    : exception.Message;
                destinationException = new DestinationConnectionException(message, statusCode);
                return true;
            }

            if (S3ObjectStore.IsTransportFailure(exception, cancellationToken))
            {
                // The exception text can name the endpoint, so only its type is logged.
                _logger.LogWarning("The S3 object store could not be reached for the export {Operation} request ({ExceptionType}).", operation, exception.GetType().Name);
                destinationException = new DestinationConnectionException(Resources.S3ObjectStoreUnreachable, HttpStatusCode.ServiceUnavailable);
                return true;
            }

            destinationException = null;
            return false;
        }

        private sealed class ExportFile : IDisposable
        {
            public ExportFile(S3MultipartUploadStream stream, Uri uri)
            {
                Stream = stream;
                Uri = uri;

                // The same encoding and line ending as the Blob implementation's StreamWriter: UTF-8 without BOM.
                Writer = new StreamWriter(stream);
            }

            public S3MultipartUploadStream Stream { get; }

            public StreamWriter Writer { get; }

            public Uri Uri { get; }

            public void Dispose()
            {
                try
                {
                    Writer.Dispose();
                }
                catch (InvalidOperationException)
                {
                    // The upload was aborted after a failure; there is nothing left to flush.
                }

                Stream.Dispose();
            }
        }
    }
}
