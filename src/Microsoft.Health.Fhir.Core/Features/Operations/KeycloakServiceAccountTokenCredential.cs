// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using EnsureThat;
using Microsoft.Extensions.Logging;

namespace Microsoft.Health.Fhir.Core.Features.Operations
{
    /// <summary>
    /// The Azure Local service credential: exchanges the pod's projected Kubernetes service-account token at the site's
    /// identity provider (Keycloak) for an access token, with the OAuth 2.0 client credentials grant and the service-account
    /// token as the client assertion (RFC 7523, <c>urn:ietf:params:oauth:client-assertion-type:jwt-bearer</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// It derives from the <see cref="TokenCredential"/> abstraction so that it can take the place of the Azure managed-identity
    /// credential in dependency injection. It uses no <c>Azure.Identity</c> type, contacts only <c>IDENTITY_TOKEN_ENDPOINT</c>
    /// and never falls back to another credential: every failure is reported to the caller.
    /// </para>
    /// <para>
    /// The token file is read again for each token request, so Kubernetes token rotation needs no restart. Access tokens are
    /// cached per scope until shortly before they expire. A requested scope ending in <c>/.default</c> (the Azure resource form)
    /// is sent without that suffix. Tokens, the assertion, the client ID and the endpoint are never logged or put in exception
    /// messages. TLS trusts the site CA through <c>SSL_CERT_FILE</c>; certificate validation is never turned off.
    /// </para>
    /// <para>
    /// Only the application's own services, and on-site services that trust the realm, accept these tokens. Databases and
    /// object stores use their own credentials from Kubernetes Secrets (SQL login, S3 keys) and never receive this token.
    /// </para>
    /// </remarks>
    public sealed class KeycloakServiceAccountTokenCredential : TokenCredential
    {
        /// <summary>
        /// The name of the <see cref="IHttpClientFactory"/> client used for the token endpoint. It has no retry policy, so a
        /// rejected request is sent once.
        /// </summary>
        public const string HttpClientName = "ServiceIdentityTokenEndpoint";

        internal const string ClientAssertionType = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";

        private const string AzureDefaultScopeSuffix = "/.default";

        // Refresh before expiry, by at most this much (or half the lifetime for short-lived tokens).
        private static readonly TimeSpan MaximumRefreshMargin = TimeSpan.FromSeconds(30);

        // OAuth 2.0 error codes are short ASCII tokens (RFC 6749 section 5.2); anything else is not repeated.
        private static readonly Regex OAuthErrorCodePattern = new("^[A-Za-z0-9_.-]{1,64}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        private readonly ServiceIdentityOptions _options;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<KeycloakServiceAccountTokenCredential> _logger;
        private readonly TimeProvider _timeProvider;
        private readonly ConcurrentDictionary<string, CachedToken> _cache = new(StringComparer.Ordinal);

        /// <summary>
        /// Initializes a new instance of the <see cref="KeycloakServiceAccountTokenCredential"/> class.
        /// </summary>
        /// <param name="options">The validated service identity settings.</param>
        /// <param name="httpClientFactory">The HTTP client factory; the <see cref="HttpClientName"/> client is used.</param>
        /// <param name="logger">The logger.</param>
        public KeycloakServiceAccountTokenCredential(
            ServiceIdentityOptions options,
            IHttpClientFactory httpClientFactory,
            ILogger<KeycloakServiceAccountTokenCredential> logger)
            : this(options, httpClientFactory, logger, TimeProvider.System)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="KeycloakServiceAccountTokenCredential"/> class.
        /// </summary>
        /// <param name="options">The validated service identity settings.</param>
        /// <param name="httpClientFactory">The HTTP client factory; the <see cref="HttpClientName"/> client is used.</param>
        /// <param name="logger">The logger.</param>
        /// <param name="timeProvider">The clock used for token expiry.</param>
        public KeycloakServiceAccountTokenCredential(
            ServiceIdentityOptions options,
            IHttpClientFactory httpClientFactory,
            ILogger<KeycloakServiceAccountTokenCredential> logger,
            TimeProvider timeProvider)
        {
            EnsureArg.IsNotNull(options, nameof(options));
            EnsureArg.IsNotNull(httpClientFactory, nameof(httpClientFactory));
            EnsureArg.IsNotNull(logger, nameof(logger));
            EnsureArg.IsNotNull(timeProvider, nameof(timeProvider));

            _options = options;
            _httpClientFactory = httpClientFactory;
            _logger = logger;
            _timeProvider = timeProvider;
        }

        /// <inheritdoc />
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            // TokenCredential requires a synchronous form; the token endpoint is only reached asynchronously.
            return GetTokenAsync(requestContext, cancellationToken).AsTask().GetAwaiter().GetResult();
        }

        /// <inheritdoc />
        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            string scope = MapScope(requestContext.Scopes);

            if (_cache.TryGetValue(scope, out CachedToken? cached) && _timeProvider.GetUtcNow() < cached.RefreshAfter)
            {
                return cached.Token;
            }

            string assertion = ReadServiceAccountToken();

            DateTimeOffset requestedAt = _timeProvider.GetUtcNow();
            (string accessToken, TimeSpan lifetime) = await RequestTokenAsync(assertion, scope, cancellationToken);

            DateTimeOffset expiresOn = requestedAt + lifetime;
            TimeSpan margin = lifetime / 2 < MaximumRefreshMargin ? lifetime / 2 : MaximumRefreshMargin;
            var token = new AccessToken(accessToken, expiresOn);
            _cache[scope] = new CachedToken(token, expiresOn - margin);

            _logger.LogInformation("Obtained a service-account access token from the identity provider; it expires in {ExpiresInSeconds} s.", (long)lifetime.TotalSeconds);

            return token;
        }

        /// <summary>
        /// Maps the requested scopes to the identity provider's <c>scope</c> parameter: each scope with a trailing
        /// <c>/.default</c> removed, separated by spaces. Returns an empty string when no scope is requested.
        /// </summary>
        internal static string MapScope(IEnumerable<string>? scopes)
        {
            if (scopes == null)
            {
                return string.Empty;
            }

            IEnumerable<string> mapped = scopes
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Select(s => s.EndsWith(AzureDefaultScopeSuffix, StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - AzureDefaultScopeSuffix.Length) : s)
                .Where(s => s.Length > 0);

            return string.Join(' ', mapped);
        }

        private string ReadServiceAccountToken()
        {
            string content;
            try
            {
                content = File.ReadAllText(_options.TokenFilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
            {
                // The path and the exception message (which contains the path) are not repeated.
                _logger.LogWarning("The service-account token file named by {SettingName} could not be read ({ExceptionType}).", ServiceIdentityOptions.TokenFileSettingName, ex.GetType().Name);
                throw new AccessTokenProviderException(
                    $"The service-account token file named by '{ServiceIdentityOptions.TokenFileSettingName}' does not exist or could not be read. Check that the projected service-account token is mounted at that path.");
            }

            content = content.TrimEnd('\r', '\n');
            if (string.IsNullOrWhiteSpace(content))
            {
                _logger.LogWarning("The service-account token file named by {SettingName} is empty.", ServiceIdentityOptions.TokenFileSettingName);
                throw new AccessTokenProviderException(
                    $"The service-account token file named by '{ServiceIdentityOptions.TokenFileSettingName}' is empty. Check that the projected service-account token is mounted at that path.");
            }

            return content;
        }

        private async Task<(string AccessToken, TimeSpan Lifetime)> RequestTokenAsync(string assertion, string scope, CancellationToken cancellationToken)
        {
            var form = new List<KeyValuePair<string, string>>
            {
                new("grant_type", "client_credentials"),
                new("client_id", _options.ClientId),
                new("client_assertion_type", ClientAssertionType),
                new("client_assertion", assertion),
            };

            if (scope.Length > 0)
            {
                form.Add(new("scope", scope));
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, _options.TokenEndpoint)
            {
                Content = new FormUrlEncodedContent(form),
            };

            HttpClient httpClient = _httpClientFactory.CreateClient(HttpClientName);

            HttpResponseMessage response;
            try
            {
                response = await httpClient.SendAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                // The exception message can contain the endpoint; only its type is reported.
                _logger.LogWarning("The service-account token request to the identity provider failed ({ExceptionType}).", ex.GetType().Name);
                throw new AccessTokenProviderException(
                    $"The identity provider token endpoint named by '{ServiceIdentityOptions.TokenEndpointSettingName}' could not be reached ({ex.GetType().Name}). No other credential is tried.");
            }

            using (response)
            {
                string body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    int status = (int)response.StatusCode;
                    string? errorCode = TryReadOAuthErrorCode(body);
                    _logger.LogWarning("The identity provider rejected the service-account token request with status {StatusCode} ({ErrorCode}).", status, errorCode ?? "no error code");
                    throw new AccessTokenProviderException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "The identity provider token endpoint named by '{0}' returned status {1}{2} for the client named by '{3}'. No other credential is tried.",
                            ServiceIdentityOptions.TokenEndpointSettingName,
                            status,
                            errorCode == null ? string.Empty : $" ({errorCode})",
                            ServiceIdentityOptions.ClientIdSettingName));
                }

                return ParseTokenResponse(body);
            }
        }

        private (string AccessToken, TimeSpan Lifetime) ParseTokenResponse(string body)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                JsonElement root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("access_token", out JsonElement accessTokenElement)
                    || accessTokenElement.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(accessTokenElement.GetString()))
                {
                    throw InvalidResponse("it has no access token");
                }

                if (root.TryGetProperty("token_type", out JsonElement tokenTypeElement)
                    && !(tokenTypeElement.ValueKind == JsonValueKind.String && string.Equals(tokenTypeElement.GetString(), "Bearer", StringComparison.OrdinalIgnoreCase)))
                {
                    throw InvalidResponse("its token type is not Bearer");
                }

                TimeSpan lifetime = TimeSpan.Zero;
                if (root.TryGetProperty("expires_in", out JsonElement expiresInElement))
                {
                    long seconds;
                    if (expiresInElement.ValueKind == JsonValueKind.Number && expiresInElement.TryGetInt64(out seconds))
                    {
                        lifetime = TimeSpan.FromSeconds(Math.Max(0, seconds));
                    }
                    else if (expiresInElement.ValueKind == JsonValueKind.String
                        && long.TryParse(expiresInElement.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds))
                    {
                        lifetime = TimeSpan.FromSeconds(Math.Max(0, seconds));
                    }
                    else
                    {
                        throw InvalidResponse("its expires_in is not a number");
                    }
                }

                return (accessTokenElement.GetString()!, lifetime);
            }
            catch (JsonException)
            {
                throw InvalidResponse("it is not JSON");
            }
        }

        private AccessTokenProviderException InvalidResponse(string reason)
        {
            _logger.LogWarning("The identity provider returned an unusable service-account token response: {Reason}.", reason);
            return new AccessTokenProviderException(
                $"The identity provider token endpoint named by '{ServiceIdentityOptions.TokenEndpointSettingName}' returned an unusable token response: {reason}.");
        }

        private static string? TryReadOAuthErrorCode(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return null;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("error", out JsonElement error)
                    && error.ValueKind == JsonValueKind.String)
                {
                    string? code = error.GetString();
                    return code != null && OAuthErrorCodePattern.IsMatch(code) ? code : null;
                }
            }
            catch (JsonException)
            {
                // Not an OAuth error response (for example a plain-text 503 page); its content is not repeated.
            }

            return null;
        }

        private sealed record CachedToken(AccessToken Token, DateTimeOffset RefreshAfter);
    }
}
