// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Substitute for the site's OpenTelemetry Collector at the OTLP HTTP transport (infra-decision-table row "OpenTelemetry Collector",
    /// decision <c>mock</c>). It is installed as the primary handler of the production exporter's <c>IHttpClientFactory</c> clients,
    /// serves one behavior of <c>testdata/inputs/http/otlp-collector.responses.json</c> and records only (client, method, host:port, path,
    /// content type, payload length). Payload bytes are counted, never parsed or stored. No socket is opened.
    /// </summary>
    internal sealed class SubstitutedOtlpCollector
    {
        /// <summary>
        /// The <c>IHttpClientFactory</c> client names used by the OTLP exporters (OpenTelemetry.Exporter.OpenTelemetryProtocol).
        /// </summary>
        public static readonly IReadOnlyList<string> ExporterClientNames = new[] { "OtlpTraceExporter", "OtlpMetricExporter", "OtlpLogExporter" };

        private readonly ConcurrentQueue<CollectorRequest> _requests = new();
        private readonly HttpStatusCode _status;
        private readonly string _contentType;
        private readonly byte[] _body;

        public SubstitutedOtlpCollector(JsonObject behavior)
        {
            ArgumentNullException.ThrowIfNull(behavior);

            _status = (HttpStatusCode)behavior["status"].GetValue<int>();
            _contentType = behavior["contentType"].GetValue<string>();
            _body = behavior["body"] is JsonValue body
                ? Encoding.UTF8.GetBytes(body.GetValue<string>())
                : new byte[behavior["bodyBytes"]?.GetValue<int>() ?? 0];
        }

        public IReadOnlyList<CollectorRequest> Requests => _requests.ToList();

        public HttpMessageHandler CreateHandler(string clientName)
        {
            return new Handler(this, clientName);
        }

        private HttpResponseMessage Respond(HttpRequestMessage request, string clientName, long payloadLength)
        {
            Uri uri = request.RequestUri;
            _requests.Enqueue(new CollectorRequest(
                clientName,
                request.Method.Method,
                $"{uri.Host}:{uri.Port}",
                uri.AbsolutePath,
                request.Content?.Headers.ContentType?.MediaType,
                payloadLength));

            var content = new ByteArrayContent(_body);
            content.Headers.ContentType = new MediaTypeHeaderValue(_contentType);
            return new HttpResponseMessage(_status) { Content = content, RequestMessage = request };
        }

        private static long Count(Stream stream)
        {
            long length = 0;
            var buffer = new byte[8192];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                length += read;
            }

            return length;
        }

        /// <summary>A request received by the substituted collector. No payload or header value is kept.</summary>
        internal sealed record CollectorRequest(string ClientName, string Method, string HostAndPort, string Path, string ContentType, long PayloadLength);

        private sealed class Handler : HttpMessageHandler
        {
            private readonly SubstitutedOtlpCollector _collector;
            private readonly string _clientName;

            public Handler(SubstitutedOtlpCollector collector, string clientName)
            {
                _collector = collector;
                _clientName = clientName;
            }

            // The OTLP HTTP export client sends synchronously (HttpClient.Send) on modern .NET.
            protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                long length = 0;
                if (request.Content != null)
                {
                    using Stream stream = request.Content.ReadAsStream(cancellationToken);
                    length = Count(stream);
                }

                return _collector.Respond(request, _clientName, length);
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                long length = 0;
                if (request.Content != null)
                {
                    using Stream stream = await request.Content.ReadAsStreamAsync(cancellationToken);
                    length = Count(stream);
                }

                return _collector.Respond(request, _clientName, length);
            }
        }
    }
}
