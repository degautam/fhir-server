// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.ApplicationInsights.AspNetCore.Extensions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.CosmosDb.Core.Features.Storage;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration;
using Microsoft.Health.SqlServer;
using Microsoft.Health.SqlServer.Configs;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Frozen TC-SQL acceptance through production R4 composition and the real SQL connection builder.
    /// Connections stay closed; schema, store and transport boundaries are mocked, not live SQL verification.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SqlServerContainer)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class SqlServerContainerPostMigrationIT : SecretsConfigurationTestBase
    {
        private const string Overlays = "configuration/sql.overlays.json";
        private readonly AzureLocalTestData.SentinelValues _sentinels = new();
        private readonly JsonObject _expected = AzureLocalTestData.Load("expectations/sql/connection.expected.json");

        [Fact]
        public void TcSql001_AzureManagedIdentity()
        {
            VerifyConnection("azure-msi");
        }

        [Fact]
        public void TcSql002_SecretConnectionString()
        {
            VerifyConnection("local-connection-string-sql-login");
        }

        [Fact]
        public void TcSql003_RadiusParts()
        {
            VerifyConnection("local-parts");
        }

        [Fact]
        public void TcSql004_MissingLoginOrDatabase()
        {
            VerifyFailure("local-parts-missing-password");
            VerifyFailure("local-parts-missing-database");

            // Metadata additionally requires missing user and server, with the same fail-closed contract.
            foreach (string missing in new[] { "SQL_USERNAME", "CONNECTION_SQL_HOST" })
            {
                using var files = new MountedFiles(_sentinels);
                string[] args = Apply("local-parts");
                Environment.Unset(missing);
                AssertStartupFailure(args, new JsonObject { ["messageMustContain"] = new JsonArray(missing) });
            }
        }

        [Fact]
        public void TcSql005_SpecialPassword()
        {
            VerifyConnection("local-parts-special-password");
        }

        [Fact]
        public void TcSql006_UnencryptedTransport()
        {
            VerifyFailure("local-parts-tls-optional");
        }

        [Fact]
        public void TcSql007_InvalidPort()
        {
            VerifyFailure("local-parts-bad-port");
        }

        [Fact]
        public void TcSql008_ConflictingShapes()
        {
            VerifyFailure("local-parts-with-connection-string");
        }

        [Fact]
        public void TcSql009_MissingEverything()
        {
            // Arrange
            string[] args = AzureLocalTestData.ApplyBaseFile(Environment, "configuration/azlocal.base.env.json", _sentinels);
            Environment.Unset("SqlServer__ConnectionString");

            // Act / Assert
            AssertStartupFailure(args, _expected["startupFailures"]["azlocal-missing-everything"].AsObject());
        }

        [Fact]
        public void TcSql010_SchemaParity()
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            var sets = new List<string[]>();
            foreach (string row in new[] { "local-parts", "azure-msi" })
            {
                string[] args = Apply(row);
                Environment.Set("SqlServer__Initialize", "true");
                Environment.Set("SqlServer__AllowDatabaseCreation", "true");
                Environment.Set("SqlServer__SchemaOptions__AutomaticUpdatesEnabled", "true");
                using var credentials = new CredentialConstructionRecorder();
                int previousServices = Composer.SubstitutedHostedServices.Count;

                // Act: Build invokes production Startup; resolving descriptors does NOT start workers.
                using IWebHost host = Build(args, credentials);
                AssertOptions(host, _expected["local-parts"]["options"].AsObject());
                _ = host.Services.GetServices<IHostedService>().ToArray();
                sets.Add(Composer.SubstitutedHostedServices.Skip(previousServices).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());

                // Assert
                Assert.NotEmpty(sets.Last());
                AssertNoOutboundRequests();
                AssertNoDisclosure(null, _sentinels.All.ToArray());
            }

            Assert.Equal(sets[0], sets[1]);
        }

        private string[] Apply(string row)
        {
            // The platform supplies SSL_CERT_FILE on every container (config-contract.md).
            // Some row overlays only describe the variable under test; arrange their common
            // platform prerequisite from the existing frozen mounted-files fixture as well.
            return AzureLocalTestData.ApplyOverlay(Environment, Overlays, row, _sentinels);
        }

        private IWebHost Build(string[] args, CredentialConstructionRecorder credentials)
        {
            Composer.PreserveSqlConnectionBuilder = true;
            return Composer.CreateBuilder(args).ConfigureTestServices(services =>
            {
                // External Azure telemetry boundary only; no IMDS enrichment or ingestion.
                services.AddSingleton(Substitute.For<ITelemetryChannel>());
                services.AddSingleton(Substitute.For<IApplicationIdProvider>());
                services.PostConfigure<ApplicationInsightsServiceOptions>(options =>
                {
                    options.EnableQuickPulseMetricStream = false;
                    options.EnableAzureInstanceMetadataTelemetryModule = false;
                });
                credentials.Wrap(services);
            }).Build();
        }

        private void VerifyConnection(string row)
        {
            // Arrange: real process environment provider, not an in-memory replacement.
            using var files = new MountedFiles(_sentinels);
            string[] args = Apply(row);
            EnsureSiteCa(files);
            using var credentials = new CredentialConstructionRecorder();
            using IWebHost host = Build(args, credentials);
            ISqlConnectionBuilder builder = host.Services.GetRequiredService<ISqlConnectionBuilder>();
            Assert.Equal("Microsoft.Health.SqlServer.DefaultSqlConnectionBuilder", builder.GetType().FullName);
            Assert.NotSame(Composer.SqlConnectionBuilder, builder);

            // Act: the declared public entry point, with no Open/OpenAsync call.
            using SqlConnection connection = builder.GetSqlConnection();
            var actual = new SqlConnectionStringBuilder(connection.ConnectionString);

            // Assert: every frozen effective property, exact enum (no normalization or either/or).
            foreach (KeyValuePair<string, JsonNode> property in _expected[row]["effective"].AsObject())
            {
                switch (property.Key)
                {
                    case "Authentication":
                        Assert.Equal(Enum.Parse<SqlAuthenticationMethod>(property.Value.GetValue<string>()), actual.Authentication);
                        break;
                    case "Encrypt":
                        Assert.Equal("Mandatory", property.Value.GetValue<string>());
                        Assert.Equal(SqlConnectionEncryptOption.Mandatory, actual.Encrypt);
                        break;
                    case "Password":
                        string expectedPassword = row == "azure-msi"
                            ? property.Value.GetValue<string>()
                            : row == "local-connection-string-sql-login"
                                ? _sentinels.Get("SQL_PASSWORD")
                                : System.Environment.GetEnvironmentVariable("SQL_PASSWORD");

                        // Boolean assertion keeps synthetic credentials out of failure output.
                        Assert.True(expectedPassword == actual.Password, "The environment password must round-trip exactly.");
                        break;
                    default:
                        object expectedValue = property.Value.AsValue().TryGetValue<bool>(out bool boolean)
                            ? boolean
                            : property.Value.GetValue<string>();
                        Assert.Equal(expectedValue, typeof(SqlConnectionStringBuilder).GetProperty(property.Key).GetValue(actual));
                        break;
                }
            }

            if (_expected[row]["options"] is JsonObject options)
            {
                AssertOptions(host, options);
            }

            Assert.Equal(ConnectionState.Closed, connection.State);
            Assert.Null(connection.AccessToken);
            Assert.Null(connection.AccessTokenCallback);
            if (row == "azure-msi")
            {
                Assert.Equal(8, (int)actual.Authentication);
                Assert.NotEqual(SqlAuthenticationMethod.ActiveDirectoryManagedIdentity, actual.Authentication);
                Assert.Equal(System.Environment.GetEnvironmentVariable("SqlServer__ConnectionString"), host.Services.GetRequiredService<IOptions<SqlServerDataStoreConfiguration>>().Value.ConnectionString);
            }
            else
            {
                Assert.Equal(SqlAuthenticationMethod.NotSpecified, actual.Authentication);
                Assert.False(actual.IntegratedSecurity);
                Assert.NotEqual("sa", actual.UserID);
                Assert.Empty(credentials.AzureIdentityCredentials);
                AssertNoVaultOrCredential(GetConfiguration(host));
                Assert.Null(host.Services.GetService<ICosmosClientInitializer>());
                Assert.Empty(Composer.CosmosClientInitializer.ReceivedCalls());
            }

            Assert.Equal("true", GetConfiguration(host)["FhirServer:Security:Enabled"]);
            Assert.Equal("true", GetConfiguration(host)["FhirServer:Security:Authorization:Enabled"]);
            Assert.Empty(credentials.AzureIdentityEvents);
            AssertNoOutboundRequests();
            AssertNoDisclosure(null, _sentinels.All.Concat(files.WrittenContents).Append(actual.Password).ToArray());
        }

        private static void AssertOptions(IWebHost host, JsonObject expected)
        {
            SqlServerDataStoreConfiguration options = host.Services.GetRequiredService<IOptions<SqlServerDataStoreConfiguration>>().Value;
            foreach (KeyValuePair<string, JsonNode> pair in expected)
            {
                string[] path = pair.Key.Split('.').Skip(1).ToArray();
                object actual = options;
                foreach (string name in path)
                {
                    actual = actual.GetType().GetProperty(name).GetValue(actual);
                }

                if (pair.Value.AsValue().TryGetValue<bool>(out bool boolean))
                {
                    Assert.Equal(boolean, actual);
                }
                else
                {
                    Assert.Equal(pair.Value.GetValue<string>(), actual.ToString());
                }
            }
        }

        private void VerifyFailure(string row)
        {
            // Arrange
            using var files = new MountedFiles(_sentinels);
            string[] args = Apply(row);
            EnsureSiteCa(files);

            // Act / Assert
            AssertStartupFailure(args, _expected["startupFailures"][row].AsObject());
        }

        private void EnsureSiteCa(MountedFiles files)
        {
            Environment.Set("SSL_CERT_FILE", AzureLocalTestData.ResolvePlaceholders("{{TEMP_FILE:site-ca}}", _sentinels));
            Assert.True(System.IO.File.Exists(files.PathOf("site-ca")));
        }

        private void AssertStartupFailure(string[] args, JsonObject expected)
        {
            using var credentials = new CredentialConstructionRecorder();

            // Act: failure must occur inside production host composition, before EP11.
            Exception error = Record.Exception(() =>
            {
                using IWebHost host = Build(args, credentials);
            });

            // Assert
            Assert.NotNull(error);
            Exception cause = Assert.Single(Flatten(error), e => e.GetType() == typeof(InvalidOperationException));
            if (expected["exceptionType"] is JsonValue type)
            {
                Assert.Equal(type.GetValue<string>(), cause.GetType().FullName);
            }

            foreach (string text in AzureLocalTestData.ReadStrings(expected["messageMustContain"]).Concat(AzureLocalTestData.ReadStrings(expected["messageMustContainAll"])))
            {
                Assert.Contains(text, cause.Message, StringComparison.Ordinal);
            }

            if (expected["messageMustContainAnyOf"] is JsonArray any)
            {
                Assert.Contains(AzureLocalTestData.ReadStrings(any), text => cause.Message.Contains(text, StringComparison.Ordinal));
            }

            foreach (string text in AzureLocalTestData.ReadStrings(expected["messageMustNotContain"]))
            {
                Assert.DoesNotContain(text, cause.Message, StringComparison.Ordinal);
            }

            AssertNoDisclosure(error, _sentinels.All.Concat(new[]
            {
                System.Environment.GetEnvironmentVariable("SQL_USERNAME"),
                System.Environment.GetEnvironmentVariable("CONNECTION_SQL_HOST"),
                System.Environment.GetEnvironmentVariable("SQL_PASSWORD"),
            }).ToArray());
            Assert.Empty(credentials.Constructed);
            Assert.Empty(credentials.AzureIdentityEvents);
            AssertNoVaultOrCredential();
            AssertNoOutboundRequests();
        }
    }
}
