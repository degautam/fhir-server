// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Xml.Linq;
using Amazon.Runtime;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    /// <summary>
    /// An in-memory S3 endpoint for one host, used as the AWS SDK's HTTP transport: path-style buckets and objects,
    /// ranged and conditional reads, multipart uploads and paged listings, with request recording and failure injection.
    /// No network is used.
    /// </summary>
    internal sealed class InMemoryS3Handler : HttpMessageHandler
    {
        private static readonly XNamespace S3Namespace = "http://s3.amazonaws.com/doc/2006-03-01/";

        private readonly ConcurrentDictionary<string, byte[]> _objects = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, SortedDictionary<int, byte[]>> _uploads = new ConcurrentDictionary<string, SortedDictionary<int, byte[]>>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, bool> _buckets = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        private readonly ConcurrentQueue<RecordedRequest> _requests = new ConcurrentQueue<RecordedRequest>();
        private int _uploadCounter;

        public InMemoryS3Handler(string host, params string[] buckets)
        {
            Host = host;
            foreach (string bucket in buckets)
            {
                _buckets[bucket] = true;
            }
        }

        public string Host { get; }

        /// <summary>
        /// Gets or sets the number of keys per listing page.
        /// </summary>
        public int ListPageSize { get; set; } = 1000;

        /// <summary>
        /// Gets or sets a failure injected before the store handles a request: return a response to send it instead, or throw.
        /// </summary>
        public Func<RecordedRequest, HttpResponseMessage> Interceptor { get; set; }

        public IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();

        public int PendingMultipartUploads => _uploads.Count;

        public IReadOnlyCollection<string> Keys(string bucket) => _objects.Keys.Where(k => k.StartsWith(bucket + "/", StringComparison.Ordinal)).Select(k => k[(bucket.Length + 1)..]).ToArray();

        public bool BucketExists(string bucket) => _buckets.ContainsKey(bucket);

        public void Put(string bucket, string key, byte[] content)
        {
            _buckets[bucket] = true;
            _objects[bucket + "/" + key] = content;
        }

        public byte[] Get(string bucket, string key)
        {
            return _objects.TryGetValue(bucket + "/" + key, out byte[] content) ? content : null;
        }

        public static string ETagOf(byte[] content)
        {
            return "\"" + Convert.ToHexString(MD5.HashData(content)).ToLowerInvariant() + "\"";
        }

        public static HttpResponseMessage Error(HttpStatusCode status, string code, string message = "synthetic")
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(
                    $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>{code}</Code><Message>{message}</Message><RequestId>req-1</RequestId></Error>",
                    Encoding.UTF8,
                    "application/xml"),
            };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] body = request.Content == null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            RecordedRequest recorded = RecordedRequest.From(request, body);
            _requests.Enqueue(recorded);

            if (!string.Equals(request.RequestUri.Host, Host, StringComparison.OrdinalIgnoreCase))
            {
                throw new HttpRequestException("Unexpected host (synthetic).");
            }

            HttpResponseMessage injected = Interceptor?.Invoke(recorded);
            if (injected != null)
            {
                injected.RequestMessage = request;
                return injected;
            }

            HttpResponseMessage response = Handle(request, recorded, body);
            response.RequestMessage = request;
            return response;
        }

        private HttpResponseMessage Handle(HttpRequestMessage request, RecordedRequest recorded, byte[] body)
        {
            string bucket = recorded.Bucket;
            string key = recorded.Key;
            var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            string method = request.Method.Method;

            if (string.IsNullOrEmpty(key))
            {
                return HandleBucket(method, bucket, query);
            }

            if (!_buckets.ContainsKey(bucket))
            {
                return Error(HttpStatusCode.NotFound, "NoSuchBucket");
            }

            string objectId = bucket + "/" + key;
            string uploadId = query["uploadId"];

            if (method == "POST" && request.RequestUri.Query.TrimStart('?').Split('&').Any(p => p == "uploads" || p.StartsWith("uploads=", StringComparison.Ordinal)))
            {
                string newUploadId = "upload-" + Interlocked.Increment(ref _uploadCounter).ToString(CultureInfo.InvariantCulture);
                _uploads[objectId + "?" + newUploadId] = new SortedDictionary<int, byte[]>();
                return Xml(new XElement(
                    S3Namespace + "InitiateMultipartUploadResult",
                    new XElement(S3Namespace + "Bucket", bucket),
                    new XElement(S3Namespace + "Key", key),
                    new XElement(S3Namespace + "UploadId", newUploadId)));
            }

            if (uploadId != null)
            {
                return HandleMultipart(method, bucket, key, objectId, uploadId, query, body);
            }

            switch (method)
            {
                case "PUT":
                    _objects[objectId] = body;
                    return WithETag(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) }, ETagOf(body));
                case "HEAD":
                    if (!_objects.TryGetValue(objectId, out byte[] headContent))
                    {
                        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent(Array.Empty<byte>()) };
                    }

                    var head = new ByteArrayContent(Array.Empty<byte>());
                    head.Headers.ContentLength = headContent.Length;
                    head.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
                    head.Headers.LastModified = DateTimeOffset.UtcNow;
                    return WithETag(new HttpResponseMessage(HttpStatusCode.OK) { Content = head }, ETagOf(headContent));
                case "GET":
                    return HandleGet(request, objectId);
                case "DELETE":
                    _objects.TryRemove(objectId, out _);
                    return new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new ByteArrayContent(Array.Empty<byte>()) };
                default:
                    return Error(HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
            }
        }

        private HttpResponseMessage HandleBucket(string method, string bucket, System.Collections.Specialized.NameValueCollection query)
        {
            switch (method)
            {
                case "HEAD":
                    return new HttpResponseMessage(_buckets.ContainsKey(bucket) ? HttpStatusCode.OK : HttpStatusCode.NotFound) { Content = new ByteArrayContent(Array.Empty<byte>()) };
                case "PUT":
                    if (!_buckets.TryAdd(bucket, true))
                    {
                        return Error(HttpStatusCode.Conflict, "BucketAlreadyOwnedByYou");
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) };
                case "GET" when query["list-type"] == "2":
                    return List(bucket, query["prefix"] ?? string.Empty, query["continuation-token"], query["encoding-type"] == "url");
                default:
                    return Error(HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
            }
        }

        private HttpResponseMessage HandleGet(HttpRequestMessage request, string objectId)
        {
            if (!_objects.TryGetValue(objectId, out byte[] content))
            {
                return Error(HttpStatusCode.NotFound, "NoSuchKey", "The specified key does not exist.");
            }

            string eTag = ETagOf(content);
            if (request.Headers.TryGetValues("If-Match", out IEnumerable<string> ifMatch) && !ifMatch.Any(v => v == eTag || v == "*"))
            {
                return Error(HttpStatusCode.PreconditionFailed, "PreconditionFailed", "At least one of the pre-conditions you specified did not hold");
            }

            if (request.Headers.Range?.Ranges.Count == 1)
            {
                System.Net.Http.Headers.RangeItemHeaderValue range = request.Headers.Range.Ranges.Single();
                long from = range.From ?? 0;
                long to = Math.Min(range.To ?? content.Length - 1, content.Length - 1);
                if (from >= content.Length)
                {
                    return Error(HttpStatusCode.RequestedRangeNotSatisfiable, "InvalidRange");
                }

                var partial = new ByteArrayContent(content, (int)from, (int)(to - from + 1));
                partial.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, to, content.Length);
                partial.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
                return WithETag(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = partial }, eTag);
            }

            var full = new ByteArrayContent(content);
            full.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
            return WithETag(new HttpResponseMessage(HttpStatusCode.OK) { Content = full }, eTag);
        }

        private HttpResponseMessage HandleMultipart(string method, string bucket, string key, string objectId, string uploadId, System.Collections.Specialized.NameValueCollection query, byte[] body)
        {
            string uploadKey = objectId + "?" + uploadId;
            if (!_uploads.TryGetValue(uploadKey, out SortedDictionary<int, byte[]> parts))
            {
                return Error(HttpStatusCode.NotFound, "NoSuchUpload");
            }

            switch (method)
            {
                case "PUT":
                    int partNumber = int.Parse(query["partNumber"], CultureInfo.InvariantCulture);
                    lock (parts)
                    {
                        parts[partNumber] = body;
                    }

                    return WithETag(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Array.Empty<byte>()) }, ETagOf(body));
                case "POST":
                    XDocument document = XDocument.Parse(Encoding.UTF8.GetString(body));
                    int[] requested = document.Descendants().Where(e => e.Name.LocalName == "PartNumber").Select(e => int.Parse(e.Value, CultureInfo.InvariantCulture)).ToArray();
                    byte[] assembled;
                    lock (parts)
                    {
                        if (requested.Length == 0 || requested.Any(p => !parts.ContainsKey(p)) || requested.Take(requested.Length - 1).Any(p => parts[p].Length < 5 * 1024 * 1024))
                        {
                            return Error(HttpStatusCode.BadRequest, "InvalidPart");
                        }

                        assembled = requested.SelectMany(p => parts[p]).ToArray();
                    }

                    _objects[objectId] = assembled;
                    _uploads.TryRemove(uploadKey, out _);
                    return Xml(new XElement(
                        S3Namespace + "CompleteMultipartUploadResult",
                        new XElement(S3Namespace + "Location", $"https://{Host}/{bucket}/{key}"),
                        new XElement(S3Namespace + "Bucket", bucket),
                        new XElement(S3Namespace + "Key", key),
                        new XElement(S3Namespace + "ETag", $"\"multipart-{requested.Length}\"")));
                case "DELETE":
                    _uploads.TryRemove(uploadKey, out _);
                    return new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new ByteArrayContent(Array.Empty<byte>()) };
                default:
                    return Error(HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
            }
        }

        private HttpResponseMessage List(string bucket, string prefix, string continuationToken, bool urlEncoded)
        {
            if (!_buckets.ContainsKey(bucket))
            {
                return Error(HttpStatusCode.NotFound, "NoSuchBucket");
            }

            string[] keys = Keys(bucket)
                .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
                .Where(k => continuationToken == null || string.CompareOrdinal(k, continuationToken) > 0)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            string[] page = keys.Take(ListPageSize).ToArray();
            bool truncated = keys.Length > page.Length;

            var result = new XElement(
                S3Namespace + "ListBucketResult",
                new XElement(S3Namespace + "Name", bucket),
                new XElement(S3Namespace + "Prefix", prefix),
                new XElement(S3Namespace + "KeyCount", page.Length),
                new XElement(S3Namespace + "MaxKeys", ListPageSize),
                new XElement(S3Namespace + "IsTruncated", truncated ? "true" : "false"));

            if (urlEncoded)
            {
                result.Add(new XElement(S3Namespace + "EncodingType", "url"));
            }

            foreach (string key in page)
            {
                byte[] content = _objects[bucket + "/" + key];
                result.Add(new XElement(
                    S3Namespace + "Contents",
                    new XElement(S3Namespace + "Key", urlEncoded ? string.Join('/', key.Split('/').Select(Uri.EscapeDataString)) : key),
                    new XElement(S3Namespace + "LastModified", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)),
                    new XElement(S3Namespace + "ETag", ETagOf(content)),
                    new XElement(S3Namespace + "Size", content.Length),
                    new XElement(S3Namespace + "StorageClass", "STANDARD")));
            }

            if (truncated)
            {
                result.Add(new XElement(S3Namespace + "NextContinuationToken", page[^1]));
            }

            return Xml(result);
        }

        private static HttpResponseMessage Xml(XElement element)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new XDocument(new XDeclaration("1.0", "UTF-8", null), element).ToString(), Encoding.UTF8, "application/xml"),
            };
        }

        private static HttpResponseMessage WithETag(HttpResponseMessage response, string eTag)
        {
            response.Headers.TryAddWithoutValidation("ETag", eTag);
            return response;
        }

        /// <summary>
        /// The transport factory the SDK uses instead of its own <see cref="HttpClient"/>.
        /// </summary>
        public sealed class Factory : HttpClientFactory
        {
            private readonly InMemoryS3Handler _handler;

            public Factory(InMemoryS3Handler handler)
            {
                _handler = handler;
            }

            public override HttpClient CreateHttpClient(IClientConfig clientConfig)
            {
                return new HttpClient(_handler, disposeHandler: false);
            }

            public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

            public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => true;
        }

        public sealed class RecordedRequest
        {
            public string Method { get; private set; }

            public Uri Uri { get; private set; }

            public string Bucket { get; private set; }

            public string Key { get; private set; }

            public string Query { get; private set; }

            public string Range { get; private set; }

            public string IfMatch { get; private set; }

            public string Authorization { get; private set; }

            public IReadOnlyList<string> HeaderValues { get; private set; }

            public int BodyLength { get; private set; }

            internal static RecordedRequest From(HttpRequestMessage request, byte[] body)
            {
                string path = request.RequestUri.AbsolutePath.TrimStart('/');
                int slash = path.IndexOf('/', StringComparison.Ordinal);
                string bucket = slash < 0 ? path : path[..slash];
                string key = slash < 0 ? string.Empty : Uri.UnescapeDataString(path[(slash + 1)..]);

                var headerValues = request.Headers.SelectMany(h => h.Value)
                    .Concat(request.Content?.Headers.SelectMany(h => h.Value) ?? Enumerable.Empty<string>())
                    .ToList();

                return new RecordedRequest
                {
                    Method = request.Method.Method,
                    Uri = request.RequestUri,
                    Bucket = bucket,
                    Key = key,
                    Query = request.RequestUri.Query,
                    Range = request.Headers.Range?.ToString(),
                    IfMatch = request.Headers.TryGetValues("If-Match", out IEnumerable<string> ifMatch) ? string.Join(",", ifMatch) : null,
                    Authorization = request.Headers.TryGetValues("Authorization", out IEnumerable<string> authorization) ? string.Join(",", authorization) : null,
                    HeaderValues = headerValues,
                    BodyLength = body.Length,
                };
            }
        }
    }
}
