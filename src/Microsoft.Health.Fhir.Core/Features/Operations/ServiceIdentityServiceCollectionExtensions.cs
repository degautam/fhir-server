// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using Azure.Core;
using EnsureThat;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Health.Fhir.Core.Features.Operations
{
    /// <summary>
    /// Registers the Azure Local service credential in place of the Azure managed-identity credentials.
    /// </summary>
    public static class ServiceIdentityServiceCollectionExtensions
    {
        // Bounds for the token endpoint client. A token response is a few kilobytes.
        private static readonly TimeSpan TokenEndpointTimeout = TimeSpan.FromSeconds(30);
        private const long MaxTokenResponseSize = 256 * 1024;

        /// <summary>
        /// Replaces every registration of <see cref="IAccessTokenProvider"/> (<see cref="AzureAccessTokenProvider"/>, system-assigned
        /// managed identity) and of <see cref="TokenCredential"/> (<c>DefaultAzureCredential</c>) with the Keycloak service-account
        /// credential, so that no Azure credential remains registered to fall back to.
        /// </summary>
        /// <remarks>
        /// Call it after every other registration. It changes only these two services: storage and database clients keep their own
        /// selection and use their native credentials (S3 keys, SQL login), never this token.
        /// </remarks>
        /// <param name="services">The service collection.</param>
        /// <param name="options">The validated service identity settings.</param>
        /// <returns>The same <paramref name="services"/>, for chaining.</returns>
        public static IServiceCollection AddServiceIdentityCredential(this IServiceCollection services, ServiceIdentityOptions options)
        {
            EnsureArg.IsNotNull(services, nameof(services));
            EnsureArg.IsNotNull(options, nameof(options));

            // A dedicated client with no retry policy: a rejected request is sent once and reported.
            services.AddHttpClient(KeycloakServiceAccountTokenCredential.HttpClientName, client =>
            {
                client.Timeout = TokenEndpointTimeout;
                client.MaxResponseContentBufferSize = MaxTokenResponseSize;
            });

            services.RemoveAll<ServiceIdentityOptions>();
            services.AddSingleton(options);

            // One instance, so that its token cache is shared by every consumer.
            services.RemoveAll<KeycloakServiceAccountTokenCredential>();
            services.AddSingleton<KeycloakServiceAccountTokenCredential>();

            services.RemoveAll<TokenCredential>();
            services.AddSingleton<TokenCredential>(provider => provider.GetRequiredService<KeycloakServiceAccountTokenCredential>());

            services.RemoveAll<IAccessTokenProvider>();
            services.AddTransient<IAccessTokenProvider, KeycloakServiceAccountAccessTokenProvider>();

            return services;
        }
    }
}
