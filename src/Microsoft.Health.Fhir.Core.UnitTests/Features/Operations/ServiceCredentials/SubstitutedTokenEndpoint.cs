// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// The substituted identity provider token endpoint: records each request and serves queued responses.
    /// </summary>
    internal sealed class SubstitutedTokenEndpoint : HttpMessageHandler
    {
        private readonly ConcurrentQueue<Func<HttpResponseMessage>> _responses = new ConcurrentQueue<Func<HttpResponseMessage>>();

        public ConcurrentQueue<RecordedRequest> Requests { get; } = new ConcurrentQueue<RecordedRequest>();

        public Exception ThrowOnSend { get; set; }

        public void Enqueue(HttpStatusCode status, string body, string mediaType = "application/json")
        {
            _responses.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Enqueue(new RecordedRequest(
                request.Method,
                request.RequestUri,
                request.Content?.Headers.ContentType?.MediaType,
                request.Headers.Select(h => h.Key).ToArray(),
                body == null ? new Dictionary<string, string>() : ParseForm(body)));

            cancellationToken.ThrowIfCancellationRequested();

            if (ThrowOnSend != null)
            {
                throw ThrowOnSend;
            }

            return _responses.TryDequeue(out Func<HttpResponseMessage> response)
                ? response()
                : new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("no response queued") };
        }

        private static Dictionary<string, string> ParseForm(string body)
        {
            var form = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = pair.Split('=', 2);
                form[WebUtility.UrlDecode(parts[0])] = parts.Length > 1 ? WebUtility.UrlDecode(parts[1]) : string.Empty;
            }

            return form;
        }
    }
}
