// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.SqlServer.Registration;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.SqlServer.UnitTests.Registration
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.DataSourceValidation)]
    public class SqlServerContainerConfigurationTests
    {
        [Fact]
        public void GivenNoNativeSettings_WhenRead_ThenExistingAzureConfigurationIsUntouched()
        {
            // Arrange
            var settings = new Dictionary<string, string>
            {
                ["SqlServer:ConnectionString"] = "Server=azure.test;Authentication=ActiveDirectoryMSI",
            };
            IConfiguration configuration = Build(settings);

            // Act
            string result = SqlServerContainerConfiguration.ReadConnectionString(configuration);

            // Assert
            Assert.Null(result);
            Assert.Equal(settings["SqlServer:ConnectionString"], configuration["SqlServer:ConnectionString"]);
        }

        [Fact]
        public void GivenNativeLogin_WhenBuilt_ThenPasswordCannotInjectConnectionProperties()
        {
            // Arrange
            Dictionary<string, string> settings = NativeSettings();
            settings["SQL_PASSWORD"] += ";Trust Server Certificate=True;Encrypt=False;Authentication=ActiveDirectoryMSI;'\"=ü李 ";

            // Act
            string result = SqlServerContainerConfiguration.ReadConnectionString(Build(settings));
            var connection = new SqlConnectionStringBuilder(result);

            // Assert
            Assert.Equal("tcp:sql.unit.test,1433", connection.DataSource);
            Assert.Equal(settings["CONNECTION_SQL_DATABASE"], connection.InitialCatalog);
            Assert.Equal(settings["SQL_USERNAME"], connection.UserID);
            Assert.NotEqual(settings["CONNECTION_SQL_USERNAME"], connection.UserID);
            Assert.Equal(settings["SQL_PASSWORD"], connection.Password);
            Assert.Equal(SqlConnectionEncryptOption.Mandatory, connection.Encrypt);
            Assert.False(connection.TrustServerCertificate);
            Assert.False(connection.IntegratedSecurity);
            Assert.Equal(SqlAuthenticationMethod.NotSpecified, connection.Authentication);
            Assert.False(connection.ShouldSerialize("Authentication"));
        }

        [Theory]
        [InlineData("CONNECTION_SQL_HOST")]
        [InlineData("CONNECTION_SQL_PORT")]
        [InlineData("CONNECTION_SQL_DATABASE")]
        [InlineData("CONNECTION_SQL_TLS")]
        [InlineData("SQL_USERNAME")]
        [InlineData("SQL_PASSWORD")]
        [InlineData("SSL_CERT_FILE")]
        public void GivenMissingNativeSetting_WhenRead_ThenFailureNamesOnlyTheSetting(string setting)
        {
            // Arrange
            Dictionary<string, string> settings = NativeSettings();
            settings[setting] = " ";

            // Act
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => SqlServerContainerConfiguration.ReadConnectionString(Build(settings)));

            // Assert
            Assert.Contains(setting, error.Message, StringComparison.Ordinal);
            AssertSecretSafe(error, settings);
        }

        [Theory]
        [InlineData("CONNECTION_SQL_PORT", "14x3")]
        [InlineData("CONNECTION_SQL_PORT", "0")]
        [InlineData("CONNECTION_SQL_PORT", "65536")]
        [InlineData("CONNECTION_SQL_PORT", "-1")]
        [InlineData("CONNECTION_SQL_TLS", "optional")]
        [InlineData("CONNECTION_SQL_HOST", "tcp:sql.unit.test,1433")]
        [InlineData("CONNECTION_SQL_HOST", "sql.unit.test;Encrypt=False")]
        [InlineData("SQL_USERNAME", "sa")]
        [InlineData("SQL_USERNAME", " SA ")]
        [InlineData("DataStore", "CosmosDb")]
        [InlineData("SqlServer:AuthenticationType", "ManagedIdentity")]
        [InlineData("SqlServer:ManagedIdentityClientId", "unit-client-sentinel")]
        public void GivenInvalidNativeSetting_WhenRead_ThenFailureIsSecretSafe(string setting, string value)
        {
            // Arrange
            Dictionary<string, string> settings = NativeSettings();
            settings[setting] = value;

            // Act
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => SqlServerContainerConfiguration.ReadConnectionString(Build(settings)));

            // Assert
            Assert.Contains(setting, error.Message, StringComparison.Ordinal);
            AssertSecretSafe(error, settings);
        }

        [Theory]
        [InlineData("1")]
        [InlineData("65535")]
        public void GivenBoundaryPort_WhenRead_ThenPortIsPreserved(string port)
        {
            // Arrange
            Dictionary<string, string> settings = NativeSettings();
            settings["CONNECTION_SQL_PORT"] = port;

            // Act
            var connection = new SqlConnectionStringBuilder(SqlServerContainerConfiguration.ReadConnectionString(Build(settings)));

            // Assert
            Assert.Equal($"tcp:sql.unit.test,{port}", connection.DataSource);
        }

        [Fact]
        public void GivenBothConnectionShapes_WhenRead_ThenNeitherSilentlyWins()
        {
            // Arrange
            Dictionary<string, string> settings = NativeSettings();
            settings["SqlServer:ConnectionString"] = new SqlConnectionStringBuilder
            {
                DataSource = "conflicting.unit.test",
                Password = Guid.NewGuid().ToString(),
            }.ConnectionString;

            // Act
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => SqlServerContainerConfiguration.ReadConnectionString(Build(settings)));

            // Assert
            Assert.Contains("CONNECTION_SQL_HOST", error.Message, StringComparison.Ordinal);
            Assert.Contains("SqlServer:ConnectionString", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(settings["SqlServer:ConnectionString"], error.Message, StringComparison.Ordinal);
            AssertSecretSafe(error, settings);
        }

        [Theory]
        [InlineData("SQL_PASSWORD")]
        [InlineData("CONNECTION_SQL_USERNAME")]
        [InlineData("CONNECTION_SQL_HOST")]
        public void GivenOnlyOneNativeSetting_WhenRead_ThenNoAzureFallbackIsSelected(string setting)
        {
            // Arrange
            var settings = new Dictionary<string, string>
            {
                ["DataStore"] = "SqlServer",
                [setting] = Guid.NewGuid().ToString(),
            };

            // Act
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => SqlServerContainerConfiguration.ReadConnectionString(Build(settings)));

            // Assert
            Assert.Contains("CONNECTION_SQL_DATABASE", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(settings[setting], error.Message, StringComparison.Ordinal);
            Assert.Null(error.InnerException);
        }

        private static Dictionary<string, string> NativeSettings()
        {
            return new Dictionary<string, string>
            {
                ["DataStore"] = "SqlServer",
                ["CONNECTION_SQL_HOST"] = "sql.unit.test",
                ["CONNECTION_SQL_PORT"] = "1433",
                ["CONNECTION_SQL_DATABASE"] = "unit_database",
                ["CONNECTION_SQL_TLS"] = "required",
                ["CONNECTION_SQL_USERNAME"] = "sa",
                ["SQL_USERNAME"] = "unit_app",
                ["SQL_PASSWORD"] = Guid.NewGuid().ToString(),
                ["SSL_CERT_FILE"] = "unit-ca.pem",
            };
        }

        private static IConfiguration Build(Dictionary<string, string> settings)
        {
            return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        }

        private static void AssertSecretSafe(InvalidOperationException error, Dictionary<string, string> settings)
        {
            if (!string.IsNullOrWhiteSpace(settings["SQL_PASSWORD"]))
            {
                Assert.DoesNotContain(settings["SQL_PASSWORD"], error.Message, StringComparison.Ordinal);
            }

            Assert.DoesNotContain("sql.unit.test", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("unit_database", error.Message, StringComparison.Ordinal);
            Assert.Null(error.InnerException);
        }
    }
}
