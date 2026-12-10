// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using EnsureThat;

namespace Microsoft.Health.Fhir.Web
{
    /// <summary>
    /// Production <see cref="IKeyVaultSecretClientFactory"/> for Azure: a system-assigned managed identity
    /// and a <see cref="SecretClient"/> with the default client options.
    /// </summary>
    internal sealed class KeyVaultSecretClientFactory : IKeyVaultSecretClientFactory
    {
        private readonly SecretClientOptions _clientOptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="KeyVaultSecretClientFactory"/> class with the default client options.
        /// No Azure SDK object is created until <see cref="CreateCredential"/> or <see cref="CreateSecretClient"/> is called.
        /// </summary>
        public KeyVaultSecretClientFactory()
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="KeyVaultSecretClientFactory"/> class.
        /// </summary>
        /// <param name="clientOptions">The client options, including the HTTP transport, used to create the <see cref="SecretClient"/>.</param>
        public KeyVaultSecretClientFactory(SecretClientOptions clientOptions)
        {
            EnsureArg.IsNotNull(clientOptions, nameof(clientOptions));

            _clientOptions = clientOptions;
        }

        /// <inheritdoc />
        public TokenCredential CreateCredential()
        {
            return new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
        }

        /// <inheritdoc />
        public SecretClient CreateSecretClient(Uri vaultUri, TokenCredential credential)
        {
            EnsureArg.IsNotNull(vaultUri, nameof(vaultUri));
            EnsureArg.IsNotNull(credential, nameof(credential));

            return _clientOptions == null
                ? new SecretClient(vaultUri, credential)
                : new SecretClient(vaultUri, credential, _clientOptions);
        }
    }
}
