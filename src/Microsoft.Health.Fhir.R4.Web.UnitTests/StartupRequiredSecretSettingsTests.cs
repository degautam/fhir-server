// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Core.Features;
using Microsoft.Health.Fhir.Core.Registration;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Web.UnitTests
{
    /// <summary>
    /// Tests that startup fails, naming the setting and never its value, when a secret-backed setting required by an
    /// enabled consumer is missing, and that no requirement is added for a consumer that isn't selected.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SecretsConfiguration)]
    public class StartupRequiredSecretSettingsTests
    {
        private const string SqlConnectionStringSetting = "SqlServer:ConnectionString";

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void GivenSqlServerSelected_WhenTheConnectionStringIsMissingOrBlank_ThenStartupFailsNamingTheSetting(string connectionString)
        {
            // Arrange
            IConfiguration configuration = BuildConfiguration(KnownDataStores.SqlServer, connectionString);
            var services = new ServiceCollection();

            // Act
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => new Startup(configuration).ConfigureServices(services));

            // Assert
            Assert.Contains($"'{SqlConnectionStringSetting}'", exception.Message, StringComparison.Ordinal);
            Assert.Contains("SqlServer__ConnectionString", exception.Message, StringComparison.Ordinal);
            Assert.Null(exception.InnerException);
        }

        [Theory]
        [InlineData("SqlServer")]
        [InlineData("sqlserver")]
        public void GivenSqlServerSelectedInAnyCase_WhenTheConnectionStringIsPresent_ThenServicesAreConfigured(string dataStore)
        {
            // Arrange
            const string connectionString = "Server=sql.local.test;Initial Catalog=fhir;Application Name=SYNTHETIC-SENTINEL";
            IConfiguration configuration = BuildConfiguration(dataStore, connectionString);
            var services = new ServiceCollection();

            // Act
            new Startup(configuration).ConfigureServices(services);

            // Assert
            ServiceDescriptor runtime = Assert.Single(services, d => d.ServiceType == typeof(IFhirRuntimeConfiguration));
            Assert.IsType<AzureHealthDataServicesRuntimeConfiguration>(runtime.ImplementationInstance);
        }

        [Fact]
        public void GivenCosmosDbSelected_WhenNoSqlConnectionStringIsConfigured_ThenServicesAreConfigured()
        {
            // Arrange
            IConfiguration configuration = BuildConfiguration(KnownDataStores.CosmosDb, null);
            var services = new ServiceCollection();

            // Act
            new Startup(configuration).ConfigureServices(services);

            // Assert
            ServiceDescriptor runtime = Assert.Single(services, d => d.ServiceType == typeof(IFhirRuntimeConfiguration));
            Assert.IsType<AzureApiForFhirRuntimeConfiguration>(runtime.ImplementationInstance);
        }

        [Fact]
        public void GivenSqlServerSelected_WhenTheConnectionStringIsMissing_ThenTheMessageDoesNotContainOtherSettingValues()
        {
            // Arrange
            const string sentinel = "SYNTHETIC-SENTINEL-COSMOS-KEY";
            IConfiguration configuration = BuildConfiguration(
                KnownDataStores.SqlServer,
                null,
                new KeyValuePair<string, string>("CosmosDb:Key", sentinel));
            var services = new ServiceCollection();

            // Act
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => new Startup(configuration).ConfigureServices(services));

            // Assert
            Assert.DoesNotContain(sentinel, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(services, d => d.ServiceType.FullName == "Microsoft.Health.SqlServer.ISqlConnectionBuilder");
        }

        private static IConfiguration BuildConfiguration(string dataStore, string sqlConnectionString, params KeyValuePair<string, string>[] extra)
        {
            var settings = new Dictionary<string, string>
            {
                ["DataStore"] = dataStore,
                [SqlConnectionStringSetting] = sqlConnectionString,
                ["FhirServer:Security:Enabled"] = "false",
                ["TaskHosting:Enabled"] = "false",
            };

            foreach (KeyValuePair<string, string> pair in extra)
            {
                settings[pair.Key] = pair.Value;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        }
    }
}
