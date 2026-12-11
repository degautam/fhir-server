// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

#nullable enable

using System;
using System.Collections.Generic;
using EnsureThat;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Health.Fhir.Core.Features.Operations
{
    /// <summary>
    /// The workload identity the server uses on Azure Local to call services that trust the site's identity provider
    /// (Keycloak): a Kubernetes projected service-account token exchanged at the identity provider's token endpoint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The values come from the variables that the Azure Local Recipe Pack sets on every container
    /// (<c>IDENTITY_TOKEN_FILE</c>, <c>IDENTITY_CLIENT_ID</c>, <c>IDENTITY_TOKEN_ENDPOINT</c>). When none of them is set, no
    /// Azure Local service credential is selected and the Azure managed-identity registrations stay unchanged.
    /// </para>
    /// <para>
    /// The token file is not read here: Kubernetes rotates it, so it is read again for every token request.
    /// Error messages name the settings but never echo their values.
    /// </para>
    /// </remarks>
    public sealed class ServiceIdentityOptions
    {
        /// <summary>
        /// The path of the projected Kubernetes service-account token, used as the client assertion.
        /// </summary>
        public const string TokenFileSettingName = "IDENTITY_TOKEN_FILE";

        /// <summary>
        /// The identity provider client the workload signs in as.
        /// </summary>
        public const string ClientIdSettingName = "IDENTITY_CLIENT_ID";

        /// <summary>
        /// The identity provider's token endpoint, where the service-account token is exchanged.
        /// </summary>
        public const string TokenEndpointSettingName = "IDENTITY_TOKEN_ENDPOINT";

        private ServiceIdentityOptions(string tokenFilePath, string clientId, Uri tokenEndpoint)
        {
            TokenFilePath = tokenFilePath;
            ClientId = clientId;
            TokenEndpoint = tokenEndpoint;
        }

        /// <summary>
        /// Gets the path of the projected service-account token file.
        /// </summary>
        public string TokenFilePath { get; }

        /// <summary>
        /// Gets the identity provider client ID.
        /// </summary>
        public string ClientId { get; }

        /// <summary>
        /// Gets the identity provider token endpoint (absolute <c>https</c> URI).
        /// </summary>
        public Uri TokenEndpoint { get; }

        /// <summary>
        /// Creates validated options.
        /// </summary>
        /// <param name="tokenFilePath">The value of <c>IDENTITY_TOKEN_FILE</c>.</param>
        /// <param name="clientId">The value of <c>IDENTITY_CLIENT_ID</c>.</param>
        /// <param name="tokenEndpoint">The value of <c>IDENTITY_TOKEN_ENDPOINT</c>.</param>
        /// <returns>The options.</returns>
        /// <exception cref="InvalidOperationException">A value is missing, empty or not usable.</exception>
        public static ServiceIdentityOptions Create(string? tokenFilePath, string? clientId, string? tokenEndpoint)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(tokenFilePath))
            {
                missing.Add(TokenFileSettingName);
            }

            if (string.IsNullOrWhiteSpace(clientId))
            {
                missing.Add(ClientIdSettingName);
            }

            if (string.IsNullOrWhiteSpace(tokenEndpoint))
            {
                missing.Add(TokenEndpointSettingName);
            }

            if (missing.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The Azure Local service credential needs '{TokenFileSettingName}', '{ClientIdSettingName}' and '{TokenEndpointSettingName}' together, but these settings are missing or empty: '{string.Join("', '", missing)}'. Set all three (the Azure Local Recipe Pack sets them on every container), or none of them to keep the Azure managed-identity credential.");
            }

            if (!Uri.TryCreate(tokenEndpoint!.Trim(), UriKind.Absolute, out Uri? endpointUri)
                || endpointUri.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrEmpty(endpointUri.Host)
                || !string.IsNullOrEmpty(endpointUri.UserInfo))
            {
                throw new InvalidOperationException(
                    $"The setting '{TokenEndpointSettingName}' must be an absolute https URI of the identity provider's token endpoint, for example the Keycloak realm's '/protocol/openid-connect/token' endpoint. The service-account token is sent to it over TLS.");
            }

            return new ServiceIdentityOptions(tokenFilePath!.Trim(), clientId!.Trim(), endpointUri);
        }

        /// <summary>
        /// Reads the Azure Local service credential settings from configuration.
        /// </summary>
        /// <param name="configuration">The application configuration (environment variables included).</param>
        /// <returns>The options, or <c>null</c> when none of the three settings is set (the Azure default).</returns>
        /// <exception cref="InvalidOperationException">
        /// Only some of the settings are set, or <c>IDENTITY_TOKEN_ENDPOINT</c> is not an absolute <c>https</c> URI.
        /// </exception>
        public static ServiceIdentityOptions? Read(IConfiguration configuration)
        {
            EnsureArg.IsNotNull(configuration, nameof(configuration));

            string? tokenFilePath = configuration[TokenFileSettingName];
            string? clientId = configuration[ClientIdSettingName];
            string? tokenEndpoint = configuration[TokenEndpointSettingName];

            if (string.IsNullOrWhiteSpace(tokenFilePath) && string.IsNullOrWhiteSpace(clientId) && string.IsNullOrWhiteSpace(tokenEndpoint))
            {
                return null;
            }

            return Create(tokenFilePath, clientId, tokenEndpoint);
        }
    }
}
