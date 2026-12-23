// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Globalization;
using System.Linq;
using EnsureThat;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.Core.Features;

namespace Microsoft.Health.Fhir.SqlServer.Registration
{
    /// <summary>
    /// Reads the Radius SQL connection and the application's native login from Kubernetes Secret settings.
    /// </summary>
    public static class SqlServerContainerConfiguration
    {
        private static readonly string[] RequiredSettings =
        {
            "CONNECTION_SQL_HOST",
            "CONNECTION_SQL_PORT",
            "CONNECTION_SQL_DATABASE",
            "CONNECTION_SQL_TLS",
            "SQL_USERNAME",
            "SQL_PASSWORD",
        };

        /// <summary>
        /// Builds a SQL-login connection with verified TLS, or returns null to preserve the existing connection-string path.
        /// </summary>
        /// <param name="configuration">Application settings, including environment variables.</param>
        /// <returns>The native connection string, or null when no Radius SQL or native-login setting is supplied.</returns>
        /// <exception cref="InvalidOperationException">Settings are missing, conflicting, or invalid. Values are never included.</exception>
        public static string ReadConnectionString(IConfiguration configuration)
        {
            EnsureArg.IsNotNull(configuration, nameof(configuration));

            if (!RequiredSettings.Append("CONNECTION_SQL_USERNAME").Any(name => configuration[name] != null))
            {
                return null;
            }

            if (!KnownDataStores.IsSqlServerDataStore(configuration["DataStore"]))
            {
                throw new InvalidOperationException("The setting 'DataStore' must select SqlServer when 'CONNECTION_SQL_HOST' or 'SQL_USERNAME'/'SQL_PASSWORD' is configured.");
            }

            if (!string.IsNullOrWhiteSpace(configuration["SqlServer:ConnectionString"]))
            {
                throw new InvalidOperationException("Configure either 'CONNECTION_SQL_HOST' and its SQL login settings or 'SqlServer:ConnectionString', not both.");
            }

            string[] missing = RequiredSettings.Append("SSL_CERT_FILE").Where(name => string.IsNullOrWhiteSpace(configuration[name])).ToArray();
            if (missing.Length > 0)
            {
                throw new InvalidOperationException($"Required SQL Server container settings are missing or empty: '{string.Join("', '", missing)}'.");
            }

            string authenticationType = configuration["SqlServer:AuthenticationType"];
            if ((!string.IsNullOrWhiteSpace(authenticationType) && !string.Equals(authenticationType, "ConnectionString", StringComparison.OrdinalIgnoreCase))
                || !string.IsNullOrWhiteSpace(configuration["SqlServer:ManagedIdentityClientId"]))
            {
                throw new InvalidOperationException("Remove 'SqlServer:AuthenticationType' and 'SqlServer:ManagedIdentityClientId' for the native SQL login selected by 'CONNECTION_SQL_HOST'.");
            }

            if (!string.Equals(configuration["CONNECTION_SQL_TLS"], "required", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The setting 'CONNECTION_SQL_TLS' must require verified TLS; provide the site CA through 'SSL_CERT_FILE'.");
            }

            if (!int.TryParse(configuration["CONNECTION_SQL_PORT"], NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port < 1 || port > 65535)
            {
                throw new InvalidOperationException("The setting 'CONNECTION_SQL_PORT' must be an integer between 1 and 65535.");
            }

            string host = configuration["CONNECTION_SQL_HOST"];
            if (Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4))
            {
                throw new InvalidOperationException("The setting 'CONNECTION_SQL_HOST' must be a DNS service name or IPv4 address, without a scheme, port or instance.");
            }

            if (string.Equals(configuration["SQL_USERNAME"].Trim(), "sa", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The setting 'SQL_USERNAME' must name the application's own login, not the setup administrator from 'CONNECTION_SQL_USERNAME'.");
            }

            try
            {
                return new SqlConnectionStringBuilder
                {
                    DataSource = $"tcp:{host},{port.ToString(CultureInfo.InvariantCulture)}",
                    InitialCatalog = configuration["CONNECTION_SQL_DATABASE"],
                    UserID = configuration["SQL_USERNAME"],
                    Password = configuration["SQL_PASSWORD"],
                    Encrypt = SqlConnectionEncryptOption.Mandatory,
                    TrustServerCertificate = false,
                    IntegratedSecurity = false,
                }.ConnectionString;
            }
            catch (ArgumentException)
            {
                // Driver validation may include supplied values. Never expose it or attach it as an inner exception.
                throw new InvalidOperationException("The settings 'CONNECTION_SQL_HOST', 'CONNECTION_SQL_DATABASE', 'SQL_USERNAME' and 'SQL_PASSWORD' must be valid SQL connection values.");
            }
        }
    }
}
