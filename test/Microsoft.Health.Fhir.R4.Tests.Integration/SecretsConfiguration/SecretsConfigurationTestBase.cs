// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Api.Features.Binders;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Registration;
using Microsoft.Health.SqlServer.Configs;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Shared arrange/assert helpers for the frozen TC-R4WEB cases. Each test gets a fresh environment snapshot, composer and
    /// tripwires; disposal stops every host and restores and verifies the process environment, also when the test fails.
    /// </summary>
    public abstract class SecretsConfigurationTestBase : IDisposable
    {
        internal const string Sentinel = "BASELINE-SENTINEL";

        private readonly List<IDisposable> _hosts = new();

        protected SecretsConfigurationTestBase()
        {
            Environment = new ProcessEnvironmentScope();
            Composer = new R4HostComposer();
        }

        internal ProcessEnvironmentScope Environment { get; }

        internal R4HostComposer Composer { get; }

        public void Dispose()
        {
            try
            {
                foreach (IDisposable host in _hosts)
                {
                    host.Dispose();
                }

                Composer.Dispose();
            }
            finally
            {
                Environment.RestoreAndVerify();
            }

            GC.SuppressFinalize(this);
        }

        internal static IConfigurationRoot GetConfiguration(IWebHost host)
        {
            return Assert.IsAssignableFrom<IConfigurationRoot>(host.Services.GetRequiredService<IConfiguration>());
        }

        internal static int VaultProviderCount(IConfigurationRoot configuration)
        {
            return configuration.Providers.OfType<AzureKeyVaultConfigurationProvider>().Count();
        }

        /// <summary>
        /// Maps the configuration providers to the resource-neutral kinds used by <c>provider-order.expected.json</c>.
        /// The chained host-settings source and providers outside the listed kinds map to <c>null</c>.
        /// </summary>
        internal static IReadOnlyList<string> ProviderKinds(IConfigurationRoot configuration)
        {
            return configuration.Providers.Select(KindOf).Where(kind => kind != null).ToList();
        }

        internal static List<Exception> Flatten(Exception exception)
        {
            var result = new List<Exception>();
            var pending = new Stack<Exception>();
            pending.Push(exception);

            while (pending.Count > 0)
            {
                Exception current = pending.Pop();
                result.Add(current);

                if (current is AggregateException aggregate)
                {
                    foreach (Exception inner in aggregate.InnerExceptions)
                    {
                        pending.Push(inner);
                    }
                }
                else if (current.InnerException != null)
                {
                    pending.Push(current.InnerException);
                }
            }

            return result;
        }

        internal static string DevAuthFilePath()
        {
            // The frozen synthetic development-auth file, already copied to the test output (rule R12).
            return Path.GetFullPath(BaselineTestData.PathOf("configuration/dev-auth-environment.synthetic.json"));
        }

        internal static IReadOnlyDictionary<string, string> DevAuthPlaceholders()
        {
            return new Dictionary<string, string> { ["TestAuthEnvironment__FilePath"] = DevAuthFilePath() };
        }

        internal IWebHost Track(IWebHost host)
        {
            _hosts.Add(host);
            return host;
        }

        /// <summary>
        /// Composes the host through the production composition (rule R1) and tracks it for disposal.
        /// </summary>
        internal IWebHost Compose(params string[] args)
        {
            return Track(Composer.Compose(args));
        }

        /// <summary>
        /// Asserts that no exception message in the chain and no captured log record contains the sentinel or any of the values (rule R5).
        /// </summary>
        internal void AssertNoDisclosure(Exception exception, params string[] secretValues)
        {
            IEnumerable<string> texts = Composer.Logs.Records;
            if (exception != null)
            {
                texts = texts.Concat(Flatten(exception).Select(e => e.Message));
            }

            List<string> all = texts.ToList();
            Assert.DoesNotContain(all, text => text.Contains(Sentinel, StringComparison.Ordinal));
            foreach (string value in secretValues.Where(v => !string.IsNullOrWhiteSpace(v)))
            {
                Assert.DoesNotContain(all, text => text.Contains(value, StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Asserts the telemetry-exporter tripwire of <c>infra-decision-table.md</c>: with <c>Telemetry:Provider=None</c> the host registers
        /// no Application Insights or OpenTelemetry pipeline, so it has no exporter that could send to an ingestion endpoint.
        /// </summary>
        internal static void AssertNoTelemetryExporters(IWebHost host)
        {
            Assert.Null(host.Services.GetService<Microsoft.ApplicationInsights.Extensibility.TelemetryConfiguration>());
            Assert.Null(host.Services.GetService<OpenTelemetry.Trace.TracerProvider>());
            Assert.Null(host.Services.GetService<OpenTelemetry.Metrics.MeterProvider>());
        }

        /// <summary>
        /// Asserts zero real outbound requests attributable to the host under test and zero SQL connection opens (rule R3), and zero
        /// calls to the SQL and Blob boundaries. Only positively identified test-runner telemetry is excluded (see
        /// <see cref="OutboundRequestTripwire"/>).
        /// </summary>
        internal void AssertNoOutboundRequests()
        {
            Assert.Empty(OutboundRequestTripwire.Instance.HttpRequests);
            Assert.Equal(0, OutboundRequestTripwire.Instance.SqlConnectionOpens);
            Assert.Empty(Composer.SqlConnectionBuilder.ReceivedCalls());
            Assert.Empty(Composer.ExportClientInitializer.ReceivedCalls());
            Assert.Empty(Composer.IntegrationClientInitializer.ReceivedCalls());
            Assert.Empty(Composer.Identity.RequestsToOtherHosts);
        }

        /// <summary>
        /// Asserts the local-branch tripwires: no vault provider, client, credential or vault request (rule R4).
        /// </summary>
        internal void AssertNoVaultOrCredential(IConfigurationRoot configuration = null)
        {
            if (configuration != null)
            {
                Assert.Equal(0, VaultProviderCount(configuration));
            }

            Assert.Empty(Composer.KeyVaultClientFactory.ReceivedCalls());
            Assert.Empty(Composer.Credential.ReceivedCalls());
            Assert.Equal(0, Composer.VaultClientsConstructed);
            Assert.Equal(0, Composer.CredentialsConstructed);
        }

        internal static void AssertConfigurationValues(IConfiguration configuration, JsonObject expected)
        {
            foreach (KeyValuePair<string, JsonNode> pair in expected)
            {
                if (pair.Value is JsonObject predicate && predicate["isNullOrEmpty"] is JsonValue isNullOrEmpty)
                {
                    Assert.Equal(isNullOrEmpty.GetValue<bool>(), string.IsNullOrEmpty(configuration[pair.Key]));
                }
                else
                {
                    Assert.Equal(pair.Value.GetValue<string>(), configuration[pair.Key]);
                }
            }
        }

        internal static void AssertSectionChildren(IConfiguration configuration, JsonObject expected)
        {
            foreach (KeyValuePair<string, JsonNode> pair in expected)
            {
                IEnumerable<string> expectedChildren = BaselineTestData.ReadStrings(pair.Value).OrderBy(c => c, StringComparer.OrdinalIgnoreCase);
                IEnumerable<string> actualChildren = configuration.GetSection(pair.Key).GetChildren().Select(c => c.Key).OrderBy(c => c, StringComparer.OrdinalIgnoreCase);
                Assert.Equal(expectedChildren, actualChildren, StringComparer.OrdinalIgnoreCase);
            }
        }

        internal static void AssertAbsentKeys(IConfiguration configuration, JsonNode absentKeys)
        {
            foreach (string key in BaselineTestData.ReadStrings(absentKeys))
            {
                Assert.Null(configuration[key]);
            }
        }

        /// <summary>
        /// Asserts the <c>boundOptions</c> expectations against the consumers resolved from the composed host. Every key must be known,
        /// so no expectation is silently skipped.
        /// </summary>
        internal static void AssertBoundOptions(IServiceProvider services, JsonObject expected)
        {
            foreach (KeyValuePair<string, JsonNode> pair in expected)
            {
                switch (pair.Key)
                {
                    case "IOptions<ExportJobConfiguration>.Value.StorageAccountConnection":
                        Assert.Equal(pair.Value.GetValue<string>(), services.GetRequiredService<IOptions<ExportJobConfiguration>>().Value.StorageAccountConnection);
                        break;
                    case "IOptions<IntegrationDataStoreConfiguration>.Value.StorageAccountConnection":
                        Assert.Equal(pair.Value.GetValue<string>(), services.GetRequiredService<IOptions<IntegrationDataStoreConfiguration>>().Value.StorageAccountConnection);
                        break;
                    case "IOptions<SqlServerDataStoreConfiguration>.Value.ConnectionString":
                        Assert.Equal(pair.Value.GetValue<string>(), services.GetRequiredService<IOptions<SqlServerDataStoreConfiguration>>().Value.ConnectionString);
                        break;
                    case "IOptions<CoreFeatureConfiguration>.Value.Versioning.ResourceTypeOverrides":
                        IDictionary<string, string> overrides = services.GetRequiredService<IOptions<CoreFeatureConfiguration>>().Value.Versioning.ResourceTypeOverrides;
                        Assert.Equal(pair.Value["count"].GetValue<int>(), overrides.Count);
                        foreach (KeyValuePair<string, JsonNode> entry in pair.Value["entries"].AsObject())
                        {
                            Assert.Equal(entry.Value.GetValue<string>(), overrides[entry.Key]);
                        }

                        break;
                    case "IFhirRuntimeConfiguration":
                        string expectedType = pair.Value.GetValue<string>().Split(' ')[0];
                        Assert.Equal(expectedType, services.GetRequiredService<IFhirRuntimeConfiguration>().GetType().Name);
                        break;
                    default:
                        Assert.Fail($"Unknown bound-options expectation '{pair.Key}'.");
                        break;
                }
            }
        }

        internal static string Label(string kind)
        {
            int index = kind.IndexOf(" (", StringComparison.Ordinal);
            return index < 0 ? kind : kind.Substring(0, index);
        }

        /// <summary>
        /// Asserts a <c>provider-order.expected.json</c> section: relative order, counts and absences of the listed kinds.
        /// </summary>
        internal static void AssertProviderOrder(IConfigurationRoot configuration, JsonObject expected)
        {
            List<string> expectedOrder = BaselineTestData.ReadStrings(expected["relativeOrder"]).Select(Label).ToList();
            List<string> actual = ProviderKinds(configuration).Select(Label).ToList();

            Assert.Equal(expectedOrder, actual.Where(expectedOrder.Contains).Distinct().ToList());

            foreach (KeyValuePair<string, JsonNode> count in expected["counts"].AsObject())
            {
                Assert.Equal(count.Value.GetValue<int>(), actual.Count(kind => kind == Label(count.Key)));
            }

            foreach (string absent in BaselineTestData.ReadStrings(expected["absent"]))
            {
                Assert.DoesNotContain(Label(absent), actual);
            }
        }

        private static string KindOf(IConfigurationProvider provider)
        {
            switch (provider)
            {
                case AzureKeyVaultConfigurationProvider:
                    return "key-vault";
                case DictionaryExpansionConfigurationProvider:
                    return "dictionary-expansion over environment-variables";
                case CommandLineConfigurationProvider:
                    return "command-line";
                case EnvironmentVariablesConfigurationProvider environment:
                    // The prefixed (ASPNETCORE_) host source lives inside the chained host-settings provider.
                    return environment.ToString().Contains("Prefix", StringComparison.Ordinal) ? null : "environment-variables (all, no prefix)";
                case JsonConfigurationProvider json when json.GetType().FullName.Contains("DevelopmentAuthEnvironmentConfigurationSource", StringComparison.Ordinal):
                    return "development-auth-environment";
                case JsonConfigurationProvider json when string.Equals(json.Source.Path, "secrets.json", StringComparison.OrdinalIgnoreCase):
                    return "user-secrets";
                case JsonConfigurationProvider json:
                    return $"json-file:{json.Source.Path}";
                default:
                    return null;
            }
        }
    }
}
