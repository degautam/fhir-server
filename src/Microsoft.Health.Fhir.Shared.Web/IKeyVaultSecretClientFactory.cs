// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using Azure.Core;
using Azure.Security.KeyVault.Secrets;

namespace Microsoft.Health.Fhir.Web
{
    /// <summary>
    /// Creates the credential and the <see cref="SecretClient"/> used by the Azure Key Vault configuration source.
    /// </summary>
    /// <remarks>
    /// Only called when <c>KeyVault:Endpoint</c> has a value (Azure). With the endpoint unset or empty (Azure Local),
    /// secrets are read from environment variables and this factory is never called.
    /// It is also the replaceable seam for the vault credential and transport in tests.
    /// </remarks>
    internal interface IKeyVaultSecretClientFactory
    {
        /// <summary>
        /// Creates the credential used to authenticate to Azure Key Vault.
        /// </summary>
        /// <returns>The credential.</returns>
        TokenCredential CreateCredential();

        /// <summary>
        /// Creates the client that reads secrets from the vault.
        /// </summary>
        /// <param name="vaultUri">The vault URI from <c>KeyVault:Endpoint</c>.</param>
        /// <param name="credential">The credential returned by <see cref="CreateCredential"/>.</param>
        /// <returns>The secret client.</returns>
        SecretClient CreateSecretClient(Uri vaultUri, TokenCredential credential);
    }
}
