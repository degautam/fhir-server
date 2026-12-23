// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Security.KeyVault.Secrets;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Health.Fhir.Api.Features.Security;
using Microsoft.Health.Fhir.Azure.IntegrationDataStore;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;
using Microsoft.Health.Fhir.Core.Features.Persistence;
using Microsoft.Health.Fhir.Core.Features.Search;
using Microsoft.Health.Fhir.Core.Models;
using Microsoft.Health.Fhir.CosmosDb.Core.Configs;
using Microsoft.Health.Fhir.CosmosDb.Core.Features.Storage;
using Microsoft.Health.Fhir.Web;
using Microsoft.Health.SqlServer;
using NSubstitute;
using NSubstitute.Extensions;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Composes the R4 host through the production <see cref="Program.CreateWebHostBuilder"/> (configuration composition,
    /// <c>Startup</c>, authentication and authorization all real), replaces Kestrel with <c>TestServer</c>, and applies only
    /// the external-boundary substitutions of <c>infra-decision-table.md</c> (rule R2):
    /// <list type="bullet">
    /// <item><description>Key Vault: <see cref="IKeyVaultSecretClientFactory"/> (credential and client construction seam);
    /// the client is the production one with a substituted HTTP transport.</description></item>
    /// <item><description>SQL Server: connection builder (zero-call tripwire), data store, and the SQL background/schema
    /// hosted services (not started).</description></item>
    /// <item><description>Cosmos DB: client initializer, collection setup and lock (only when Cosmos is selected).</description></item>
    /// <item><description>Blob Storage: export and integration client initializers (zero-call tripwires).</description></item>
    /// <item><description>Identity discovery and every <c>IHttpClientFactory</c> client: <see cref="IdentityDiscoveryHandler"/>.</description></item>
    /// </list>
    /// </summary>
    internal sealed class R4HostComposer : IDisposable
    {
        public static readonly Uri BaselineVaultUri = new("https://baseline-kv.vault.azure.net/");

        private static readonly string[] SqlBoundaryAssemblies = { "Microsoft.Health.SqlServer", "Microsoft.Health.SqlServer.Api", "Microsoft.Health.Fhir.SqlServer" };

        private readonly ConcurrentQueue<string> _substitutedHostedServices = new();

        public R4HostComposer()
        {
            OutboundRequestTripwire.Instance.Reset();
            IdentityBoundary = Identity.Handle;
        }

        /// <summary>Gets the credential and secret-client construction seam (rule R4).</summary>
        public IKeyVaultSecretClientFactory KeyVaultClientFactory { get; } = Substitute.For<IKeyVaultSecretClientFactory>();

        public TokenCredential Credential { get; } = Substitute.For<TokenCredential>();

        public SubstitutedKeyVault Vault { get; private set; }

        public CapturingLoggerProvider Logs { get; } = new();

        public IdentityDiscoveryHandler Identity { get; } = new();

        /// <summary>
        /// Gets or sets the identity-discovery boundary that every <c>IHttpClientFactory</c> client and the JWT bearer back channel reach.
        /// Defaults to <see cref="Identity"/>; a test may replace it with another issuer substitute before the host is built.
        /// </summary>
        public Func<HttpRequestMessage, HttpResponseMessage> IdentityBoundary { get; set; }

        public ISqlConnectionBuilder SqlConnectionBuilder { get; } = Substitute.For<ISqlConnectionBuilder>();

        /// <summary>Gets or sets whether TC-SQL retains the production builder; returned connections must never be opened.</summary>
        public bool PreserveSqlConnectionBuilder { get; set; }

        public IFhirDataStore DataStore { get; } = Substitute.For<IFhirDataStore>();

        /// <summary>Gets the SQL search boundary; every search returns an empty result.</summary>
        public ISearchService SearchService { get; } = CreateEmptySearchService();

        public IExportClientInitializer<BlobServiceClient> ExportClientInitializer { get; } = Substitute.For<IExportClientInitializer<BlobServiceClient>>();

        public IIntegrationDataStoreClientInitializer IntegrationClientInitializer { get; } = Substitute.For<IIntegrationDataStoreClientInitializer>();

        /// <summary>Gets or sets whether storage registration assertions retain the production initializers.</summary>
        public bool PreserveStorageRegistrations { get; set; }

        public ICosmosClientInitializer CosmosClientInitializer { get; } = Substitute.For<ICosmosClientInitializer>();

        public IReadOnlyList<string> SubstitutedHostedServices => _substitutedHostedServices.ToList();

        /// <summary>
        /// Gets the application configuration composed by the last build, captured before <c>Startup.ConfigureServices</c> runs,
        /// so it is available also when startup validation fails.
        /// </summary>
        public IConfigurationRoot LastConfiguration { get; private set; }

        /// <summary>Gets the number of Azure credentials constructed through the production seam.</summary>
        public int CredentialsConstructed => KeyVaultClientFactory.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IKeyVaultSecretClientFactory.CreateCredential));

        /// <summary>Gets the number of vault clients constructed through the production seam.</summary>
        public int VaultClientsConstructed => KeyVaultClientFactory.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IKeyVaultSecretClientFactory.CreateSecretClient));

        /// <summary>
        /// Serves a synthetic vault through the production <see cref="KeyVaultSecretClientFactory"/> with a substituted transport,
        /// and a substituted credential that returns a synthetic token without contacting an identity endpoint.
        /// </summary>
        public SubstitutedKeyVault UseSubstitutedVault(string vaultFile)
        {
            Vault = new SubstitutedKeyVault(BaselineVaultUri, vaultFile);
            var production = new KeyVaultSecretClientFactory(new SecretClientOptions
            {
                Transport = new HttpClientTransport(new HttpClient(Vault)),
            });

            var token = new AccessToken("BASELINE-SENTINEL-ACCESS-TOKEN", DateTimeOffset.UtcNow.AddHours(1));
            Credential.GetTokenAsync(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>()).Returns(new ValueTask<AccessToken>(token));
            Credential.GetToken(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>()).Returns(token);

            KeyVaultClientFactory.CreateCredential().Returns(Credential);
            KeyVaultClientFactory.CreateSecretClient(Arg.Any<Uri>(), Arg.Any<TokenCredential>())
                .Returns(call => production.CreateSecretClient(call.ArgAt<Uri>(0), call.ArgAt<TokenCredential>(1)));

            return Vault;
        }

        /// <summary>
        /// Seeds the data-store substitute with a frozen patient from <c>testdata/seed-data</c> (version 1).
        /// </summary>
        public void SeedPatient(string seedFile)
        {
            SeedPatientFromPath(BaselineTestData.PathOf(seedFile));
        }

        /// <summary>
        /// Seeds the data-store substitute with a patient read from <paramref name="seedPath"/> (version from its <c>meta.versionId</c>).
        /// </summary>
        public void SeedPatientFromPath(string seedPath)
        {
            string json = File.ReadAllText(seedPath);
            JsonObject patient = JsonNode.Parse(json).AsObject();
            string id = patient["id"].GetValue<string>();
            DateTimeOffset lastUpdated = DateTimeOffset.Parse(patient["meta"]["lastUpdated"].GetValue<string>(), CultureInfo.InvariantCulture);

            var wrapper = new ResourceWrapper(
                id,
                patient["meta"]["versionId"].GetValue<string>(),
                patient["resourceType"].GetValue<string>(),
                new RawResource(json, FhirResourceFormat.Json, isMetaSet: true),
                null,
                lastUpdated,
                deleted: false,
                searchIndices: null,
                compartmentIndices: null,
                lastModifiedClaims: null);

            DataStore.GetAsync(Arg.Is<ResourceKey>(k => k.ResourceType == "Patient" && k.Id == id), Arg.Any<CancellationToken>()).Returns(wrapper);
        }

        /// <summary>
        /// Creates the production web host builder with the test server and the boundary substitutions.
        /// </summary>
        public IWebHostBuilder CreateBuilder(params string[] args)
        {
            return Program.CreateWebHostBuilder(args, KeyVaultClientFactory)
                .UseTestServer()
                .ConfigureServices((context, _) => LastConfiguration = context.Configuration as IConfigurationRoot)
                .ConfigureLogging(logging =>
                {
                    // Capture every record in memory only (rule R5); no console output.
                    logging.ClearProviders();
                    logging.AddProvider(Logs);
                })
                .ConfigureTestServices(SubstituteExternalBoundaries);
        }

        /// <summary>
        /// Composes the host: configuration and DI container (runs <c>Startup.ConfigureServices</c>).
        /// </summary>
        public IWebHost Compose(params string[] args)
        {
            return CreateBuilder(args).Build();
        }

        public void Dispose()
        {
            Identity.Dispose();
            Vault?.Dispose();
        }

        private void SubstituteExternalBoundaries(IServiceCollection services)
        {
            // Every IHttpClientFactory client and the JWT bearer back channel reach only the identity-discovery substitute.
            services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = new NonDisposingHandler(this)));
            services.AddHttpClient(DefaultTokenIntrospectionService.OidcConfigurationHttpClientName);
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options => options.BackchannelHttpHandler = new NonDisposingHandler(this));

            // SQL Server boundary.
            if (!PreserveSqlConnectionBuilder)
            {
                services.RemoveAll<ISqlConnectionBuilder>();
                services.AddSingleton(SqlConnectionBuilder);
            }

            services.RemoveAll<IFhirDataStore>();
            services.AddScoped(_ => DataStore);
            services.RemoveAll<ISearchService>();
            services.AddScoped(_ => SearchService);

            // Blob Storage boundary (zero-call tripwires).
            if (!PreserveStorageRegistrations)
            {
                services.RemoveAll<IExportClientInitializer<BlobServiceClient>>();
                services.AddSingleton(ExportClientInitializer);
                services.RemoveAll<IIntegrationDataStoreClientInitializer>();
                services.AddSingleton(IntegrationClientInitializer);
            }

            // Cosmos DB boundary, only where Startup selected Cosmos DB.
            if (services.Any(d => d.ServiceType == typeof(ICosmosClientInitializer)))
            {
                SubstituteCosmosBoundary(services);
            }

            // SQL schema-initialization and background workers are SQL boundaries: they are constructed but not started.
            for (int i = 0; i < services.Count; i++)
            {
                ServiceDescriptor descriptor = services[i];
                if (descriptor.ServiceType != typeof(IHostedService) || descriptor.IsKeyedService)
                {
                    continue;
                }

                services[i] = ServiceDescriptor.Describe(
                    typeof(IHostedService),
                    provider =>
                    {
                        object instance = descriptor.ImplementationInstance
                            ?? descriptor.ImplementationFactory?.Invoke(provider)
                            ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType);

                        if (SqlBoundaryAssemblies.Contains(instance.GetType().Assembly.GetName().Name, StringComparer.Ordinal))
                        {
                            _substitutedHostedServices.Enqueue(instance.GetType().FullName);
                            return new NotStartedHostedService();
                        }

                        return instance;
                    },
                    descriptor.Lifetime);
            }
        }

        private static ISearchService CreateEmptySearchService()
        {
            ISearchService searchService = Substitute.For<ISearchService>();
            searchService.ReturnsForAll(Task.FromResult(new SearchResult(Array.Empty<SearchResultEntry>(), null, null, Array.Empty<Tuple<string, string>>())));
            return searchService;
        }

        private void SubstituteCosmosBoundary(IServiceCollection services)
        {
            Container container = Substitute.For<Container>();
            CosmosClientInitializer.CreateCosmosClient(Arg.Any<CosmosDataStoreConfiguration>()).Returns(_ => Substitute.For<CosmosClient>());
            CosmosClientInitializer.CreateFhirContainer(Arg.Any<CosmosClient>(), Arg.Any<string>(), Arg.Any<string>()).Returns(container);

            services.RemoveAll<ICosmosClientInitializer>();
            services.AddSingleton(CosmosClientInitializer);
            services.RemoveAll<ICosmosClientTestProvider>();
            services.AddSingleton(Substitute.For<ICosmosClientTestProvider>());
            services.RemoveAll<ICosmosDbDistributedLockFactory>();
            services.AddSingleton(Substitute.For<ICosmosDbDistributedLockFactory>());
            services.RemoveAll<ICollectionSetup>();
            services.AddSingleton(Substitute.For<ICollectionSetup>());
            services.RemoveAll<ICollectionDataUpdater>();
            services.AddSingleton(Substitute.For<ICollectionDataUpdater>());
        }

        private sealed class NotStartedHostedService : IHostedService
        {
            public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

            public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        }

        private sealed class NonDisposingHandler : HttpMessageHandler
        {
            private readonly R4HostComposer _owner;

            public NonDisposingHandler(R4HostComposer owner)
            {
                _owner = owner;
            }

            // The shared substitute outlives the handlers that the client factory rotates and disposes.
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(_owner.IdentityBoundary(request));
            }
        }
    }
}
