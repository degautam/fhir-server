// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Xml.Linq;
using Amazon.Runtime;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// The in-memory S3 substitute of <c>infra-decision-table.md</c> (row "SeaweedFS S3 API"): an S3 endpoint for the single host
    /// <c>seaweedfs.baseline.test:8333</c>, seeded from the frozen <c>testdata/inputs/storage/s3-store.seed.json</c> (objects, runtime generators,
    /// failure behaviors). It is the HTTP transport of the production AWS SDK client: the test registers <see cref="Factory"/> as the
    /// <see cref="HttpClientFactory"/> in the host's container, which is the transport seam <c>AddS3ObjectStorage</c> (task 008) provides;
    /// the SDK still builds, signs and parses every request and response.
    /// </summary>
    /// <remarks>
    /// Path-style buckets and objects, HEAD, ranged and conditional (<c>If-Match</c>) GET, PUT, DELETE, multipart upload and ListObjectsV2.
    /// ETags are the quoted lower-case hex MD5 of the bytes (seed rule). Every request is recorded with method, host and port, bucket, decoded key,
    /// query, <c>Range</c>, <c>If-Match</c>, <c>Authorization</c> and all header values. A request for another host or port is recorded as a
    /// violation and fails with a transport error. No network is used.
    /// </remarks>
    internal sealed class SubstitutedS3Store : HttpMessageHandler
    {
        public const string SeedFile = "inputs/storage/s3-store.seed.json";
        public const string AllowedAuthority = "seaweedfs.baseline.test:8333";

        private static readonly XNamespace S3Namespace = "http://s3.amazonaws.com/doc/2006-03-01/";

        private readonly ConcurrentDictionary<string, byte[]> _objects = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, SortedDictionary<int, byte[]>> _uploads = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, bool> _buckets = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<S3Request> _requests = new();
        private readonly ConcurrentQueue<string> _violations = new();
        private readonly JsonObject _seed;
        private int _uploadCounter;

        /// <summary>
        /// Initializes a new instance of the <see cref="SubstitutedS3Store"/> class with the seed bucket.
        /// </summary>
        /// <param name="seedObjects">Whether to load the seed objects ("Seed objects loaded"); otherwise the bucket is empty ("Empty bucket").</param>
        public SubstitutedS3Store(bool seedObjects)
        {
            _seed = AzureLocalTestData.Load(SeedFile);
            Bucket = _seed["bucket"].GetValue<string>();
            _buckets[Bucket] = true;

            if (seedObjects)
            {
                foreach (JsonObject item in _seed["objects"].AsArray().Select(o => o.AsObject()))
                {
                    _objects[Bucket + "/" + item["key"].GetValue<string>()] = ContentOf(item);
                }
            }

            Factory = new TransportFactory(this);
        }

        /// <summary>Gets the bucket of the seed (<c>CONNECTION_STORAGE_CONTAINERNAME</c>).</summary>
        public string Bucket { get; }

        /// <summary>Gets the SDK transport factory to register in the host's container.</summary>
        public HttpClientFactory Factory { get; }

        /// <summary>Gets or sets the active frozen failure behavior (<c>failureBehaviors.&lt;name&gt;</c>), or <c>null</c>.</summary>
        public string FailureBehavior { get; set; }

        public IReadOnlyList<S3Request> Requests => _requests.ToList();

        /// <summary>Gets the requests for hosts or ports other than <see cref="AllowedAuthority"/>.</summary>
        public IReadOnlyList<string> Violations => _violations.ToList();

        public int PendingMultipartUploads => _uploads.Count;

        public IReadOnlyCollection<string> Keys => _objects.Keys.Where(k => k.StartsWith(Bucket + "/", StringComparison.Ordinal)).Select(k => k[(Bucket.Length + 1)..]).OrderBy(k => k, StringComparer.Ordinal).ToList();

        public static string ETagOf(byte[] content)
        {
            return "\"" + Convert.ToHexString(MD5.HashData(content)).ToLowerInvariant() + "\"";
        }

        /// <summary>
        /// Reads a seed entry's bytes: a frozen file (<c>content</c>), zero bytes (<c>contentBytes: 0</c>) or a runtime generator (<c>generate</c>).
        /// </summary>
        public byte[] SeedContentOf(string key)
        {
            JsonObject item = _seed["objects"].AsArray().Select(o => o.AsObject()).Single(o => o["key"].GetValue<string>() == key);
            return ContentOf(item);
        }

        /// <summary>
        /// Generates the bytes of a frozen generator (<c>generators.&lt;name&gt;</c>) that describes an object.
        /// </summary>
        public byte[] Generate(string name)
        {
            JsonObject generator = _seed["generators"][name].AsObject();
            int length = generator["lengthBytes"].GetValue<int>();
            switch (name)
            {
                case "large-20MiB":
                {
                    // The UTF-8 line '{"resourceType":"Patient","id":"gen-<n:D8>"}\n' repeated for n = 0, 1, 2, ... and truncated to lengthBytes.
                    var buffer = new MemoryStream(length + 64);
                    for (int n = 0; buffer.Length < length; n++)
                    {
                        byte[] line = Encoding.UTF8.GetBytes("{\"resourceType\":\"Patient\",\"id\":\"gen-" + n.ToString("D8", CultureInfo.InvariantCulture) + "\"}\n");
                        buffer.Write(line);
                    }

                    buffer.SetLength(length);
                    return buffer.ToArray();
                }

                case "anonymization-too-large":
                {
                    // '{"fhirVersion":"R4","padding":"' + 'x' repeated + '"}' with exactly lengthBytes bytes in total.
                    const string prefix = "{\"fhirVersion\":\"R4\",\"padding\":\"";
                    const string suffix = "\"}";
                    string text = prefix + new string('x', length - prefix.Length - suffix.Length) + suffix;
                    return Encoding.UTF8.GetBytes(text);
                }

                default:
                    throw new NotSupportedException($"Generator '{name}' describes writer input, not a stored object.");
            }
        }

        public byte[] Get(string key)
        {
            return _objects.TryGetValue(Bucket + "/" + key, out byte[] content) ? content : null;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] body = request.Content == null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            S3Request recorded = S3Request.From(request, body);
            _requests.Enqueue(recorded);

            if (!string.Equals(recorded.Authority, AllowedAuthority, StringComparison.OrdinalIgnoreCase) || request.RequestUri.Scheme != Uri.UriSchemeHttps)
            {
                _violations.Enqueue($"{recorded.Method} {request.RequestUri.Scheme}://{recorded.Authority}");
                throw new HttpRequestException("Unexpected host (synthetic substitute).");
            }

            HttpResponseMessage injected = ApplyFailureBehavior(recorded);
            if (injected != null)
            {
                injected.RequestMessage = request;
                return injected;
            }

            HttpResponseMessage response = Handle(request, recorded, body);
            response.RequestMessage = request;
            return response;
        }

        private byte[] ContentOf(JsonObject item)
        {
            if (item["content"] is JsonValue content)
            {
                return File.ReadAllBytes(AzureLocalTestData.PathOf(content.GetValue<string>()));
            }

            if (item["contentBytes"] is JsonValue length)
            {
                return new byte[length.GetValue<int>()];
            }

            return Generate(item["generate"].GetValue<string>());
        }

        private HttpResponseMessage ApplyFailureBehavior(S3Request request)
        {
            if (FailureBehavior == null)
            {
                return null;
            }

            JsonObject behavior = _seed["failureBehaviors"][FailureBehavior].AsObject();
            switch (FailureBehavior)
            {
                case "endpoint-unreachable":
                    // "appliesTo": "every request".
                    throw new HttpRequestException("connection refused (synthetic)");
                case "put-access-denied":
                    // "appliesTo": "PUT and POST (multipart) on any key under 'exportfail/'".
                    if ((request.Method == "PUT" || request.Method == "POST") && request.Key.StartsWith("exportfail/", StringComparison.Ordinal))
                    {
                        return new HttpResponseMessage((HttpStatusCode)behavior["status"].GetValue<int>())
                        {
                            Content = new StringContent(behavior["body"].GetValue<string>(), Encoding.UTF8, "application/xml"),
                        };
                    }

                    return null;
                default:
                    // object-missing and precondition-failed are the store's natural answers (no seeded object; If-Match against the current ETag).
                    return null;
            }
        }

        private HttpResponseMessage Handle(HttpRequestMessage request, S3Request recorded, byte[] body)
        {
            string bucket = recorded.Bucket;
            string key = recorded.Key;
            NameValueCollection query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            string method = recorded.Method;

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
                    return WithETag(Empty(HttpStatusCode.OK), ETagOf(body));
                case "HEAD":
                    if (!_objects.TryGetValue(objectId, out byte[] headContent))
                    {
                        return Empty(HttpStatusCode.NotFound);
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
                    return Empty(HttpStatusCode.NoContent);
                default:
                    return Error(HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
            }
        }

        private HttpResponseMessage HandleBucket(string method, string bucket, NameValueCollection query)
        {
            switch (method)
            {
                case "HEAD":
                    return Empty(_buckets.ContainsKey(bucket) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
                case "PUT":
                    return _buckets.TryAdd(bucket, true) ? Empty(HttpStatusCode.OK) : Error(HttpStatusCode.Conflict, "BucketAlreadyOwnedByYou");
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
                // failureBehaviors.precondition-failed: GET with If-Match not equal to the current ETag.
                JsonObject behavior = _seed["failureBehaviors"]["precondition-failed"].AsObject();
                return Error((HttpStatusCode)behavior["status"].GetValue<int>(), behavior["s3ErrorCode"].GetValue<string>(), "At least one of the pre-conditions you specified did not hold");
            }

            if (request.Headers.Range?.Ranges.Count == 1)
            {
                RangeItemHeaderValue range = request.Headers.Range.Ranges.Single();
                long from = range.From ?? 0;
                long to = Math.Min(range.To ?? content.Length - 1, content.Length - 1);
                if (from >= content.Length)
                {
                    return Error(HttpStatusCode.RequestedRangeNotSatisfiable, "InvalidRange");
                }

                var partial = new ByteArrayContent(content, (int)from, (int)(to - from + 1));
                partial.Headers.ContentRange = new ContentRangeHeaderValue(from, to, content.Length);
                partial.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
                return WithETag(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = partial }, eTag);
            }

            var full = new ByteArrayContent(content);
            full.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
            return WithETag(new HttpResponseMessage(HttpStatusCode.OK) { Content = full }, eTag);
        }

        private HttpResponseMessage HandleMultipart(string method, string bucket, string key, string objectId, string uploadId, NameValueCollection query, byte[] body)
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

                    return WithETag(Empty(HttpStatusCode.OK), ETagOf(body));
                case "POST":
                    XDocument document = XDocument.Parse(Encoding.UTF8.GetString(body));
                    int[] requested = document.Descendants().Where(e => e.Name.LocalName == "PartNumber").Select(e => int.Parse(e.Value, CultureInfo.InvariantCulture)).ToArray();
                    byte[] assembled;
                    lock (parts)
                    {
                        // S3 rule: every part but the last is at least 5 MiB.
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
                        new XElement(S3Namespace + "Location", $"https://{AllowedAuthority}/{bucket}/{key}"),
                        new XElement(S3Namespace + "Bucket", bucket),
                        new XElement(S3Namespace + "Key", key),
                        new XElement(S3Namespace + "ETag", $"\"{Convert.ToHexString(MD5.HashData(assembled)).ToLowerInvariant()}-{requested.Length}\"")));
                case "DELETE":
                    _uploads.TryRemove(uploadKey, out _);
                    return Empty(HttpStatusCode.NoContent);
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

            string[] keys = Keys
                .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
                .Where(k => continuationToken == null || string.CompareOrdinal(k, continuationToken) > 0)
                .ToArray();

            // Force real production continuation handling even for the frozen two-block import case.
            const int pageSize = 1;
            string[] page = keys.Take(pageSize).ToArray();
            bool truncated = keys.Length > page.Length;

            var result = new XElement(
                S3Namespace + "ListBucketResult",
                new XElement(S3Namespace + "Name", bucket),
                new XElement(S3Namespace + "Prefix", prefix),
                new XElement(S3Namespace + "KeyCount", page.Length),
                new XElement(S3Namespace + "MaxKeys", pageSize),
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

        private static HttpResponseMessage Empty(HttpStatusCode status)
        {
            return new HttpResponseMessage(status) { Content = new ByteArrayContent(Array.Empty<byte>()) };
        }

        private static HttpResponseMessage Error(HttpStatusCode status, string code, string message = "synthetic")
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(
                    $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>{code}</Code><Message>{message}</Message><RequestId>req-1</RequestId></Error>",
                    Encoding.UTF8,
                    "application/xml"),
            };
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
        /// One recorded request (frozen seed: method, host, path, query, Range header, presence of a Signature V4 Authorization header).
        /// </summary>
        internal sealed class S3Request
        {
            public string Method { get; private set; }

            public Uri Uri { get; private set; }

            /// <summary>Gets the host and port, as <c>host:port</c>.</summary>
            public string Authority { get; private set; }

            public string Bucket { get; private set; }

            /// <summary>Gets the object key, percent-decoded from the path.</summary>
            public string Key { get; private set; }

            /// <summary>Gets the raw (still percent-encoded) object path after the bucket.</summary>
            public string RawKey { get; private set; }

            public string Query { get; private set; }

            public string Range { get; private set; }

            public string IfMatch { get; private set; }

            public string Authorization { get; private set; }

            public IReadOnlyList<string> HeaderValues { get; private set; }

            public int BodyLength { get; private set; }

            internal static S3Request From(HttpRequestMessage request, byte[] body)
            {
                string path = request.RequestUri.AbsolutePath.TrimStart('/');
                int slash = path.IndexOf('/', StringComparison.Ordinal);
                string bucket = Uri.UnescapeDataString(slash < 0 ? path : path[..slash]);
                string rawKey = slash < 0 ? string.Empty : path[(slash + 1)..];

                var headerValues = request.Headers.SelectMany(h => h.Value)
                    .Concat(request.Content?.Headers.SelectMany(h => h.Value) ?? Enumerable.Empty<string>())
                    .ToList();

                return new S3Request
                {
                    Method = request.Method.Method,
                    Uri = request.RequestUri,
                    Authority = $"{request.RequestUri.Host}:{request.RequestUri.Port.ToString(CultureInfo.InvariantCulture)}",
                    Bucket = bucket,
                    Key = Uri.UnescapeDataString(rawKey),
                    RawKey = rawKey,
                    Query = request.RequestUri.Query,
                    Range = request.Headers.Range?.ToString(),
                    IfMatch = request.Headers.TryGetValues("If-Match", out IEnumerable<string> ifMatch) ? string.Join(",", ifMatch) : null,
                    Authorization = request.Headers.TryGetValues("Authorization", out IEnumerable<string> authorization) ? string.Join(",", authorization) : null,
                    HeaderValues = headerValues,
                    BodyLength = body.Length,
                };
            }
        }

        /// <summary>
        /// The transport the AWS SDK uses instead of its own <see cref="HttpClient"/> (production registers none).
        /// </summary>
        private sealed class TransportFactory : HttpClientFactory
        {
            private readonly SubstitutedS3Store _store;

            public TransportFactory(SubstitutedS3Store store)
            {
                _store = store;
            }

            public override HttpClient CreateHttpClient(IClientConfig clientConfig)
            {
                return new HttpClient(_store, disposeHandler: false);
            }

            public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

            public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => true;
        }
    }
}
