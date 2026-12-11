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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.Health.Fhir.Web.UnitTests
{
    /// <summary>
    /// Substitute for the Azure Key Vault HTTP endpoint. It serves synthetic secrets, records every request,
    /// and answers unauthenticated requests with a bearer challenge so that the client asks the credential for a token.
    /// </summary>
    internal sealed class FakeKeyVaultHandler : HttpMessageHandler
    {
        private const string Challenge = "Bearer authorization=\"https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001\", resource=\"https://vault.azure.net\"";

        private readonly Uri _vaultUri;
        private readonly IReadOnlyDictionary<string, (string Value, bool Enabled)> _secrets;
        private readonly List<string> _requests = new();
        private readonly object _sync = new();

        public FakeKeyVaultHandler(Uri vaultUri, IReadOnlyDictionary<string, (string Value, bool Enabled)> secrets)
        {
            _vaultUri = vaultUri;
            _secrets = secrets;
        }

        /// <summary>
        /// Gets or sets the status returned for the list operation, instead of the secret list.
        /// </summary>
        public HttpStatusCode? ListFailureStatus { get; set; }

        /// <summary>
        /// Gets the requests received, as "host path".
        /// </summary>
        public IReadOnlyList<string> Requests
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
        /// Gets the number of authenticated list operations.
        /// </summary>
        public int ListOperations => Requests.Count(r => r.EndsWith(" /secrets", StringComparison.Ordinal));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(Send(request, cancellationToken));
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri.AbsolutePath.TrimEnd('/');

            if (request.Headers.Authorization == null)
            {
                lock (_sync)
                {
                    _requests.Add($"{request.RequestUri.Host} challenge");
                }

                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", Challenge);
                return challenge;
            }

            lock (_sync)
            {
                _requests.Add($"{request.RequestUri.Host} {path}");
            }

            if (path == "/secrets")
            {
                if (ListFailureStatus.HasValue)
                {
                    return Json(ListFailureStatus.Value, new { error = new { code = "Forbidden", message = "Synthetic: listing secrets is not allowed." } }, request);
                }

                var list = new
                {
                    value = _secrets.Select(s => new { id = new Uri(_vaultUri, $"secrets/{s.Key}").ToString(), attributes = new { enabled = s.Value.Enabled } }).ToArray(),
                    nextLink = (string)null,
                };

                return Json(HttpStatusCode.OK, list, request);
            }

            string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length >= 2 && segments[0] == "secrets" && _secrets.TryGetValue(segments[1], out (string Value, bool Enabled) secret))
            {
                var body = new
                {
                    value = secret.Value,
                    id = new Uri(_vaultUri, $"secrets/{segments[1]}/0123456789abcdef0123456789abcdef").ToString(),
                    attributes = new { enabled = secret.Enabled },
                };

                return Json(HttpStatusCode.OK, body, request);
            }

            return Json(HttpStatusCode.NotFound, new { error = new { code = "SecretNotFound", message = "Synthetic: not found." } }, request);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object body, HttpRequestMessage request)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
        }
    }
}
