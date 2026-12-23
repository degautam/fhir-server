// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Security.KeyVault.Secrets;
using EnsureThat;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Health.Fhir.Web
{
    /// <summary>
    /// Selects where secret-backed settings come from, at startup, from <c>KeyVault:Endpoint</c>.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>Azure: the endpoint is the vault URI. Azure Key Vault is added as a configuration source,
    /// and a secret named <c>Section--Key</c> becomes the setting <c>Section:Key</c>.</description></item>
    /// <item><description>Azure Local: the endpoint is unset or empty. Nothing is added; the same settings come from
    /// environment variables named <c>Section__Key</c>, injected from Kubernetes Secrets created on site.
    /// No vault client or credential is created, and a missing value never falls back to Key Vault.</description></item>
    /// </list>
    /// </remarks>
    internal static class KeyVaultConfigurationBuilderExtensions
    {
        /// <summary>
        /// The setting that holds the Azure Key Vault URI.
        /// </summary>
        internal const string KeyVaultEndpointSettingName = "KeyVault:Endpoint";

        /// <summary>
        /// Adds Azure Key Vault as a configuration source only when <c>KeyVault:Endpoint</c> has a value.
        /// </summary>
        /// <param name="builder">The configuration builder.</param>
        /// <param name="configuration">The configuration built from the sources added so far.</param>
        /// <param name="clientFactory">Creates the credential and the secret client when the vault is used.</param>
        /// <returns>The same <paramref name="builder"/>, for chaining.</returns>
        /// <exception cref="InvalidOperationException">The endpoint has a value that is not a valid URI.</exception>
        internal static IConfigurationBuilder AddAzureKeyVaultIfConfigured(
            this IConfigurationBuilder builder,
            IConfiguration configuration,
            IKeyVaultSecretClientFactory clientFactory)
        {
            EnsureArg.IsNotNull(builder, nameof(builder));
            EnsureArg.IsNotNull(configuration, nameof(configuration));
            EnsureArg.IsNotNull(clientFactory, nameof(clientFactory));

            string keyVaultEndpoint = configuration[KeyVaultEndpointSettingName];

            // Only null or empty selects environment variables. A whitespace-only or malformed value is a
            // configuration error and must fail startup rather than silently select a different source.
            if (string.IsNullOrEmpty(keyVaultEndpoint))
            {
                return builder;
            }

            Uri vaultUri;
            try
            {
                vaultUri = new Uri(keyVaultEndpoint);
            }
            catch (UriFormatException ex)
            {
                // The value is not included in the message.
                throw new InvalidOperationException(
                    $"The setting '{KeyVaultEndpointSettingName}' is not a valid URI. Set it to the Azure Key Vault URI, or leave it unset or empty to read secrets from environment variables.",
                    ex);
            }

            TokenCredential credential = clientFactory.CreateCredential();
            SecretClient secretClient = clientFactory.CreateSecretClient(vaultUri, credential);

            return builder.AddAzureKeyVault(secretClient, new AzureKeyVaultConfigurationOptions());
        }
    }
}
