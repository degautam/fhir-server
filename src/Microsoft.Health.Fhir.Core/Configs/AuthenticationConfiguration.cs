// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Microsoft.Health.Fhir.Core.Configs
{
    public class AuthenticationConfiguration
    {
        public string Audience { get; set; }

        public string Authority { get; set; }

        /// <summary>
        /// Optional address of the issuer's OpenID Connect discovery document, when the server must read it from a
        /// different address than the one in <see cref="Authority"/>. For example on Azure Local, users reach Keycloak at its
        /// public address (the token issuer, <see cref="Authority"/>) while the server reads the discovery document and
        /// signing keys from Keycloak's in-cluster address. Tokens are still validated against the issuer the discovery
        /// document names. When unset, the discovery document is read from <c>{Authority}/.well-known/openid-configuration</c>.
        /// </summary>
        public string MetadataAddress { get; set; }
    }
}
