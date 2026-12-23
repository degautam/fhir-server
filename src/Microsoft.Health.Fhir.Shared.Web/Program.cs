// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.IO;
using EnsureThat;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Health.Fhir.Api.Features.Binders;
using Microsoft.Health.Fhir.Api.OpenIddict.Extensions;

namespace Microsoft.Health.Fhir.Web
{
    internal static class Program
    {
        public static void Main(string[] args)
        {
            var host = CreateWebHostBuilder(args, new KeyVaultSecretClientFactory())
                .Build();

            host.Run();
        }

        /// <summary>
        /// Creates the web host builder used by <see cref="Main"/>.
        /// </summary>
        /// <param name="args">The command-line arguments.</param>
        /// <param name="keyVaultSecretClientFactory">Creates the Key Vault credential and client when <c>KeyVault:Endpoint</c> is set.</param>
        /// <returns>The web host builder.</returns>
        internal static IWebHostBuilder CreateWebHostBuilder(string[] args, IKeyVaultSecretClientFactory keyVaultSecretClientFactory)
        {
            EnsureArg.IsNotNull(keyVaultSecretClientFactory, nameof(keyVaultSecretClientFactory));

            return WebHost.CreateDefaultBuilder(args)
                .UseContentRoot(Path.GetDirectoryName(typeof(Program).Assembly.Location))
                .ConfigureAppConfiguration((hostContext, builder) => ConfigureAppConfiguration(builder, keyVaultSecretClientFactory))
                .UseStartup<Startup>();
        }

        /// <summary>
        /// Adds the application's configuration sources after the default host sources.
        /// </summary>
        /// <param name="builder">The configuration builder that already holds the default host sources.</param>
        /// <param name="keyVaultSecretClientFactory">Creates the Key Vault credential and client when <c>KeyVault:Endpoint</c> is set.</param>
        /// <remarks>
        /// Order: dictionary expansion of environment variables, then Azure Key Vault (only when <c>KeyVault:Endpoint</c>
        /// is set), then the development authentication environment (only when configured).
        /// On Azure Local, <c>KeyVault:Endpoint</c> is unset and secrets come from environment variables injected from
        /// Kubernetes Secrets created on site.
        /// </remarks>
        internal static void ConfigureAppConfiguration(IConfigurationBuilder builder, IKeyVaultSecretClientFactory keyVaultSecretClientFactory)
        {
            EnsureArg.IsNotNull(builder, nameof(builder));
            EnsureArg.IsNotNull(keyVaultSecretClientFactory, nameof(keyVaultSecretClientFactory));

            builder.Sources.Add(new GenericConfigurationSource(() => new DictionaryExpansionConfigurationProvider(new EnvironmentVariablesConfigurationProvider())));

            var builtConfig = builder.Build();

            builder.AddAzureKeyVaultIfConfigured(builtConfig, keyVaultSecretClientFactory);

            builder.AddDevelopmentAuthEnvironmentIfConfigured(builtConfig);
        }
    }
}
