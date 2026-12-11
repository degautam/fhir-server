// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Azure.Core;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Registration;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.SqlServer;
using Microsoft.Health.SqlServer.Configs;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Web.UnitTests
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.DataSourceValidation)]
    public class StartupSqlServerContainerTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void GivenRadiusSql_WhenStartupComposes_ThenNativeConnectionAndSchemaBehaviorArePreserved(bool initialize)
        {
            // Arrange
            Dictionary<string, string> settings = Settings();
            settings["SqlServer:Initialize"] = initialize.ToString();
            settings["SqlServer:AllowDatabaseCreation"] = initialize.ToString();
            settings["SqlServer:SchemaOptions:AutomaticUpdatesEnabled"] = initialize.ToString();
            settings["CONNECTION_SQL_HOST"] = "sql.unit.test";
            settings["CONNECTION_SQL_PORT"] = "1433";
            settings["CONNECTION_SQL_DATABASE"] = "unit_database";
            settings["CONNECTION_SQL_TLS"] = "required";
            settings["CONNECTION_SQL_USERNAME"] = "sa";
            settings["SQL_USERNAME"] = "unit_app";
            settings["SQL_PASSWORD"] = Guid.NewGuid().ToString() + ";Encrypt=False;'\"=李 ";
            settings["SSL_CERT_FILE"] = "unit-ca.pem";
            ServiceCollection services = Compose(settings);
            services.AddSingleton<TokenCredential>(_ => throw new InvalidOperationException("SQL must not construct an Azure credential."));
            services.AddSingleton<IAccessTokenProvider>(_ => throw new InvalidOperationException("SQL must not request a service token."));
            using ServiceProvider provider = services.BuildServiceProvider();

            // Act
            var options = provider.GetRequiredService<IOptions<SqlServerDataStoreConfiguration>>().Value;
            ISqlConnectionBuilder builder = provider.GetRequiredService<ISqlConnectionBuilder>();
            using SqlConnection connection = builder.GetSqlConnection();
            var parsed = new SqlConnectionStringBuilder(connection.ConnectionString);

            // Assert
            Assert.IsType<DefaultSqlConnectionBuilder>(builder);
            Assert.Equal(ConnectionState.Closed, connection.State);
            Assert.Null(connection.AccessToken);
            Assert.Null(connection.AccessTokenCallback);
            Assert.Equal("tcp:sql.unit.test,1433", parsed.DataSource);
            Assert.Equal("unit_database", parsed.InitialCatalog);
            Assert.Equal("unit_app", parsed.UserID);
            Assert.Equal(settings["SQL_PASSWORD"], parsed.Password);
            Assert.Equal(SqlAuthenticationMethod.NotSpecified, parsed.Authentication);
            Assert.False(parsed.IntegratedSecurity);
            Assert.Equal(SqlConnectionEncryptOption.Mandatory, parsed.Encrypt);
            Assert.False(parsed.TrustServerCertificate);
            Assert.Equal(initialize, options.Initialize);
            Assert.Equal(initialize, options.AllowDatabaseCreation);
            Assert.Equal(initialize, options.SchemaOptions.AutomaticUpdatesEnabled);
            Assert.IsType<AzureHealthDataServicesRuntimeConfiguration>(provider.GetRequiredService<IFhirRuntimeConfiguration>());
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.FullName?.Contains("CosmosClient", StringComparison.Ordinal) == true);

            Dictionary<string, string> azureSettings = Settings();
            azureSettings["SqlServer:ConnectionString"] = "Server=azure.unit.test;Authentication=ActiveDirectoryMSI;Encrypt=True;TrustServerCertificate=False";
            ServiceCollection azureServices = Compose(azureSettings);
            Assert.NotEmpty(SqlHostedServices(azureServices));
            Assert.Equal(SqlHostedServices(azureServices), SqlHostedServices(services));
        }

        [Fact]
        public void GivenAzureConnectionString_WhenStartupComposes_ThenEntraSignInRemainsUnchanged()
        {
            // Arrange
            Dictionary<string, string> settings = Settings();
            settings["SqlServer:ConnectionString"] = "Server=azure.unit.test;Initial Catalog=fhir;Authentication=ActiveDirectoryMSI;Encrypt=True;TrustServerCertificate=False";
            using ServiceProvider provider = Compose(settings).BuildServiceProvider();

            // Act
            using SqlConnection connection = provider.GetRequiredService<ISqlConnectionBuilder>().GetSqlConnection();
            var parsed = new SqlConnectionStringBuilder(connection.ConnectionString);

            // Assert
            Assert.Equal(new SqlConnectionStringBuilder(settings["SqlServer:ConnectionString"]).Authentication, parsed.Authentication);
            Assert.Equal("azure.unit.test", parsed.DataSource);
            Assert.Equal("fhir", parsed.InitialCatalog);
            Assert.Equal(ConnectionState.Closed, connection.State);
            Assert.Null(connection.AccessToken);
        }

        [Fact]
        public void GivenPartialRadiusSqlWithCosmos_WhenStartupComposes_ThenItFailsBeforeRegisteringAnyServices()
        {
            // Arrange
            Dictionary<string, string> settings = Settings();
            settings["DataStore"] = "CosmosDb";
            settings["CONNECTION_SQL_HOST"] = "sql.unit.test";
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            var services = new ServiceCollection();

            // Act
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => new Startup(configuration).ConfigureServices(services));

            // Assert
            Assert.Contains("DataStore", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(settings["CONNECTION_SQL_HOST"], error.Message, StringComparison.Ordinal);
            Assert.Empty(services);
        }

        private static Dictionary<string, string> Settings()
        {
            return new Dictionary<string, string>
            {
                ["DataStore"] = "SqlServer",
                ["FhirServer:Security:Enabled"] = "false",
                ["TaskHosting:Enabled"] = "false",
            };
        }

        private static ServiceCollection Compose(Dictionary<string, string> settings)
        {
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            var services = new ServiceCollection();
            services.AddSingleton(configuration);
            services.AddLogging();
            new Startup(configuration).ConfigureServices(services);
            return services;
        }

        private static string[] SqlHostedServices(IServiceCollection services)
        {
            return services.Where(descriptor => descriptor.ServiceType == typeof(IHostedService))
                .Select(descriptor => descriptor.ImplementationType?.FullName ?? descriptor.ImplementationFactory?.Method.ToString())
                .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        }
    }
}
