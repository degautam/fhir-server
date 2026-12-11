// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.Health.Fhir.Core.Features.Security
{
    /// <summary>
    /// Recognizes Microsoft Entra ID authorities, so that Entra-only behavior (the Entra URL pattern used when OIDC discovery
    /// is unavailable) is kept for Entra ID and never applied to another OpenID Connect issuer, such as a Keycloak realm on
    /// Azure Local.
    /// </summary>
    /// <remarks>
    /// Nothing here contacts an endpoint. An authority is treated as Entra ID when its host is a Microsoft Entra ID sign-in
    /// host, or when its last path segment is <c>v2.0</c> (the Entra ID v2 authority shape, which the AAD SMART on FHIR proxy
    /// also relies on). Every other authority is a generic OpenID Connect issuer.
    /// </remarks>
    public static class EntraIdAuthority
    {
        private static readonly HashSet<string> EntraIdHosts = new(StringComparer.OrdinalIgnoreCase)
        {
            "login.microsoftonline.com",
            "login.microsoft.com",
            "login.windows.net",
            "sts.windows.net",
            "login.microsoftonline.us",
            "login-us.microsoftonline.com",
            "login.chinacloudapi.cn",
            "login.partner.microsoftonline.cn",
        };

        private static readonly string[] EntraIdHostSuffixes =
        {
            ".ciamlogin.com",
            ".b2clogin.com",
        };

        /// <summary>
        /// Returns whether <paramref name="authority"/> is a Microsoft Entra ID authority.
        /// </summary>
        /// <param name="authority">The configured authority.</param>
        /// <returns><c>true</c> for a Microsoft Entra ID authority; <c>false</c> for any other issuer, or when the value is not an absolute URI.</returns>
        public static bool IsEntraIdAuthority(string authority)
        {
            if (string.IsNullOrWhiteSpace(authority) || !Uri.TryCreate(authority.Trim(), UriKind.Absolute, out Uri uri) || string.IsNullOrEmpty(uri.Host))
            {
                return false;
            }

            if (EntraIdHosts.Contains(uri.Host) || EntraIdHostSuffixes.Any(suffix => uri.Host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            string lastSegment = uri.AbsolutePath.TrimEnd('/').Split('/').LastOrDefault();
            return string.Equals(lastSegment, "v2.0", StringComparison.OrdinalIgnoreCase);
        }
    }
}
