// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// In-process substitute of the Keycloak realm's token endpoint (<c>infra-decision-table.md</c>: mock). It serves one behavior of
    /// <c>testdata/inputs/credentials/token-endpoint.responses.json</c> at the URL of <c>token-request.expected.json#request.url</c>, with
    /// every <c>{{RANDOM:…}}</c> generated in memory, and records every request it receives (method, URL, media type, header names and the
    /// decoded form). A request for any other host or path is answered with 599 and recorded as a violation.
    /// It is installed as the composer's identity boundary, which is the primary handler of every <c>IHttpClientFactory</c> client of the
    /// composed host, including the production <c>ServiceIdentityTokenEndpoint</c> client; nothing leaves the process.
    /// </summary>
    internal sealed class SubstitutedTokenEndpoint
    {
        public const string ResponsesFile = "inputs/credentials/token-endpoint.responses.json";
        public const string ExpectedRequestFile = "expectations/mi/token-request.expected.json";

        private const int UnlistedStatusCode = 599;

        private readonly object _sync = new();
        private readonly List<TokenEndpointRequest> _requests = new();
        private readonly List<string> _violations = new();
        private readonly AzureLocalTestData.SentinelValues _sentinels;
        private JsonObject _behavior;

        public SubstitutedTokenEndpoint(AzureLocalTestData.SentinelValues sentinels)
        {
            _sentinels = sentinels;
            Endpoint = new Uri(AzureLocalTestData.Load(ExpectedRequestFile)["request"]["url"].GetValue<string>());
        }

        public Uri Endpoint { get; }

        /// <summary>
        /// Gets the requests received at the token endpoint, in order.
        /// </summary>
        public IReadOnlyList<TokenEndpointRequest> Requests
        {
            get
            {
                lock (_sync)
                {
                    return _requests.ToList();
                }
            }
        }

        /// <summary>
        /// Gets the requests for any other host or path ("METHOD host/path"), answered with 599.
        /// </summary>
        public IReadOnlyList<string> Violations
        {
            get
            {
                lock (_sync)
                {
                    return _violations.ToList();
                }
            }
        }

        /// <summary>
        /// Gets every access token value served so far (resolved <c>{{RANDOM:ACCESS_TOKEN_n}}</c>), for disclosure checks.
        /// </summary>
        public IReadOnlyList<string> IssuedAccessTokens
        {
            get
            {
                lock (_sync)
                {
                    return _requests.Select(r => r.IssuedAccessToken).Where(t => t != null).Distinct().ToList();
                }
            }
        }

        /// <summary>
        /// Serves the named behavior of <c>token-endpoint.responses.json</c> from now on.
        /// </summary>
        public SubstitutedTokenEndpoint Serve(string behavior)
        {
            JsonObject definition = AzureLocalTestData.Load(ResponsesFile)[behavior]?.AsObject()
                ?? throw new InvalidOperationException($"Behavior '{behavior}' is not defined in '{ResponsesFile}'.");

            lock (_sync)
            {
                _behavior = definition;
            }

            return this;
        }

        /// <summary>
        /// Gets the <c>access_token</c> the named behavior serves (its <c>{{RANDOM:…}}</c> resolved), or <c>null</c> when it serves none.
        /// </summary>
        public string AccessTokenOf(string behavior)
        {
            JsonNode token = AzureLocalTestData.Load(ResponsesFile)[behavior]?["body"]?["access_token"];
            return token == null ? null : AzureLocalTestData.ResolvePlaceholders(token.GetValue<string>(), _sentinels);
        }

        /// <summary>
        /// Answers a request from the host under test (the composer's identity boundary).
        /// </summary>
        public HttpResponseMessage Handle(HttpRequestMessage request)
        {
            Uri uri = request.RequestUri;
            bool listed = string.Equals(uri.Scheme, Endpoint.Scheme, StringComparison.OrdinalIgnoreCase)
                && string.Equals(uri.Authority, Endpoint.Authority, StringComparison.OrdinalIgnoreCase)
                && string.Equals(uri.AbsolutePath, Endpoint.AbsolutePath, StringComparison.Ordinal);

            JsonObject behavior;
            lock (_sync)
            {
                behavior = _behavior;
                if (!listed || behavior == null)
                {
                    _violations.Add($"{request.Method} {uri.Authority}{uri.AbsolutePath}");
                    return new HttpResponseMessage((HttpStatusCode)UnlistedStatusCode) { RequestMessage = request };
                }
            }

            int status = behavior["status"].GetValue<int>();
            string contentType = behavior["contentType"].GetValue<string>();
            string body;
            string issued = null;
            if (behavior["body"] is JsonObject json)
            {
                JsonObject resolved = json.DeepClone().AsObject();
                foreach (KeyValuePair<string, JsonNode> property in json)
                {
                    if (property.Value is JsonValue value && value.TryGetValue(out string text))
                    {
                        resolved[property.Key] = AzureLocalTestData.ResolvePlaceholders(text, _sentinels);
                    }
                }

                issued = resolved["access_token"]?.GetValue<string>();
                body = resolved.ToJsonString();
            }
            else
            {
                body = AzureLocalTestData.ResolvePlaceholders(behavior["body"].GetValue<string>(), _sentinels);
            }

            var recorded = new TokenEndpointRequest(
                request.Method.Method,
                uri,
                request.Content?.Headers.ContentType?.MediaType,
                request.Headers.Select(h => h.Key).Concat(request.Content?.Headers.Select(h => h.Key) ?? Enumerable.Empty<string>()).ToList(),
                ReadForm(request),
                issued);

            lock (_sync)
            {
                _requests.Add(recorded);
            }

            return new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType),
                RequestMessage = request,
            };
        }

        private static IReadOnlyDictionary<string, string> ReadForm(HttpRequestMessage request)
        {
            if (request.Content == null)
            {
                return new Dictionary<string, string>();
            }

            // The production credential sends FormUrlEncodedContent (buffered in memory), so it can be read synchronously here.
            string content = request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return QueryHelpers.ParseQuery(content).ToDictionary(p => p.Key, p => p.Value.ToString(), StringComparer.Ordinal);
        }

        /// <summary>
        /// One request received at the substituted token endpoint. The form holds the client assertion; it stays in memory only.
        /// </summary>
        internal sealed record TokenEndpointRequest(
            string Method,
            Uri Url,
            string ContentMediaType,
            IReadOnlyList<string> HeaderNames,
            IReadOnlyDictionary<string, string> Form,
            string IssuedAccessToken);
    }
}
