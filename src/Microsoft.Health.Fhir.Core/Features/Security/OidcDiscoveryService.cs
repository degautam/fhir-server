// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EnsureThat;
using Microsoft.Extensions.Logging;
using Microsoft.Health.Fhir.Core.Exceptions;
using Polly;
using Polly.Retry;

namespace Microsoft.Health.Fhir.Core.Features.Security
{
    /// <summary>
    /// Discovers OAuth2 authorization and token endpoints via OIDC discovery,
    /// with an Entra ID fallback when discovery is unavailable for an Entra ID authority.
    /// For any other OpenID Connect issuer (for example a Keycloak realm on Azure Local) there is no fallback:
    /// a failed discovery throws <see cref="OpenIdConfigurationException"/>.
    /// Registered as a singleton so that cached results are shared across all consumers.
    /// </summary>
    // TODO: Update DefaultTokenIntrospectionService to use this shared service in a follow-up PR.
    public class OidcDiscoveryService : IOidcDiscoveryService
    {
        // Named in log messages instead of the authority value, so no endpoint is logged for a non-Entra issuer.
        private const string AuthoritySettingName = "FhirServer:Security:Authentication:Authority";

        private const string IsEntraIdContextKey = "IsEntraIdAuthority";

        private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromHours(24);

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<OidcDiscoveryService> _logger;
        private readonly TimeSpan _cacheDuration;
        private readonly ConcurrentDictionary<string, (Uri AuthorizationEndpoint, Uri TokenEndpoint, string Issuer, string JwksUri, DateTimeOffset Timestamp)> _cache = new(StringComparer.Ordinal);

        private readonly AsyncRetryPolicy<HttpResponseMessage> _retryPolicy;

        public OidcDiscoveryService(IHttpClientFactory httpClientFactory, ILogger<OidcDiscoveryService> logger)
            : this(httpClientFactory, logger, DefaultCacheDuration)
        {
        }

        internal OidcDiscoveryService(IHttpClientFactory httpClientFactory, ILogger<OidcDiscoveryService> logger, TimeSpan cacheDuration)
        {
            EnsureArg.IsNotNull(httpClientFactory, nameof(httpClientFactory));
            EnsureArg.IsNotNull(logger, nameof(logger));

            _httpClientFactory = httpClientFactory;
            _logger = logger;
            _cacheDuration = cacheDuration;

            // Retry on network failures (HttpRequestException), timeouts (TaskCanceledException),
            // and transient HTTP status codes (429 Too Many Requests, 5xx server errors).
            _retryPolicy = Policy<HttpResponseMessage>
                .Handle<HttpRequestException>()
                .Or<TaskCanceledException>()
                .OrResult(r => IsTransientStatusCode(r.StatusCode))
                .WaitAndRetryAsync(
                    3,
                    retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt))
                        + TimeSpan.FromMilliseconds(RandomNumberGenerator.GetInt32(0, 1000)),
                    onRetry: (outcome, delay, retryCount, context) =>
                    {
                        if (context.TryGetValue(IsEntraIdContextKey, out object isEntraId) && isEntraId is false)
                        {
                            // Not an Entra ID authority (for example a Keycloak realm on Azure Local): the exception message can
                            // contain the issuer's host name, so log only its type, never the endpoint.
                            _logger.LogWarning(
                                "OIDC discovery retry {RetryCount} after {Delay}ms for the configured authority ({AuthoritySetting}). Status: {StatusCode}. Error: {ErrorType}",
                                retryCount,
                                (int)delay.TotalMilliseconds,
                                AuthoritySettingName,
                                outcome.Result?.StatusCode,
                                outcome.Exception?.GetType().Name);
                            return;
                        }

                        _logger.LogWarning(
                            outcome.Exception,
                            "OIDC discovery retry {RetryCount} after {Delay}ms. Status: {StatusCode}",
                            retryCount,
                            (int)delay.TotalMilliseconds,
                            outcome.Result?.StatusCode);
                    });
        }

        public async Task<(Uri AuthorizationEndpoint, Uri TokenEndpoint, string Issuer, string JwksUri)> ResolveEndpointsAsync(string authority, CancellationToken cancellationToken = default)
        {
            EnsureArg.IsNotNullOrWhiteSpace(authority, nameof(authority));

            string normalizedAuthority = authority.TrimEnd('/');

            if (_cache.TryGetValue(normalizedAuthority, out var cached))
            {
                if (DateTimeOffset.UtcNow - cached.Timestamp < _cacheDuration)
                {
                    return (cached.AuthorizationEndpoint, cached.TokenEndpoint, cached.Issuer, cached.JwksUri);
                }

                _cache.TryRemove(normalizedAuthority, out _);
            }

            var endpoints = await DiscoverEndpointsAsync(normalizedAuthority, cancellationToken);
            _cache.TryAdd(normalizedAuthority, (endpoints.AuthorizationEndpoint, endpoints.TokenEndpoint, endpoints.Issuer, endpoints.JwksUri, DateTimeOffset.UtcNow));
            return endpoints;
        }

        private async Task<(Uri AuthorizationEndpoint, Uri TokenEndpoint, string Issuer, string JwksUri)> DiscoverEndpointsAsync(string authority, CancellationToken cancellationToken)
        {
            // The Entra ID URL pattern is a fallback for Entra ID authorities only. For any other OpenID Connect issuer
            // (for example a Keycloak realm on Azure Local) a failed discovery is reported as such, with no fallback.
            bool isEntraIdAuthority = EntraIdAuthority.IsEntraIdAuthority(authority);

            try
            {
                string openIdConfigUrl = authority + "/.well-known/openid-configuration";

                using HttpClient httpClient = _httpClientFactory.CreateClient();
                using HttpResponseMessage response = await _retryPolicy.ExecuteAsync(
                    (_, ct) => httpClient.GetAsync(new Uri(openIdConfigUrl), ct),
                    new Polly.Context { [IsEntraIdContextKey] = isEntraIdAuthority },
                    cancellationToken);
                response.EnsureSuccessStatusCode();

                string json = await response.Content.ReadAsStringAsync(cancellationToken);
                using JsonDocument openIdConfig = JsonDocument.Parse(json);

                string authEndpoint = openIdConfig.RootElement.TryGetProperty("authorization_endpoint", out var authProp) ? authProp.GetString() : null;
                string tokenEndpoint = openIdConfig.RootElement.TryGetProperty("token_endpoint", out var tokenProp) ? tokenProp.GetString() : null;
                string issuer = openIdConfig.RootElement.TryGetProperty("issuer", out var issuerProp) ? issuerProp.GetString() : null;
                string jwksUri = openIdConfig.RootElement.TryGetProperty("jwks_uri", out var jwksProp) ? jwksProp.GetString() : null;

                if (!string.IsNullOrEmpty(authEndpoint) && !string.IsNullOrEmpty(tokenEndpoint))
                {
                    return (new Uri(authEndpoint), new Uri(tokenEndpoint), issuer, jwksUri);
                }

                if (isEntraIdAuthority)
                {
                    _logger.LogWarning("OIDC discovery document at {Url} did not contain authorization_endpoint or token_endpoint. Falling back to Entra ID URL pattern.", openIdConfigUrl);
                }
                else
                {
                    _logger.LogWarning(
                        "The OIDC discovery document of the configured authority ({AuthoritySetting}) did not contain authorization_endpoint or token_endpoint. The authority is not a Microsoft Entra ID authority, so no fallback endpoints are used.",
                        AuthoritySettingName);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is JsonException || ex is UriFormatException)
            {
                if (isEntraIdAuthority)
                {
                    _logger.LogWarning(ex, "Failed to fetch OIDC discovery document for authority {Authority}. Falling back to Entra ID URL pattern.", authority);
                }
                else
                {
                    // The exception message can contain the issuer's host name, so log only its type, never the endpoint.
                    _logger.LogWarning(
                        "Failed to fetch the OIDC discovery document of the configured authority ({AuthoritySetting}). Error: {ErrorType}, status: {StatusCode}. The authority is not a Microsoft Entra ID authority, so no fallback endpoints are used.",
                        AuthoritySettingName,
                        ex.GetType().Name,
                        (ex as HttpRequestException)?.StatusCode);
                }
            }

            if (!isEntraIdAuthority)
            {
                // No fallback to Entra ID (or any other) endpoints for a non-Entra issuer.
                throw new OpenIdConfigurationException();
            }

            // Fallback: assume Entra ID URL pattern
            return (
                new Uri(authority + "/oauth2/v2.0/authorize"),
                new Uri(authority + "/oauth2/v2.0/token"),
                authority + "/v2.0",
                authority + "/discovery/v2.0/keys");
        }

        private static bool IsTransientStatusCode(HttpStatusCode code) =>
            code == HttpStatusCode.TooManyRequests || (int)code >= 500;
    }
}
