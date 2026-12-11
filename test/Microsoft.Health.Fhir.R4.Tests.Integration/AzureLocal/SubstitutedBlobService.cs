// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Xml.Linq;
using Azure.Core.Pipeline;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Specialized;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// The substituted Azure Blob transport of <c>infra-decision-table.md</c> (row "Azure Blob Storage transport", Azure branch only): an in-memory
    /// Blob service for the synthetic account <c>baselinestorage.blob.core.windows.net</c>, used through the production Azure SDK clients that the
    /// composer's substituted client initializers return. Supports what the production Azure export and import clients send: create container,
    /// put blob, stage block, commit block list, get properties and ranged download. Clients are signed with a shared key generated in memory, so
    /// no credential endpoint is involved; no Azurite and no network is used.
    /// </summary>
    internal sealed class SubstitutedBlobService : HttpMessageHandler
    {
        public const string AccountName = "baselinestorage";
        public const string Host = "baselinestorage.blob.core.windows.net";

        private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, byte[]> _stagedBlocks = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, byte[]> _committedBlocks = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, bool> _containers = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<string> _requests = new();
        private readonly ConcurrentQueue<string> _violations = new();
        private readonly StorageSharedKeyCredential _credential = new(AccountName, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));

        public static Uri ServiceUri { get; } = new($"https://{Host}");

        /// <summary>Gets the recorded requests as <c>METHOD path?query [x-ms-range]</c>.</summary>
        public IReadOnlyList<string> Requests => _requests.ToList();

        public IReadOnlyList<string> Violations => _violations.ToList();

        public BlobServiceClient CreateServiceClient()
        {
            return new BlobServiceClient(ServiceUri, _credential, Options());
        }

        public BlobClient CreateBlobClient(Uri blobUri)
        {
            return new BlobClient(blobUri, _credential, Options());
        }

        public BlockBlobClient CreateBlockBlobClient(Uri blobUri)
        {
            return new BlockBlobClient(blobUri, _credential, Options());
        }

        public void Put(string container, string blobName, byte[] content)
        {
            _containers[container] = true;
            _blobs[container + "/" + blobName] = content;
        }

        public byte[] Get(string container, string blobName)
        {
            return _blobs.TryGetValue(container + "/" + blobName, out byte[] content) ? content : null;
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // AzureExportDestinationClient uses the synchronous OpenWrite/Commit API.
            return SendAsync(request, cancellationToken).GetAwaiter().GetResult();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] body = request.Content == null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            string range = request.Headers.TryGetValues("x-ms-range", out IEnumerable<string> msRange) ? msRange.First() : request.Headers.Range?.ToString();
            _requests.Enqueue($"{request.Method.Method} {request.RequestUri.AbsolutePath}{request.RequestUri.Query}{(range == null ? string.Empty : " " + range)}");

            if (!string.Equals(request.RequestUri.Host, Host, StringComparison.OrdinalIgnoreCase))
            {
                _violations.Enqueue($"{request.Method.Method} {request.RequestUri.Host}");
                throw new HttpRequestException("Unexpected host (synthetic substitute).");
            }

            HttpResponseMessage response = Handle(request, body, range);
            response.RequestMessage = request;
            return response;
        }

        private BlobClientOptions Options()
        {
            var options = new BlobClientOptions();
            options.Retry.MaxRetries = 0;
            options.Diagnostics.IsLoggingEnabled = false;
            options.Transport = new HttpClientTransport(new HttpClient(this, disposeHandler: false));
            return options;
        }

        private HttpResponseMessage Handle(HttpRequestMessage request, byte[] body, string range)
        {
            string path = request.RequestUri.AbsolutePath.TrimStart('/');
            int slash = path.IndexOf('/', StringComparison.Ordinal);
            string container = Uri.UnescapeDataString(slash < 0 ? path : path[..slash]);
            string blobName = slash < 0 ? string.Empty : Uri.UnescapeDataString(path[(slash + 1)..]);
            var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            string method = request.Method.Method;
            string blobId = container + "/" + blobName;

            if (string.IsNullOrEmpty(blobName))
            {
                if (method == "PUT" && query["restype"] == "container")
                {
                    return _containers.TryAdd(container, true) ? WithETag(Empty(HttpStatusCode.Created), "\"0x1\"") : Error(HttpStatusCode.Conflict, "ContainerAlreadyExists");
                }

                return Error(HttpStatusCode.BadRequest, "UnsupportedOperation");
            }

            if (!_containers.ContainsKey(container))
            {
                return Error(HttpStatusCode.NotFound, "ContainerNotFound");
            }

            switch (method)
            {
                case "PUT" when query["comp"] == "block":
                    _stagedBlocks[blobId + "?" + query["blockid"]] = body;
                    return Empty(HttpStatusCode.Created);
                case "PUT" when query["comp"] == "blocklist":
                {
                    if (_blobs.TryGetValue(blobId, out byte[] current) && request.Headers.TryGetValues("If-Match", out IEnumerable<string> ifMatch) && !ifMatch.Contains(ETagOf(current)))
                    {
                        return Error(HttpStatusCode.PreconditionFailed, "ConditionNotMet");
                    }

                    // The Azure SDK emits an XML encoding preamble; parse bytes so the XML reader consumes the BOM.
                    using var blockList = new MemoryStream(body);
                    string[] blockIds = XDocument.Load(blockList).Root.Elements().Select(e => e.Value).ToArray();

                    // Latest block references may refer to a preceding flush's committed blocks.
                    if (blockIds.Any(id => !_stagedBlocks.ContainsKey(blobId + "?" + id) && !_committedBlocks.ContainsKey(blobId + "?" + id)))
                    {
                        return Error(HttpStatusCode.BadRequest, "InvalidBlockList");
                    }

                    byte[][] blocks = blockIds.Select(id => _stagedBlocks.TryGetValue(blobId + "?" + id, out byte[] staged) ? staged : _committedBlocks[blobId + "?" + id]).ToArray();
                    byte[] content = blocks.SelectMany(block => block).ToArray();
                    for (int i = 0; i < blockIds.Length; i++)
                    {
                        _committedBlocks[blobId + "?" + blockIds[i]] = blocks[i];
                    }

                    foreach (string staged in _stagedBlocks.Keys.Where(k => k.StartsWith(blobId + "?", StringComparison.Ordinal)).ToList())
                    {
                        _stagedBlocks.TryRemove(staged, out _);
                    }

                    _blobs[blobId] = content;
                    return WithETag(Empty(HttpStatusCode.Created), ETagOf(content));
                }

                case "PUT":
                    _blobs[blobId] = body;
                    return WithETag(Empty(HttpStatusCode.Created), ETagOf(body));
                case "HEAD":
                {
                    if (!_blobs.TryGetValue(blobId, out byte[] content))
                    {
                        var missing = Empty(HttpStatusCode.NotFound);
                        missing.Headers.TryAddWithoutValidation("x-ms-error-code", "BlobNotFound");
                        return missing;
                    }

                    var head = new ByteArrayContent(Array.Empty<byte>());
                    head.Headers.ContentLength = content.Length;
                    head.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
                    var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = head };
                    response.Headers.TryAddWithoutValidation("x-ms-blob-type", "BlockBlob");
                    return WithETag(response, ETagOf(content));
                }

                case "GET":
                {
                    if (!_blobs.TryGetValue(blobId, out byte[] content))
                    {
                        return Error(HttpStatusCode.NotFound, "BlobNotFound");
                    }

                    HttpResponseMessage response;
                    if (range != null && RangeHeaderValue.TryParse(range, out RangeHeaderValue parsed) && parsed.Ranges.Count == 1)
                    {
                        RangeItemHeaderValue item = parsed.Ranges.Single();
                        long from = item.From ?? 0;
                        long to = Math.Min(item.To ?? content.Length - 1, content.Length - 1);
                        var partial = new ByteArrayContent(content, (int)from, (int)(to - from + 1));
                        partial.Headers.ContentRange = new ContentRangeHeaderValue(from, to, content.Length);
                        partial.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
                        response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = partial };
                    }
                    else
                    {
                        var full = new ByteArrayContent(content);
                        full.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
                        response = new HttpResponseMessage(HttpStatusCode.OK) { Content = full };
                    }

                    response.Headers.TryAddWithoutValidation("x-ms-blob-type", "BlockBlob");
                    return WithETag(response, ETagOf(content));
                }

                default:
                    return Error(HttpStatusCode.BadRequest, "UnsupportedOperation");
            }
        }

        private static string ETagOf(byte[] content)
        {
            return "\"" + Convert.ToHexString(MD5.HashData(content)).ToLowerInvariant() + "\"";
        }

        private static HttpResponseMessage Empty(HttpStatusCode status)
        {
            return new HttpResponseMessage(status) { Content = new ByteArrayContent(Array.Empty<byte>()) };
        }

        private static HttpResponseMessage WithETag(HttpResponseMessage response, string eTag)
        {
            response.Headers.TryAddWithoutValidation("ETag", eTag);
            response.Content.Headers.LastModified = DateTimeOffset.UtcNow;
            return response;
        }

        private static HttpResponseMessage Error(HttpStatusCode status, string code)
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent($"<?xml version=\"1.0\" encoding=\"utf-8\"?><Error><Code>{code}</Code><Message>synthetic</Message></Error>", Encoding.UTF8, "application/xml"),
            };
            response.Headers.TryAddWithoutValidation("x-ms-error-code", code);
            return response;
        }
    }
}
