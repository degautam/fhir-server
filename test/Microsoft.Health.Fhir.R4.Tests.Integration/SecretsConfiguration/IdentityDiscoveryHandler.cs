// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Substitute for OIDC identity discovery (rule R10). Serves <c>testdata/inputs/identity/openid-configuration.json</c> and a
    /// JWKS holding only the public part of an RSA key generated in memory for this instance. Every request is recorded as
    /// (host, method, path); a request for any other host or path is refused and recorded, so it fails the case.
    /// It is also the primary handler of every <c>IHttpClientFactory</c> client of the host, so no client can reach the network.
    /// Key material and minted tokens are never written to disk or logs.
    /// </summary>
    internal sealed class IdentityDiscoveryHandler : HttpMessageHandler
    {
        public const string KeyId = "baseline-kid-1";

        private readonly object _sync = new();
        private readonly List<string> _requests = new();
        private readonly RSA _rsa = RSA.Create(2048);
        private readonly string _openIdConfiguration;
        private readonly Uri _jwksUri;

        public IdentityDiscoveryHandler()
        {
            JsonObject document = BaselineTestData.Load("inputs/identity/openid-configuration.json");
            Issuer = new Uri(document["issuer"].GetValue<string>());
            _jwksUri = new Uri(document["jwks_uri"].GetValue<string>());
            _openIdConfiguration = document.ToJsonString();
        }

        public Uri Issuer { get; }

        /// <summary>
        /// Gets the recorded requests as "METHOD host/path".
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

        public IReadOnlyList<string> RequestsToOtherHosts => Requests.Where(r => !r.Split(' ')[1].StartsWith(Issuer.Host + "/", StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>
        /// Mints a signed token from a claims template in <c>testdata/inputs/tokens</c>. Lifetime offsets are relative to now.
        /// </summary>
        public string MintToken(string claimsFile)
        {
            JsonObject template = BaselineTestData.Load(claimsFile);
            var claims = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, JsonNode> claim in template["claims"].AsObject())
            {
                claims[claim.Key] = claim.Value is JsonArray array
                    ? array.Select(v => v.GetValue<string>()).ToArray()
                    : claim.Value.GetValue<string>();
            }

            DateTime now = DateTime.UtcNow;
            JsonNode lifetime = template["lifetime"];
            DateTime notBefore = now.AddSeconds(lifetime["notBeforeOffsetSeconds"].GetValue<int>());
            DateTime expires = now.AddSeconds(lifetime["expiresOffsetSeconds"].GetValue<int>());

            var descriptor = new SecurityTokenDescriptor
            {
                Claims = claims,
                NotBefore = notBefore,
                IssuedAt = notBefore,
                Expires = expires,
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256),
            };

            return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
        }

        public HttpResponseMessage Handle(HttpRequestMessage request)
        {
            Uri uri = request.RequestUri;
            lock (_sync)
            {
                _requests.Add($"{request.Method} {uri.Host}{uri.AbsolutePath}");
            }

            if (string.Equals(uri.Host, Issuer.Host, StringComparison.OrdinalIgnoreCase))
            {
                if (uri.AbsolutePath == "/.well-known/openid-configuration")
                {
                    return Json(_openIdConfiguration, request);
                }

                if (uri.AbsolutePath == _jwksUri.AbsolutePath)
                {
                    return Json(CreateJwks(), request);
                }
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(Handle(request));
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Handle(request);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _rsa.Dispose();
            }

            base.Dispose(disposing);
        }

        private string CreateJwks()
        {
            RSAParameters parameters = _rsa.ExportParameters(includePrivateParameters: false);
            var jwks = new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA",
                        use = "sig",
                        alg = "RS256",
                        kid = KeyId,
                        n = Base64UrlEncoder.Encode(parameters.Modulus),
                        e = Base64UrlEncoder.Encode(parameters.Exponent),
                    },
                },
            };

            return JsonSerializer.Serialize(jwks);
        }

        private static HttpResponseMessage Json(string body, HttpRequestMessage request)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
        }
    }
}
