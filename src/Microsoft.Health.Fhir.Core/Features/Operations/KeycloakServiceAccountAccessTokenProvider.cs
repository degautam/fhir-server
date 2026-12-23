// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using EnsureThat;
using Microsoft.Extensions.Logging;

namespace Microsoft.Health.Fhir.Core.Features.Operations
{
    /// <summary>
    /// The Azure Local <see cref="IAccessTokenProvider"/>: gets access tokens for the application's own services from the
    /// site's identity provider (Keycloak) through <see cref="KeycloakServiceAccountTokenCredential"/>, in place of
    /// <see cref="AzureAccessTokenProvider"/> and its managed identity.
    /// </summary>
    /// <remarks>
    /// The resource is mapped to a scope exactly as <see cref="AzureAccessTokenProvider"/> does (<c>&lt;resource root&gt;/.default</c>);
    /// the credential sends it to the identity provider without the <c>/.default</c> suffix. Failures are reported to the caller
    /// with no fallback to another credential.
    /// </remarks>
    public sealed class KeycloakServiceAccountAccessTokenProvider : IAccessTokenProvider
    {
        private readonly KeycloakServiceAccountTokenCredential _credential;
        private readonly ILogger<KeycloakServiceAccountAccessTokenProvider> _logger;

        public KeycloakServiceAccountAccessTokenProvider(
            KeycloakServiceAccountTokenCredential credential,
            ILogger<KeycloakServiceAccountAccessTokenProvider> logger)
        {
            EnsureArg.IsNotNull(credential, nameof(credential));
            EnsureArg.IsNotNull(logger, nameof(logger));

            _credential = credential;
            _logger = logger;
        }

        /// <inheritdoc />
        public TokenCredential TokenCredential => _credential;

        /// <inheritdoc />
        public async Task<string> GetAccessTokenForResourceAsync(Uri resourceUri, CancellationToken cancellationToken)
        {
            EnsureArg.IsNotNull(resourceUri, nameof(resourceUri));

            // Same scope as AzureAccessTokenProvider (safe URI concatenation).
            Uri resourceUriScope = new Uri(resourceUri, "/.default");
            var accessTokenContext = new TokenRequestContext(scopes: [resourceUriScope.ToString()]);

            AccessToken accessToken = await _credential.GetTokenAsync(accessTokenContext, cancellationToken);

            if (string.IsNullOrEmpty(accessToken.Token))
            {
                _logger.LogWarning("Failed to retrieve access token");
                throw new AccessTokenProviderException(string.Format(CultureInfo.InvariantCulture, Core.Resources.CannotGetAccessToken, resourceUri));
            }

            return accessToken.Token;
        }
    }
}
