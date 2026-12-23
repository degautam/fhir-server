---
name: azure-sql-to-sql-server-container
description: Migrate a .NET application from Azure SQL Database with Microsoft Entra ID or managed identity sign-in (Microsoft.Data.SqlClient, Authentication=Active Directory, access tokens) to a SQL Server container on AKS on Azure Local, signing in with a SQL login whose password comes from a Kubernetes Secret, with TLS verified against the site CA.
---

# Azure SQL Database to a SQL Server container on Azure Local

Azure SQL Database isn't available on Azure Local. On Azure Local the library's Recipe runs SQL Server
from Microsoft's image in the cluster, as one instance on a persistent volume, with TLS from the site
CA. The application keeps its driver, T-SQL and schema. Only how it reaches and signs in to the server
changes.

| | |
|---|---|
| Guide | [Azure SQL Database → Azure Local](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/sql-database/README.md) |
| Alternative | [SQL Server container](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/sql-database/alternatives/sql-server-container.md) |
| Recipe | [`Radius.Data/sqlServerDatabases` on a SQL Server container](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipes/sql-database/azure-local/sql-server/mssql-database.bicep) |
| Portability class | `protocol-compatible` |
| Status | Draft. Based on the library's samples; not yet validated by a customer port. |

## When to use

Use this skill when the rulebook maps Azure SQL Database to a SQL Server container, and the application
uses `Microsoft.Data.SqlClient` (directly, or through EF Core, Dapper or another library on top of it).

Don't use it for Azure SQL Managed Instance features that a single SQL Server instance doesn't have,
such as failover groups. Record those as gaps.

## Inputs from the rulebook

- Whether the Azure path stays (both targets, the default) or is removed (Azure Local only).
- The connection name in the application definition, for example `SQL`.
- The SQL Server version and edition the application needs. They're set in the Recipe Pack
  (`sqlServerTag`, `sqlServerEdition`), not in code.
- Whether the application creates its own schema at startup, or a setup job does.

## What carries over

- The engine, `Microsoft.Data.SqlClient`, T-SQL, the schema and migrations.
- Encrypted connections that verify the server's certificate (`Encrypt=True;TrustServerCertificate=False`).
- The application definition's `Radius.Data/sqlServerDatabases` resource. The Recipe Pack decides
  whether it's Azure SQL or a container.

## Steps

1. **Find every connection to Azure SQL.** List connection strings and where they're built, and how
   the application signs in: `Authentication=Active Directory Managed Identity`, `Active Directory
   Default`, `Active Directory Workload Identity`, `AccessToken`, `AccessTokenCallback`, or
   `Microsoft.Data.SqlClient.Extensions.Azure`. List Azure-only features the application uses (see
   [Feature map](#feature-map)).
2. **Build the connection from parts**, not from one stored connection string: the host, port and
   database from the Radius connection, and the login from separate settings. Use
   `SqlConnectionStringBuilder`.
3. **Add SQL login sign-in.** When a username and password are configured, set `UserID` and
   `Password`, and don't set `Authentication`, `AccessToken` or `AccessTokenCallback`. Otherwise keep
   the existing Entra sign-in for Azure. Fail at startup if neither is available. Never fall back from
   one to the other after a failure.
4. **Keep TLS verified.** Set `Encrypt` to `Mandatory` when the connection's `tls` value is
   `required`, and `TrustServerCertificate = false` always. The platform's site CA, in `SSL_CERT_FILE`,
   makes the certificate trusted with no code.
5. **Use a login with only the rights the application needs.** If the application creates or upgrades
   its own schema, it needs rights to do so. Otherwise, give it a login that can only read and write
   rows, created by a setup job.
6. **Wire the settings** in [Configuration](#configuration).
7. **Check the SQL Server version.** If the application uses features of a newer engine, such as new
   data types, the Recipe Pack's image tag must provide that version. Record it in the plan.
8. **Add tests** (see [Verification](#verification)).
9. **If the rulebook says Azure Local only,** remove the Entra sign-in code and
   `Microsoft.Data.SqlClient.Extensions.Azure` or `Azure.Identity` if nothing else uses them, in a
   separate commit.

## Connection map

| Azure SQL | SQL Server container | |
|---|---|---|
| `Server=tcp:<server>.database.windows.net,1433` | `Server=tcp:<host>,<port>`, from the connection | |
| `Authentication=Active Directory Managed Identity` or `Default` | `User ID` and `Password` | Password from a Kubernetes Secret |
| `AccessToken`, `AccessTokenCallback` | Not set | |
| `Encrypt=True;TrustServerCertificate=False` | The same | The certificate is from the site CA |
| Firewall rules, private endpoint | Kubernetes Service and network policies | Reachable inside the cluster only |

## Feature map

| Azure SQL Database | SQL Server container | |
|---|---|---|
| Service tier, vCores | Edition (`MSSQL_PID`), pod CPU and memory | Per-core editions are licensed for the cores the container can use. |
| Engine version | The image tag | Pin a cumulative update; mirror it into the site's registry. |
| Entra ID authentication | SQL logins | |
| Automated backups, point-in-time restore | None | The site schedules backups. |
| Zone redundancy, geo-replication | None, one instance | |
| Elastic queries, elastic jobs | No equivalent | Record as a gap. |

## Configuration

The SQL Server Recipe returns these values through the Radius connection. `<NAME>` is the connection
name in the application definition, in upper case.

| Variable | Value | From |
|---|---|---|
| `CONNECTION_<NAME>_HOST` | The server's Service name | The SQL Server Recipe |
| `CONNECTION_<NAME>_PORT` | `1433` | The SQL Server Recipe |
| `CONNECTION_<NAME>_DATABASE` | The database name | The SQL Server Recipe |
| `CONNECTION_<NAME>_USERNAME` | Always `sa`, the administrator | The SQL Server Recipe |
| `CONNECTION_<NAME>_TLS` | `required`, or `optional` without a certificate issuer | The SQL Server Recipe |
| A login name and password, for example `SQL_USERNAME` and `SQL_PASSWORD` | The application's own login | A Kubernetes Secret the platform creates, given to the container through the Recipe Pack's `containerEnvFromSecrets` |
| `SSL_CERT_FILE` | Site CA bundle | The Recipe Pack, on every container |

- The Recipe returns no password. The administrator login, `sa`, is for setup only. The application
  signs in with its own login, from a Secret the platform creates on site.
- Choose the names of the login settings for the application. The Order Management sample uses
  `SQL_USERNAME` and `SQL_PASSWORD`, in a Secret named `<service>-db-credentials`.
- Don't put the password in the application definition, in committed configuration or in logs.

## Sample code

```csharp
public SqlConnection CreateConnection()
{
    var builder = new SqlConnectionStringBuilder
    {
        DataSource = $"tcp:{_options.Host},{_options.Port}",
        InitialCatalog = _options.Database,
        Encrypt = _options.TlsRequired ? SqlConnectionEncryptOption.Mandatory : SqlConnectionEncryptOption.Optional,
        TrustServerCertificate = false,
    };

    if (_login.Password is not null)
    {
        builder.UserID = _login.UserName;
        builder.Password = _login.Password;
        return new SqlConnection(builder.ConnectionString);
    }

    // Azure: keep the existing Entra sign-in.
    return new SqlConnection(builder.ConnectionString) { AccessTokenCallback = _tokenCallback };
}
```

The Order Management sample does this in
[SqlConnectionFactory.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Shared/Persistence/SqlConnectionFactory.cs),
[SqlOptions.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Shared/Configuration/SqlOptions.cs)
and [DatabaseLogin.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Shared/Identity/DatabaseLogin.cs).

## Don't

- Don't set `TrustServerCertificate=True` or `Encrypt=False` to get past a certificate error. Fix the
  trust instead.
- Don't use the `sa` login in the application, unless it must create its own schema and the rulebook
  allows it.
- Don't keep an Entra or managed identity sign-in on the Azure Local path.
- Don't copy data. Moving the database is a separate task, for example a BACPAC export and import.

## Verification

- `dotnet build` succeeds, and existing tests pass.
- Unit tests cover building the connection: SQL login when a password is set, Entra sign-in otherwise,
  and a clear error when neither is available.
- An integration test against SQL Server in a container (`mcr.microsoft.com/mssql/server`, the same
  version as the Recipe Pack) opens a connection and runs the application's schema setup or a query.
  Report it as unverified if no container runtime is available.
- With a SQL login configured, no Azure token is requested.
- No password or connection string with a password is in source or committed configuration.

## Known limitations

- One instance: no failover, backups or point-in-time restore. The site runs them.
- No Entra ID sign-in to the container.
- The SQL Database guide may not be published yet. See the Recipe and the
  [SQL Server image documentation](https://learn.microsoft.com/sql/linux/sql-server-linux-docker-container-deployment).
