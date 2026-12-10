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

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Substitute for the Azure Key Vault HTTP endpoint, used as the <c>SecretClientOptions.Transport</c> of the
    /// production <c>KeyVaultSecretClientFactory</c>. It serves the synthetic secrets in <c>testdata/inputs/vault</c>,
    /// records every request as (host, method, path), and answers unauthenticated requests with a bearer challenge
    /// (a transport round-trip, not counted as an operation).
    /// </summary>
    internal sealed class SubstitutedKeyVault : HttpMessageHandler
    {
        private const string Challenge = "Bearer authorization=\"https://login.microsoftonline.com/00000000-0000-0000-0000-0000000b0003\", resource=\"https://vault.azure.net\"";

        private readonly object _sync = new();
        private readonly List<(string Host, string Method, string Path, bool Authenticated)> _requests = new();
        private IReadOnlyList<VaultSecret> _secrets;

        public SubstitutedKeyVault(Uri vaultUri, string vaultFile)
        {
            VaultUri = vaultUri;
            Serve(vaultFile);
        }

        public Uri VaultUri { get; }

        /// <summary>
        /// Gets or sets a failure (status, code, message) returned for the list operation.
        /// </summary>
        public (HttpStatusCode Status, string Code, string Message)? ListFailure { get; set; }

        public IReadOnlyList<(string Host, string Method, string Path, bool Authenticated)> Requests
        {
            get
            {
                lock (_sync)
                {
                    return _requests.ToList();
                }
            }
        }

        public int ListOperations => Requests.Count(r => r.Authenticated && r.Path == "/secrets");

        public IReadOnlyList<string> SecretGetNames => Requests
            .Where(r => r.Authenticated && r.Path.StartsWith("/secrets/", StringComparison.Ordinal))
            .Select(r => r.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)[1])
            .ToList();

        /// <summary>
        /// Switches the vault contents (for example to the next secret version).
        /// </summary>
        public void Serve(string vaultFile)
        {
            _secrets = BaselineTestData.LoadVaultSecrets(vaultFile);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(Send(request, cancellationToken));
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri.AbsolutePath.TrimEnd('/');
            bool authenticated = request.Headers.Authorization != null;

            lock (_sync)
            {
                _requests.Add((request.RequestUri.Host, request.Method.Method, path, authenticated));
            }

            if (!string.Equals(request.RequestUri.Host, VaultUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                return Json(HttpStatusCode.NotFound, new { error = new { code = "UnexpectedHost", message = "Synthetic: unexpected host." } }, request);
            }

            if (!authenticated)
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                challenge.Headers.TryAddWithoutValidation("WWW-Authenticate", Challenge);
                return challenge;
            }

            IReadOnlyList<VaultSecret> secrets = _secrets;

            if (path == "/secrets")
            {
                if (ListFailure is { } failure)
                {
                    return Json(failure.Status, new { error = new { code = failure.Code, message = failure.Message } }, request);
                }

                var list = new
                {
                    value = secrets.Select(s => new
                    {
                        id = new Uri(VaultUri, $"secrets/{s.Name}").ToString(),
                        attributes = new { enabled = s.Enabled, updated = s.UpdatedOn.ToUnixTimeSeconds() },
                    }).ToArray(),
                    nextLink = (string)null,
                };

                return Json(HttpStatusCode.OK, list, request);
            }

            string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            VaultSecret secret = segments.Length >= 2 && segments[0] == "secrets" ? secrets.FirstOrDefault(s => s.Name == segments[1]) : null;
            if (secret != null)
            {
                var body = new
                {
                    value = secret.Value,
                    id = new Uri(VaultUri, $"secrets/{secret.Name}/0123456789abcdef0123456789abcdef").ToString(),
                    attributes = new { enabled = secret.Enabled, updated = secret.UpdatedOn.ToUnixTimeSeconds() },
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
