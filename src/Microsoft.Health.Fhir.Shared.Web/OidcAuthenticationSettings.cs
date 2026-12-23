// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

#nullable enable

using System;
using EnsureThat;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Features.Security;

namespace Microsoft.Health.Fhir.Shared.Web
{
    /// <summary>
    /// Startup checks for the JWT bearer sign-in settings of an OpenID Connect issuer other than Microsoft Entra ID, such as a
    /// Keycloak realm on Azure Local.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The issuer is chosen by configuration only: <c>FhirServer:Security:Authentication:Authority</c> is the realm URL
    /// (<c>https://&lt;keycloak&gt;/realms/&lt;realm&gt;</c>) and <c>FhirServer:Security:Authentication:Audience</c> is the API's
    /// client ID in the realm. Tokens are validated exactly as for Entra ID: signature from the issuer's discovery document and
    /// JWKS over TLS (the site CA is trusted through <c>SSL_CERT_FILE</c>), issuer, audience and lifetime.
    /// </para>
    /// <para>
    /// Entra ID authorities and an unset authority keep today's behavior, so the Azure defaults are unchanged.
    /// Error messages name the setting but never echo its value.
    /// </para>
    /// </remarks>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "Referenced by other assembles via shared projects.")]
    public static class OidcAuthenticationSettings
    {
        /// <summary>
        /// The configuration key of the issuer (authority).
        /// </summary>
        public const string AuthoritySettingName = "FhirServer:Security:Authentication:Authority";

        /// <summary>
        /// The environment variable form of <see cref="AuthoritySettingName"/>.
        /// </summary>
        public const string AuthorityEnvironmentVariableName = "FhirServer__Security__Authentication__Authority";

        /// <summary>
        /// The configuration key of the audience (the API's client ID in the realm).
        /// </summary>
        public const string AudienceSettingName = "FhirServer:Security:Authentication:Audience";

        /// <summary>
        /// The environment variable form of <see cref="AudienceSettingName"/>.
        /// </summary>
        public const string AudienceEnvironmentVariableName = "FhirServer__Security__Authentication__Audience";

        /// <summary>
        /// The configuration key of the optional discovery document address (for example Keycloak's in-cluster address).
        /// </summary>
        public const string MetadataAddressSettingName = "FhirServer:Security:Authentication:MetadataAddress";

        /// <summary>
        /// The environment variable form of <see cref="MetadataAddressSettingName"/>.
        /// </summary>
        public const string MetadataAddressEnvironmentVariableName = "FhirServer__Security__Authentication__MetadataAddress";

        /// <summary>
        /// Checks the sign-in settings when security is enabled and the authority is an OpenID Connect issuer other than
        /// Microsoft Entra ID: the authority must be an absolute <c>https</c> URI and the audience must be set.
        /// </summary>
        /// <param name="securityConfiguration">The bound security configuration.</param>
        /// <exception cref="InvalidOperationException">A required setting is missing or not usable.</exception>
        public static void Validate(SecurityConfiguration securityConfiguration)
        {
            EnsureArg.IsNotNull(securityConfiguration, nameof(securityConfiguration));

            if (!securityConfiguration.Enabled)
            {
                return;
            }

            string? authority = securityConfiguration.Authentication?.Authority;
            if (string.IsNullOrWhiteSpace(authority) || EntraIdAuthority.IsEntraIdAuthority(authority))
            {
                // Unset or Microsoft Entra ID: the Azure configuration, unchanged.
                return;
            }

            if (!Uri.TryCreate(authority.Trim(), UriKind.Absolute, out Uri? authorityUri)
                || authorityUri.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrEmpty(authorityUri.Host))
            {
                throw new InvalidOperationException(
                    $"The setting '{AuthorityEnvironmentVariableName}' ('{AuthoritySettingName}') must be an absolute https URI of the OpenID Connect issuer, for example the Keycloak realm URL. Its discovery document and signing keys are read over TLS.");
            }

            if (string.IsNullOrWhiteSpace(securityConfiguration.Authentication?.Audience))
            {
                throw new InvalidOperationException(
                    $"The required setting '{AudienceEnvironmentVariableName}' ('{AudienceSettingName}') is missing or empty. Set it to the FHIR API's client ID at the OpenID Connect issuer named by '{AuthorityEnvironmentVariableName}'.");
            }

            string? metadataAddress = securityConfiguration.Authentication?.MetadataAddress;
            if (!string.IsNullOrWhiteSpace(metadataAddress)
                && (!Uri.TryCreate(metadataAddress.Trim(), UriKind.Absolute, out Uri? metadataUri)
                    || metadataUri.Scheme != Uri.UriSchemeHttps
                    || string.IsNullOrEmpty(metadataUri.Host)))
            {
                throw new InvalidOperationException(
                    $"The setting '{MetadataAddressEnvironmentVariableName}' ('{MetadataAddressSettingName}') must be an absolute https URI of the issuer's OpenID Connect discovery document, for example the in-cluster Keycloak realm URL followed by /.well-known/openid-configuration.");
            }
        }
    }
}
