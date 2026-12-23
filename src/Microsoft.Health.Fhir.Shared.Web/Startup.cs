// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using Azure.Core;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Medino;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Health.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Api.Features.BackgroundJobService;
using Microsoft.Health.Fhir.Api.Modules;
using Microsoft.Health.Fhir.Api.OpenIddict.Extensions;
using Microsoft.Health.Fhir.Api.OpenIddict.FeatureProviders;
using Microsoft.Health.Fhir.Azure;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Azure.SemanticSearch;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Extensions;
using Microsoft.Health.Fhir.Core.Features;
using Microsoft.Health.Fhir.Core.Features.Search.SemanticSearch;
using Microsoft.Health.Fhir.Core.Features.Telemetry;
using Microsoft.Health.Fhir.Core.Logging.Metrics;
using Microsoft.Health.Fhir.Core.Messages.Search;
using Microsoft.Health.Fhir.Core.Registration;
using Microsoft.Health.Fhir.Shared.Web;
using Microsoft.Health.Fhir.SqlServer.Features.Search.SemanticSearch;
using Microsoft.Health.Fhir.SqlServer.Features.Storage;
using Microsoft.Health.Fhir.SqlServer.Registration;
using Microsoft.Health.JobManagement;
using Microsoft.Health.SqlServer.Configs;
using Microsoft.Net.Http.Headers;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using TelemetryConfiguration = Microsoft.Health.Fhir.Core.Configs.TelemetryConfiguration;

namespace Microsoft.Health.Fhir.Web
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "Internal framework instantiation.")]
    public class Startup
    {
        private const string SqlServerConnectionStringSettingName = "SqlServer:ConnectionString";

        // The OpenTelemetry service name (and Application Insights cloud role name) the server reports as.
        private const string FhirServerServiceName = "Microsoft FHIR Server";

        // Health probe path (KnownRoutes.HealthCheck, internal to Core); left out of request tracing on the OTLP path.
        private const string HealthCheckPath = "/health/check";

        private static string instanceId;

        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        // This method gets called by the runtime. Use this method to add services to the container.
        public virtual void ConfigureServices(IServiceCollection services)
        {
            string sqlServerContainerConnectionString = SqlServerContainerConfiguration.ReadConnectionString(Configuration);

            instanceId = $"{Configuration["WEBSITE_ROLE_INSTANCE_ID"]}--{Configuration["WEBSITE_INSTANCE_ID"]}--{Guid.NewGuid()}";

            VectorSearchConfiguration vectorSearchConfiguration = null;
            Core.Registration.IFhirServerBuilder fhirServerBuilder =
                services.AddFhirServer(
                    Configuration,
                    fhirServerConfiguration =>
                    {
                        fhirServerConfiguration.Security.AddAuthenticationLibrary = AddAuthenticationLibrary;
                        vectorSearchConfiguration = fhirServerConfiguration.CoreFeatures.VectorSearch;
                    },
                    mvcBuilderAction: builder =>
                    {
                        builder.PartManager.FeatureProviders.Remove(builder.PartManager.FeatureProviders.OfType<ControllerFeatureProvider>().FirstOrDefault());
                        builder.PartManager.FeatureProviders.Add(new FhirControllerFeatureProvider(Configuration));
                    });
            AddObjectStorage(fhirServerBuilder);
            fhirServerBuilder
                .AddConvertData()
                .AddMemberMatch();
            services.AddDevelopmentIdentityProvider(Configuration);

            // Set the runtime configuration for the up and running service.
            IFhirRuntimeConfiguration runtimeConfiguration = AddRuntimeConfiguration(Configuration, fhirServerBuilder);

            AddDataStore(services, fhirServerBuilder, runtimeConfiguration, sqlServerContainerConnectionString);
            AddSemanticSearch(services, runtimeConfiguration, vectorSearchConfiguration);

            // Set task hosting and related background service
            if (bool.TryParse(Configuration["TaskHosting:Enabled"], out bool taskHostingsOn) && taskHostingsOn)
            {
                AddTaskHostingService(services);
            }

            // Set up Bundle Orchestrator.
            fhirServerBuilder.AddBundleOrchestrator(Configuration);

            if (bool.TryParse(Configuration["PrometheusMetrics:enabled"], out bool prometheusOn) && prometheusOn)
            {
                services.AddPrometheusMetrics(Configuration);
            }

            AddTelemetryProvider(services);

            // Last, so that it replaces every managed-identity credential registered above.
            AddServiceCredentials(services);
        }

        /// <summary>
        /// Selects the object storage for <c>$export</c>, <c>$import</c> and anonymization configuration.
        /// </summary>
        /// <remarks>
        /// By default (no <c>CONNECTION_STORAGE_*</c> setting) Azure Blob Storage is registered exactly as before, selected by the
        /// <c>FhirServer:Operations:Export</c> and <c>FhirServer:Operations:IntegrationDataStore</c> settings. On Azure Local the
        /// Radius connection <c>storage</c> sets <c>CONNECTION_STORAGE_ENDPOINT</c>, <c>CONNECTION_STORAGE_CONTAINERNAME</c>,
        /// <c>CONNECTION_STORAGE_ACCESSKEYID</c> and <c>CONNECTION_STORAGE_SECRETACCESSKEY</c>: the S3 object store (SeaweedFS) is then
        /// registered instead, with no Azure Blob client, initializer or credential and no fallback. Startup fails, naming the
        /// settings but never their values, if only some are set or Azure storage is configured as well.
        /// </remarks>
        private void AddObjectStorage(IFhirServerBuilder fhirServerBuilder)
        {
            S3ObjectStorageOptions s3ObjectStorage = S3ObjectStorageOptions.Read(Configuration);
            if (s3ObjectStorage == null)
            {
                fhirServerBuilder
                    .AddAzureExportDestinationClient()
                    .AddAzureExportClientInitializer(Configuration)
                    .AddContainerRegistryTokenProvider()
                    .AddContainerRegistryAccessValidator()
                    .AddAzureIntegrationDataStoreClient(Configuration);
                return;
            }

            fhirServerBuilder
                .AddS3ObjectStorage(s3ObjectStorage)
                .AddContainerRegistryTokenProvider()
                .AddContainerRegistryAccessValidator();
        }

        /// <summary>
        /// Selects the credential the server uses for its own service calls.
        /// </summary>
        /// <remarks>
        /// On Azure Local the Recipe Pack sets <c>IDENTITY_TOKEN_FILE</c>, <c>IDENTITY_CLIENT_ID</c> and <c>IDENTITY_TOKEN_ENDPOINT</c>:
        /// the DI <see cref="Azure.Core.TokenCredential"/> and <see cref="Core.Features.Operations.IAccessTokenProvider"/> then use a
        /// Keycloak service-account token, and no managed-identity or default Azure credential stays registered. If only some of them
        /// are set, startup fails naming each missing one. When none is set, the Azure managed-identity registrations are unchanged.
        /// Storage and SQL keep their own native credentials (S3 keys, SQL login) and never receive this token.
        /// </remarks>
        private void AddServiceCredentials(IServiceCollection services)
        {
            Core.Features.Operations.ServiceIdentityOptions serviceIdentity = Core.Features.Operations.ServiceIdentityOptions.Read(Configuration);
            if (serviceIdentity != null)
            {
                Core.Features.Operations.ServiceIdentityServiceCollectionExtensions.AddServiceIdentityCredential(services, serviceIdentity);
            }
        }

        private void AddDataStore(IServiceCollection services, IFhirServerBuilder fhirServerBuilder, IFhirRuntimeConfiguration runtimeConfiguration, string sqlServerContainerConnectionString)
        {
            if (runtimeConfiguration is AzureApiForFhirRuntimeConfiguration)
            {
                fhirServerBuilder.AddCosmosDb();
            }
            else if (runtimeConfiguration is AzureHealthDataServicesRuntimeConfiguration)
            {
                if (sqlServerContainerConnectionString == null)
                {
                    EnsureSqlServerConnectionStringIsConfigured(Configuration);
                }

                fhirServerBuilder.AddSqlServer(config =>
                {
                    Configuration?.GetSection(SqlServerDataStoreConfiguration.SectionName).Bind(config);
                    if (sqlServerContainerConnectionString != null)
                    {
                        config.ConnectionString = sqlServerContainerConnectionString;
                    }
                });
                services.Configure<SqlRetryServiceOptions>(Configuration.GetSection(SqlRetryServiceOptions.SqlServer));
            }
        }

        /// <summary>
        /// Fails startup, naming the setting but never its value, when the SQL Server data store is selected
        /// and its connection string is missing, empty or whitespace. On Azure the value usually comes from
        /// Key Vault; on Azure Local it comes from the environment variable <c>SqlServer__ConnectionString</c>,
        /// injected from a Kubernetes Secret created on site.
        /// </summary>
        private static void EnsureSqlServerConnectionStringIsConfigured(IConfiguration configuration)
        {
            if (string.IsNullOrWhiteSpace(configuration?[SqlServerConnectionStringSettingName]))
            {
                throw new InvalidOperationException(
                    $"The required setting '{SqlServerConnectionStringSettingName}' is missing or empty. It is required when the SQL Server data store is selected. Provide it through configuration, for example as the environment variable 'SqlServer__ConnectionString'.");
            }
        }

        private void AddSemanticSearch(
            IServiceCollection services,
            IFhirRuntimeConfiguration runtimeConfiguration,
            VectorSearchConfiguration vectorSearchConfiguration)
        {
            if (runtimeConfiguration is not AzureHealthDataServicesRuntimeConfiguration ||
                !vectorSearchConfiguration.Enabled)
            {
                return;
            }

            services.AddSingleton<ITextChunker, TextChunker>();
            services.AddSingleton<IVectorSearchParameterResolver, VectorSearchParameterResolver>();
            services.AddScoped<IEmbeddingClient>(provider => new AzureFoundryEmbeddingClient(
                provider.GetRequiredService<IOptions<VectorSearchConfiguration>>().Value.Embedding,
                provider.GetRequiredService<TokenCredential>(),
                provider.GetRequiredService<ITextChunker>()));
            services.AddSingleton<IEmbeddingModelRegistry>(provider => new SqlEmbeddingModelRegistry(
                Configuration["SqlServer:ConnectionString"],
                provider.GetRequiredService<IOptions<VectorSearchConfiguration>>()));
            services.AddScoped<IVectorSearchIndexer, VectorSearchIndexer>();
            services.AddScoped<IVectorSearchQueryProcessor, VectorSearchQueryProcessor>();
        }

        private static IFhirRuntimeConfiguration AddRuntimeConfiguration(IConfiguration configuration, IFhirServerBuilder fhirServerBuilder)
        {
            IFhirRuntimeConfiguration runtimeConfiguration = null;

            string dataStore = configuration["DataStore"];
            if (KnownDataStores.IsCosmosDbDataStore(dataStore))
            {
                runtimeConfiguration = new AzureApiForFhirRuntimeConfiguration(
                    RuntimeStateConfigurationExtensions.GetRuntimeStateConfiguration(configuration));
            }
            else if (KnownDataStores.IsSqlServerDataStore(dataStore))
            {
                runtimeConfiguration = new AzureHealthDataServicesRuntimeConfiguration();
            }
            else
            {
                throw new InvalidOperationException($"Invalid data store type '{dataStore}'.");
            }

            fhirServerBuilder.Services.AddSingleton<IFhirRuntimeConfiguration>(runtimeConfiguration);

            return runtimeConfiguration;
        }

        private void AddTaskHostingService(IServiceCollection services)
        {
            services.Add<JobHosting>()
                .Scoped()
                .AsSelf();

            services.RemoveServiceTypeExact<HostingBackgroundService, INotificationHandler<SearchParametersInitializedNotification>>()
                .Add<HostingBackgroundService>()
                .Singleton()
                .AsSelf()
                .AsImplementedInterfaces();

            services.Add<JobFactory>()
                .Scoped()
                .AsSelf()
                .AsImplementedInterfaces();
            services.Configure<TaskHostingConfiguration>(options => Configuration.GetSection("TaskHosting").Bind(options));

            IEnumerable<TypeRegistrationBuilder> jobs = services.TypesInSameAssembly(KnownAssemblies.Core)
                .AssignableTo<IJob>()
                .Transient()
                .AsSelf();

            foreach (TypeRegistrationBuilder job in jobs)
            {
                job.AsDelegate<Func<IJob>>();
            }
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public virtual void Configure(IApplicationBuilder app)
        {
            app.Use(async (context, next) =>
            {
                if (instanceId != null)
                {
                    string instanceKey = KnownHeaders.InstanceId;
                    if (!context.Response.Headers.ContainsKey(instanceKey))
                    {
                        context.Response.Headers[instanceKey] = new StringValues(instanceId);
                    }
                }

                await next.Invoke();
            });

            app.UsePrometheusHttpMetrics();
            app.UseFhirServer(DevelopmentIdentityProviderRegistrationExtensions.UseDevelopmentIdentityProviderIfConfigured);
        }

        /// <summary>
        /// Adds ApplicationInsights for telemetry and logging.
        /// </summary>
        private static void AddApplicationInsightsTelemetry(IServiceCollection services, TelemetryConfiguration configuration)
        {
            if (configuration.Provider == TelemetryProvider.ApplicationInsights
                && (!string.IsNullOrWhiteSpace(configuration.InstrumentationKey) || !string.IsNullOrWhiteSpace(configuration.ConnectionString)))
            {
                services.AddHttpContextAccessor();
                services.AddApplicationInsightsTelemetry(options =>
                {
                    if (!string.IsNullOrWhiteSpace(configuration.InstrumentationKey))
                    {
#pragma warning disable CS0618 // Type or member is obsolete
                        options.InstrumentationKey = configuration.InstrumentationKey;
#pragma warning restore CS0618 // Type or member is obsolete
                    }
                    else
                    {
                        options.ConnectionString = configuration.ConnectionString;
                    }
                });
                services.AddSingleton<ITelemetryInitializer, CloudRoleNameTelemetryInitializer>();
                services.AddSingleton<ITelemetryInitializer, UserAgentHeaderTelemetryInitializer>();
                services.AddLogging(loggingBuilder =>
                {
                    loggingBuilder.AddApplicationInsights(
                        options =>
                        {
                            if (!string.IsNullOrWhiteSpace(configuration.InstrumentationKey))
                            {
#pragma warning disable CS0618 // Type or member is obsolete
                                options.InstrumentationKey = configuration.InstrumentationKey;
#pragma warning restore CS0618 // Type or member is obsolete
                            }
                            else
                            {
                                options.ConnectionString = configuration.ConnectionString;
                            }
                        },
                        options =>
                        {
                        });
                });
            }
        }

        private static void AddAuthenticationLibrary(IServiceCollection services, SecurityConfiguration securityConfiguration)
        {
            // Fails startup, naming the setting, when an OpenID Connect issuer other than Entra ID (for example a Keycloak realm
            // on Azure Local) is configured without a usable authority or audience. Entra ID and unset authorities are unchanged.
            OidcAuthenticationSettings.Validate(securityConfiguration);

            // Note: This method is still used to configure JWT Bearer for non–OpenIddict tokens.
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.Authority = securityConfiguration.Authentication.Authority;
                options.Audience = securityConfiguration.Authentication.Audience;
                if (!string.IsNullOrWhiteSpace(securityConfiguration.Authentication.MetadataAddress))
                {
                    // Discovery document and signing keys from a different (for example in-cluster) address; the token issuer
                    // is still the one the discovery document names.
                    options.MetadataAddress = securityConfiguration.Authentication.MetadataAddress.Trim();
                }

                options.TokenValidationParameters.RoleClaimType = securityConfiguration.Authorization.RolesClaim;
                options.MapInboundClaims = false;
                options.RequireHttpsMetadata = true;
                options.Challenge = $"Bearer authorization_uri=\"{securityConfiguration.Authentication.Authority}\", resource_id=\"{securityConfiguration.Authentication.Audience}\", realm=\"{securityConfiguration.Authentication.Audience}\"";
            });
        }

        /// <summary>
        /// Adds AzureMonitorOpenTelemetry for telemetry and logging.
        /// </summary>
        private static void AddAzureMonitorOpenTelemetry(IServiceCollection services, TelemetryConfiguration configuration)
        {
            if (configuration.Provider == TelemetryProvider.OpenTelemetry && !string.IsNullOrWhiteSpace(configuration.ConnectionString))
            {
                services.AddHttpContextAccessor();
                services.AddOpenTelemetry()
                    .UseAzureMonitor(options =>
                    {
                        options.ConnectionString = configuration.ConnectionString;
                    })
                    .ConfigureResource(builder =>
                    {
                        var resourceAttributes = new Dictionary<string, object>()
                        {
                            { "service.name", FhirServerServiceName },
                        };

                        builder.AddAttributes(resourceAttributes);
                    })
                    .WithMetrics(metrics => metrics.AddSqlClientConnectionPoolInstrumentation());
                ConfigureAspNetCoreTraceInstrumentation(services, excludeHealthCheckRequests: false);
                AddOpenTelemetryLogEnricher(services);
            }
        }

        /// <summary>
        /// Adds OpenTelemetry with the OTLP exporter for traces, metrics and logs (Azure Local, <c>Telemetry:Exporter=Otlp</c>).
        /// </summary>
        /// <remarks>
        /// The exporter sends to the site's OpenTelemetry Collector at <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>, which
        /// <see cref="TelemetryExporterSelection.Read"/> has already validated. The protocol and other exporter settings come
        /// from the standard <c>OTEL_EXPORTER_OTLP_*</c> settings (gRPC by default, <c>http/protobuf</c> when
        /// <c>OTEL_EXPORTER_OTLP_PROTOCOL</c> says so). TLS trusts the site CA through <c>SSL_CERT_FILE</c>.
        /// The instrumentation and enrichment match the Azure Monitor OpenTelemetry path, so span names, operation names
        /// and log properties are the same in both backends. No Application Insights or Azure Monitor component is registered.
        /// </remarks>
        private static void AddOtlpOpenTelemetry(IServiceCollection services, IConfiguration configuration)
        {
            string serviceName = configuration[TelemetryExporterSelection.ServiceNameSettingName];
            if (string.IsNullOrWhiteSpace(serviceName))
            {
                serviceName = FhirServerServiceName;
            }

            services.AddHttpContextAccessor();
            services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService(serviceName.Trim(), serviceInstanceId: Environment.MachineName))
                .WithTracing(tracing => tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSqlClientInstrumentation())
                .WithMetrics(metrics => metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSqlClientConnectionPoolInstrumentation())
                .WithLogging(
                    configureBuilder: null,
                    configureOptions: options =>
                    {
                        options.IncludeFormattedMessage = true;
                        options.IncludeScopes = true;
                    })
                .UseOtlpExporter();
            ConfigureAspNetCoreTraceInstrumentation(services, excludeHealthCheckRequests: true);
            AddOpenTelemetryLogEnricher(services);
        }

        /// <summary>
        /// Configures the ASP.NET Core request spans: exceptions, the user agent and the FHIR operation name.
        /// </summary>
        /// <param name="services">The service collection.</param>
        /// <param name="excludeHealthCheckRequests">Whether health probe requests are left out of request tracing.</param>
        private static void ConfigureAspNetCoreTraceInstrumentation(IServiceCollection services, bool excludeHealthCheckRequests)
        {
            services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
                {
                    options.RecordException = true;
                    if (excludeHealthCheckRequests)
                    {
                        options.Filter = httpContext => !httpContext.Request.Path.StartsWithSegments(HealthCheckPath, StringComparison.OrdinalIgnoreCase);
                    }

                    options.EnrichWithHttpRequest = (activity, request) =>
                    {
                        if (request.Headers.TryGetValue(HeaderNames.UserAgent, out var userAgent))
                        {
                            string propertyName = HeaderNames.UserAgent.Replace('-', '_').ToLower(CultureInfo.InvariantCulture);
                            activity?.SetTag(propertyName, userAgent);
                        }
                    };
                    options.EnrichWithHttpResponse = (activity, response) =>
                    {
                        var request = response?.HttpContext?.Request;
                        if (request != null)
                        {
                            var name = request.Path.Value;
                            if (request.RouteValues != null
                                && request.RouteValues.TryGetValue(KnownHttpRequestProperties.RouteValueAction, out var action)
                                && request.RouteValues.TryGetValue(KnownHttpRequestProperties.RouteValueController, out var controller))
                            {
                                name = $"{controller}/{action}";
                                var parameterArray = request.RouteValues.Keys?.Where(
                                    k => k.Contains(KnownHttpRequestProperties.RouteValueParameterSuffix, StringComparison.OrdinalIgnoreCase))
                                    .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                                    .ToArray();
                                if (parameterArray != null && parameterArray.Any())
                                {
                                    name += $" [{string.Join("/", parameterArray)}]";
                                }
                            }

                            if (!string.IsNullOrWhiteSpace(name))
                            {
                                activity?.SetTag(KnownApplicationInsightsDimensions.OperationName, $"{request.Method} {name}");
                            }
                        }
                    };
                });
        }

        /// <summary>
        /// Adds the log processor that tags log records with the operation name and emits the failure metrics.
        /// </summary>
        private static void AddOpenTelemetryLogEnricher(IServiceCollection services)
        {
            services.Configure<OpenTelemetryLoggerOptions>(options =>
                {
                    options.AddProcessor(sp =>
                    {
                        var httpContextAccessor = sp.GetRequiredService<IHttpContextAccessor>();
                        var failureMetricHandler = sp.GetRequiredService<IFailureMetricHandler>();
                        var exceptionMetricEmissionFilters = sp.GetServices<Microsoft.Health.Fhir.Api.Features.Metrics.IExceptionMetricEmissionFilter>();
                        return new AzureMonitorOpenTelemetryLogEnricher(httpContextAccessor, failureMetricHandler, exceptionMetricEmissionFilters);
                    });
                });
        }

        /// <summary>
        /// Adds the telemetry provider.
        /// </summary>
        /// <remarks>
        /// <c>Telemetry:Exporter</c> (<c>Telemetry__Exporter</c>) selects the Azure Local exporter and takes precedence:
        /// <c>Otlp</c> registers only the OTLP exporter and <c>None</c> registers nothing, whatever <c>Telemetry:Provider</c>
        /// says, so no Application Insights or Azure Monitor component is created and nothing falls back to Azure.
        /// When it is not set, <c>Telemetry:Provider</c> selects the Azure provider exactly as before.
        /// </remarks>
        private void AddTelemetryProvider(IServiceCollection services)
        {
            services.AddTransient<IMeterFactory, DummyMeterFactory>();

            switch (TelemetryExporterSelection.Read(Configuration))
            {
                case TelemetryExporter.Otlp:
                    Startup.AddOtlpOpenTelemetry(services, Configuration);
                    return;
                case TelemetryExporter.None:
                    return;
            }

            var configuration = new TelemetryConfiguration();
            Configuration.GetSection("Telemetry").Bind(configuration);

            switch (configuration.Provider)
            {
                case TelemetryProvider.ApplicationInsights:
                    Startup.AddApplicationInsightsTelemetry(services, configuration);
                    break;
                case TelemetryProvider.OpenTelemetry:
                    Startup.AddAzureMonitorOpenTelemetry(services, configuration);
                    break;
            }
        }
    }
}
