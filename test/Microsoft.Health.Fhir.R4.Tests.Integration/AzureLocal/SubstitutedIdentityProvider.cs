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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// In-process substitute for an OpenID Connect issuer (Keycloak realm or Entra-shaped authority), the only mocked boundary of the
    /// TC-KC cases (<c>infra-decision-table.md</c> rows "Keycloak realm fhir OIDC discovery and JWKS" and "Entra ID OIDC discovery and JWKS").
    /// It serves the behaviors of <c>testdata/inputs/identity/discovery-behaviors.json</c> for the host of the configured authority, and
    /// mints tokens from <c>testdata/inputs/tokens/tokens.claims.json</c> with in-memory RSA-2048 keys, one per <c>kid</c> (rule R10).
    /// A JWKS publishes only the key named by its behavior, so a token signed with any other key is "unpublished".
    /// Every request is recorded as <c>METHOD host/path</c>; a request for a host or path that no served behavior lists is answered
    /// with 599 and recorded as a tripwire violation. Key material and minted tokens are never written to disk or logs.
    /// </summary>
    internal sealed class SubstitutedIdentityProvider : IDisposable
    {
        public const string BehaviorsFile = "inputs/identity/discovery-behaviors.json";
        public const string TokensFile = "inputs/tokens/tokens.claims.json";

        private const int UnlistedStatusCode = 599;
        private static readonly Regex RuntimeJwkKeyId = new(@"kid\s+(?<kid>\S+)\s*$", RegexOptions.Compiled);

        private readonly object _sync = new();
        private readonly List<string> _requests = new();
        private readonly List<string> _violations = new();
        private readonly ConcurrentDictionary<string, RSA> _keys = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Route> _routes = new(StringComparer.OrdinalIgnoreCase);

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

        /// <summary>
        /// Gets the requests for a host or path no served behavior lists (answered with 599).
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
        /// Gets the hosts of every recorded request.
        /// </summary>
        public IReadOnlyList<string> RequestedHosts => Requests.Select(r => r.Split(' ')[1].Split('/')[0]).ToList();

        /// <summary>
        /// Serves the named behavior of <c>discovery-behaviors.json</c> on the host of <paramref name="authority"/>.
        /// </summary>
        public SubstitutedIdentityProvider Serve(string behavior, Uri authority)
        {
            return Serve(behavior, authority, overrideStatus: null);
        }

        /// <summary>
        /// Serves the named behavior with every route answering <paramref name="overrideStatus"/> instead (used only where a case states
        /// the outage itself, for example the Entra twin of TC-KC-013, "discovery 503").
        /// </summary>
        public SubstitutedIdentityProvider Serve(string behavior, Uri authority, int? overrideStatus)
        {
            JsonObject definition = AzureLocalTestData.Load(BehaviorsFile)[behavior]?.AsObject()
                ?? throw new InvalidOperationException($"Behavior '{behavior}' is not defined in '{BehaviorsFile}'.");

            foreach (KeyValuePair<string, JsonNode> route in definition)
            {
                string path = route.Value["path"].GetValue<string>();
                int status = overrideStatus ?? route.Value["status"].GetValue<int>();
                string body = route.Value["body"].GetValue<string>();
                _routes[$"{authority.Host}{path}"] = new Route(status, ResolveBody(body, status));
            }

            return this;
        }

        /// <summary>
        /// Gets the number of requests recorded for <paramref name="path"/> on any host.
        /// </summary>
        public int CountRequests(string path)
        {
            return Requests.Count(r => string.Equals(PathOf(r), path, StringComparison.Ordinal));
        }

        /// <summary>
        /// Mints the named token of <c>tokens.claims.json</c>: RS256 with the template's <c>kid</c>, signed with that kid's in-memory key;
        /// <c>nbf</c>/<c>exp</c> relative to now and <c>iat</c> = <c>nbf</c>.
        /// </summary>
        public string MintToken(string name)
        {
            JsonObject template = AzureLocalTestData.Load(TokensFile)["tokens"]?[name]?.AsObject()
                ?? throw new InvalidOperationException($"Token '{name}' is not defined in '{TokensFile}'.");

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
            string kid = template["kid"].GetValue<string>();

            var descriptor = new SecurityTokenDescriptor
            {
                Claims = claims,
                NotBefore = notBefore,
                IssuedAt = notBefore,
                Expires = expires,
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(KeyFor(kid)) { KeyId = kid }, SecurityAlgorithms.RsaSha256),
            };

            return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
        }

        /// <summary>
        /// Answers a request from the host under test (the composer's identity boundary): a served route, or 599 for anything else.
        /// </summary>
        public HttpResponseMessage Handle(HttpRequestMessage request)
        {
            Uri uri = request.RequestUri;
            string entry = $"{request.Method} {uri.Host}{uri.AbsolutePath}";

            Route route;
            lock (_sync)
            {
                _requests.Add(entry);
                if (!_routes.TryGetValue($"{uri.Host}{uri.AbsolutePath}", out route))
                {
                    _violations.Add(entry);
                }
            }

            if (route == null)
            {
                return new HttpResponseMessage((HttpStatusCode)UnlistedStatusCode) { RequestMessage = request };
            }

            string body = route.Body();
            return new HttpResponseMessage((HttpStatusCode)route.Status)
            {
                Content = new StringContent(body, Encoding.UTF8, route.Status == 200 ? "application/json" : "text/plain"),
                RequestMessage = request,
            };
        }

        public void Dispose()
        {
            foreach (RSA key in _keys.Values)
            {
                key.Dispose();
            }

            _keys.Clear();
        }

        private static string PathOf(string entry)
        {
            string target = entry.Split(' ')[1];
            int slash = target.IndexOf('/', StringComparison.Ordinal);
            return slash < 0 ? "/" : target.Substring(slash);
        }

        private Func<string> ResolveBody(string body, int status)
        {
            if (status != 200)
            {
                return () => body;
            }

            if (body.StartsWith("inputs/", StringComparison.Ordinal))
            {
                string document = AzureLocalTestData.Load(body).ToJsonString();
                return () => document;
            }

            Match runtimeJwk = RuntimeJwkKeyId.Match(body);
            if (body.StartsWith("runtime:", StringComparison.Ordinal) && runtimeJwk.Success)
            {
                string kid = runtimeJwk.Groups["kid"].Value;
                return () => CreateJwks(kid);
            }

            throw new NotSupportedException($"Body '{body}' of '{BehaviorsFile}' is not supported by this substitute.");
        }

        private RSA KeyFor(string kid)
        {
            return _keys.GetOrAdd(kid, _ => RSA.Create(2048));
        }

        private string CreateJwks(string kid)
        {
            RSAParameters parameters = KeyFor(kid).ExportParameters(includePrivateParameters: false);
            var jwks = new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA",
                        use = "sig",
                        alg = "RS256",
                        kid,
                        n = Base64UrlEncoder.Encode(parameters.Modulus),
                        e = Base64UrlEncoder.Encode(parameters.Exponent),
                    },
                },
            };

            return JsonSerializer.Serialize(jwks);
        }

        private sealed record Route(int Status, Func<string> Body);
    }
}
