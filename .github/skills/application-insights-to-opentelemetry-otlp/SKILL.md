---
name: application-insights-to-opentelemetry-otlp
description: Migrate a .NET application from Azure Monitor Application Insights (Microsoft.ApplicationInsights.AspNetCore with TelemetryClient, or Azure.Monitor.OpenTelemetry.AspNetCore with UseAzureMonitor) to OpenTelemetry with the OTLP exporter (OpenTelemetry.Exporter.OpenTelemetryProtocol) sending traces, metrics and logs to an on-site OpenTelemetry Collector with Prometheus, Loki, Tempo and Grafana on Azure Local, with the exporter chosen from configuration.
---

# Application Insights to OpenTelemetry (OTLP) on Azure Local

Application Insights and Log Analytics run in Azure. On Azure Local the application sends its traces,
metrics and logs with OpenTelemetry to an OpenTelemetry Collector in the cluster. The collector passes
them to Prometheus, Loki and Tempo, and Grafana shows them. Everything stays on site, so it keeps
working when the site has no or limited connectivity to Azure.

This skill follows the library's approach: one OpenTelemetry setup in the application, with an Azure
Monitor exporter and an OTLP exporter, and the exporter chosen at startup from configuration. The same
container image then runs on Azure and on Azure Local.

| | |
|---|---|
| Guide | [Application Insights and Log Analytics → Azure Local](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/application-insights/README.md) |
| Alternative | [OpenTelemetry Collector with Prometheus, Loki, Tempo and Grafana](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/application-insights/alternatives/grafana-stack.md) |
| Recipe Pack setting | `otlpEndpoint` in [azure-local.bicep](https://github.com/Azure-Samples/portability-patterns-library/blob/main/recipe-packs/azure-local.bicep). There is no Recipe: the platform team installs the stack. |
| Portability class | `adapter-required` |
| Status | Draft. Based on the library's samples; not yet validated by a customer port. |

## When to use

Use this skill when the rulebook maps Application Insights to the OpenTelemetry Collector with
Prometheus, Loki, Tempo and Grafana, and the application uses one of:

- `Microsoft.ApplicationInsights.AspNetCore` or `Microsoft.ApplicationInsights.WorkerService`
  (`AddApplicationInsightsTelemetry`, `TelemetryClient`, `ITelemetryInitializer`, `ITelemetryProcessor`);
- `Azure.Monitor.OpenTelemetry.AspNetCore` (`UseAzureMonitor`) or `Azure.Monitor.OpenTelemetry.Exporter`.

Don't use it for installing the stack, building dashboards or writing alert rules. These are platform
work. Don't use it for browser telemetry (the Application Insights JavaScript SDK).

## Inputs from the rulebook

- Whether the Azure path stays (both targets, the default) or is removed (Azure Local only).
- The service name each container reports as (`OTEL_SERVICE_NAME`).
- The application's own trace sources and meters, and the client libraries whose spans must be kept,
  such as a queue client.
- Any alerts and dashboards that must exist on Azure Local. The platform team rebuilds them.

## What carries over

- The OpenTelemetry instrumentation: automatic instrumentation for ASP.NET Core, HTTP clients and SQL,
  and the application's own spans, metrics and logs.
- W3C trace context (`traceparent`) across services and queues, so one request stays one trace.
- Span names, metric names and log properties. They are the same in both backends.
- Existing Prometheus endpoints the application already serves.

## Steps

1. **Find every telemetry call.** List each use of `AddApplicationInsightsTelemetry`, `TelemetryClient`
   (`TrackEvent`, `TrackMetric`, `GetMetric`, `TrackDependency`, `TrackRequest`, `TrackException`,
   `TrackTrace`, `StartOperation`), `ITelemetryInitializer`, `ITelemetryProcessor`, `UseAzureMonitor`
   and `UseAzureMonitorExporter`. Record the custom properties each one adds.
2. **Move the classic SDK to OpenTelemetry first,** if the application uses it. Replace each call with
   the table in [Telemetry map](#telemetry-map), and remove the Application Insights packages in the
   same change. Don't run the Application Insights SDK and OpenTelemetry side by side.
3. **Put all telemetry setup in one place,** such as one extension method every service calls. Add:
   - `ConfigureResource` with `AddService(serviceName, serviceInstanceId: Environment.MachineName)`,
     where the service name is `OTEL_SERVICE_NAME` when set;
   - `WithTracing`: `AddSource` for the application's `ActivitySource` and for client libraries that
     carry trace context, then `AddAspNetCoreInstrumentation`, `AddHttpClientInstrumentation` and
     `AddSqlClientInstrumentation` as needed;
   - `WithMetrics`: `AddMeter` for the application's meters, then `AddAspNetCoreInstrumentation`,
     `AddHttpClientInstrumentation` and `AddRuntimeInstrumentation`;
   - `WithLogging`, with `IncludeFormattedMessage` and `IncludeScopes`.
4. **Add the packages** `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`
   and the instrumentation packages you use (`OpenTelemetry.Instrumentation.AspNetCore`,
   `OpenTelemetry.Instrumentation.Http`, `OpenTelemetry.Instrumentation.SqlClient`,
   `OpenTelemetry.Instrumentation.Runtime`). For the Azure path, use `Azure.Monitor.OpenTelemetry.Exporter`.
   Use central package management if the repository has it (`Directory.Packages.props`).
5. **Choose the exporter at startup** from `Telemetry:Exporter` (`Telemetry__Exporter` in the
   environment), which the Recipe Pack sets:
   - `AzureMonitor`: `UseAzureMonitorExporter`, with `APPLICATIONINSIGHTS_CONNECTION_STRING` and the
     application's existing Azure credential;
   - `Otlp`: `UseOtlpExporter()`, which reads `OTEL_EXPORTER_OTLP_ENDPOINT`;
   - `None`: no exporter.

   Fail at startup when the setting is missing or unknown, or when the chosen exporter's address isn't
   set. Never fall back from one exporter to the other.
6. **If the application uses `UseAzureMonitor`** (the Azure Monitor OpenTelemetry Distro), the distro
   adds instrumentation for you. Either keep `UseAzureMonitor` for `AzureMonitor` and add the same
   instrumentation yourself for `Otlp`, or move to `UseAzureMonitorExporter` with the shared
   instrumentation from step 3, as the library's sample does. Don't configure two providers for the
   same signal.
7. **Filter health probes** out of request tracing with the ASP.NET Core instrumentation's `Filter`
   option, so probe requests don't fill the trace store.
8. **Keep existing Prometheus endpoints.** Scraping them is platform work. Don't send the same metric
   through OTLP and a scrape endpoint, or Prometheus stores it twice.
9. **Set `OTEL_SERVICE_NAME`** per container in the application definition. Leave
   `Telemetry__Exporter` and `OTEL_EXPORTER_OTLP_ENDPOINT` to the Recipe Pack.
10. **Hand alerts and dashboards to the platform team.** List each workbook, KQL query and alert rule.
    They are rewritten in PromQL, LogQL or TraceQL, and notifications go through Alertmanager. See the
    [action groups guide](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/action-groups/README.md)
    and the sample's [Prometheus rules](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/infra/azurelocal/observability/monitoring/alerts.yaml).
11. **Add tests** for the exporter choice (see [Verification](#verification)).
12. **If the rulebook says Azure Local only,** remove the Azure Monitor exporter, its package and the
    `AzureMonitor` option, in a separate commit.

## Telemetry map

| Application Insights | OpenTelemetry (.NET) | Notes |
|---|---|---|
| `AddApplicationInsightsTelemetry` | `AddOpenTelemetry()` with `WithTracing`, `WithMetrics`, `WithLogging` and one exporter | |
| Connection string | `OTEL_EXPORTER_OTLP_ENDPOINT` | The connection string stays for the Azure path. |
| Cloud role name, role instance | `service.name`, `service.instance.id` resource attributes | Set with `AddService`. |
| Requests (automatic) | Server spans from `AddAspNetCoreInstrumentation` | |
| Dependencies (automatic HTTP, SQL) | `AddHttpClientInstrumentation`, `AddSqlClientInstrumentation` | |
| `TrackDependency`, `TrackRequest`, `StartOperation` | `ActivitySource.StartActivity(name, ActivityKind.Client)`, or `ActivityKind.Server` | Register the source with `AddSource`. |
| `TrackTrace` | `ILogger` | |
| `TrackException` | `ILogger.LogError(exception, ...)`, and `Activity.SetStatus(ActivityStatusCode.Error)` | |
| `TrackEvent` | A log record through `ILogger`, or `Activity.AddEvent` inside a span | Use a counter too if dashboards count it. |
| `TrackMetric`, `GetMetric` | `Counter<T>`, `Histogram<T>` from a `Meter` created with `IMeterFactory` | Register the meter with `AddMeter`. Prometheus adds suffixes, such as `_total` on counters. |
| Custom dimensions (properties) | Span tags (`SetTag`), log message template properties and scopes, metric tags | Keep metric tags low in cardinality. |
| `ITelemetryInitializer`, same value for the whole process | Resource attributes in `ConfigureResource` | |
| `ITelemetryInitializer`, per item | A `BaseProcessor<Activity>` added with `AddProcessor`; logging scopes for logs | |
| `ITelemetryProcessor` (filtering) | The instrumentation's `Filter` option, or a sampler (`SetSampler`) | |
| Adaptive sampling | `SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(ratio)))` | |
| Operation ID | Trace ID, propagated with `traceparent` | |
| Live Metrics, availability tests, smart detection | No equivalent | |

## Feature map

| Application Insights / Log Analytics | On the on-site stack | |
|---|---|---|
| Log Analytics workspace, retention | Prometheus, Loki and Tempo storage and retention | Set by the platform team |
| KQL | PromQL, LogQL, TraceQL | Queries are rewritten |
| Workbooks | Grafana dashboards | |
| Alert rules, action groups | Prometheus or Grafana alert rules, Alertmanager receivers | |
| Application Map | Service graph from traces in Tempo | |
| Microsoft Entra authentication for ingestion | Cluster-internal endpoint, network policies, optionally mutual TLS | |
| Azure RBAC on the workspace | Grafana users and teams, through the site's identity provider | |

## Configuration

The library's Recipe Packs give every container these values.

| Variable | Value | From |
|---|---|---|
| `Telemetry__Exporter` | `Otlp`, or `None` when the site has no collector | Azure Local Recipe Pack (`otlpEndpoint`) |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Collector endpoint, for example `https://otel-collector.observability.svc.cluster.local:4317` in the sample | Azure Local Recipe Pack (`otlpEndpoint`) |
| `Telemetry__Exporter` | `AzureMonitor`, or `None` | Azure Recipe Pack |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Application Insights connection string | Azure Recipe Pack |
| `SSL_CERT_FILE` | Site CA bundle, which signs the collector's certificate | Azure Local Recipe Pack, on every container |
| `OTEL_SERVICE_NAME` | The service's name | Application definition, per container |

- `UseOtlpExporter()` sends OTLP over gRPC by default (port 4317 in the sample). For OTLP over HTTP
  (port 4318), set `OTEL_EXPORTER_OTLP_PROTOCOL` to `http/protobuf`. See
  [OpenTelemetry SDK environment variables](https://opentelemetry.io/docs/specs/otel/configuration/sdk-environment-variables/).
- Don't hard-code an endpoint or connection string. Trust the site CA through `SSL_CERT_FILE`. Don't
  disable certificate validation.
- `Telemetry__Exporter` is the library's convention, not an OpenTelemetry setting. Read that name, or
  map it in the application definition. Don't rename it in the Recipe Pack.

## Sample code

From the Order Management sample's
[TelemetryExtensions.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Shared/Diagnostics/TelemetryExtensions.cs), shortened:

```csharp
public enum TelemetryExporter { AzureMonitor, Otlp, None }

public static TelemetryExporter ReadExporter(IConfiguration configuration)
{
    var value = configuration["Telemetry:Exporter"];
    if (!Enum.TryParse<TelemetryExporter>(value, ignoreCase: true, out var exporter) || int.TryParse(value, out _))
    {
        throw new InvalidOperationException($"Set Telemetry__Exporter to AzureMonitor, Otlp or None, not '{value}'.");
    }

    var address = exporter switch
    {
        TelemetryExporter.AzureMonitor => "APPLICATIONINSIGHTS_CONNECTION_STRING",
        TelemetryExporter.Otlp => "OTEL_EXPORTER_OTLP_ENDPOINT",
        _ => null
    };
    if (address is not null && string.IsNullOrWhiteSpace(configuration[address]))
    {
        throw new InvalidOperationException($"Telemetry__Exporter is {exporter}, but {address} is not set.");
    }

    return exporter;
}
```

```csharp
var exporter = ReadExporter(builder.Configuration);
var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? builder.Environment.ApplicationName;

var telemetry = builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(serviceName, serviceInstanceId: Environment.MachineName))
    .WithTracing(tracing => tracing
        .AddSource(AppTelemetry.Name)
        .AddAspNetCoreInstrumentation(o => o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/healthz"))
        .AddHttpClientInstrumentation()
        .AddSqlClientInstrumentation())
    .WithMetrics(metrics => metrics
        .AddMeter(AppTelemetry.Name)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation())
    .WithLogging(configureBuilder: null, configureOptions: o =>
    {
        o.IncludeFormattedMessage = true;
        o.IncludeScopes = true;
    });

switch (exporter)
{
    case TelemetryExporter.AzureMonitor:
        telemetry.UseAzureMonitorExporter(o =>
        {
            o.ConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
            o.Credential = azureCredential; // the application's existing Azure credential
        });
        break;
    case TelemetryExporter.Otlp:
        telemetry.UseOtlpExporter();
        break;
}
```

```csharp
// A TrackMetric call becomes an instrument on the application's meter.
public sealed class OrderMetrics
{
    private readonly Counter<long> _placed;

    public OrderMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(AppTelemetry.Name);
        _placed = meter.CreateCounter<long>("app.orders.placed", "{order}", "Orders accepted.");
    }

    public void OrderPlaced() => _placed.Add(1);
}
```

See also the sample's [OrderMetrics.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Shared/Diagnostics/OrderMetrics.cs).

## Don't

- Don't send telemetry to Azure Monitor and the collector at the same time, or fall back from one to
  the other.
- Don't default the exporter when `Telemetry__Exporter` is missing. Fail at startup.
- Don't run the Application Insights SDK next to OpenTelemetry, or configure two providers for one
  signal.
- Don't add an Azure endpoint or Entra ID dependency to the OTLP path.
- Don't put secrets in span tags, log properties or metric tags, and don't add personal data the logs
  don't already hold. Who can read Grafana is the platform team's decision.
- Don't install the stack, dashboards or alert rules from the application's code or definition.

## Verification

- `dotnet build` succeeds, and existing tests pass.
- Unit tests for the exporter choice cover each value, a missing or unknown value, and a chosen
  exporter without its address. See the sample's
  [TelemetryExporterTests.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/tests/OrderManagement.Tests/TelemetryExporterTests.cs).
- Run the application against an OpenTelemetry Collector in a container
  (`otel/opentelemetry-collector-contrib`) with the `debug` exporter. Check that spans, metrics and logs
  arrive with the right `service.name`. Report it as unverified if no container runtime is available.
- With `Otlp` selected, no Azure Monitor exporter is created. Search the OTLP code path for
  `Azure.Monitor` and `ApplicationInsights`.
- No `TelemetryClient`, `ITelemetryInitializer` or Application Insights package is left, unless the
  rulebook keeps them on purpose.
- On a cluster, one request shows as one trace in Tempo, its logs in Loki carry the same trace ID, and
  the application's metrics are in Prometheus.

## Known limitations

- No Live Metrics, availability tests or smart detection on the on-site stack.
- KQL queries, workbooks and alert rules don't carry over. They are rewritten.
- Telemetry already in Log Analytics stays there. The two backends don't share history.
- **Licence:** Grafana, Loki and Tempo are licensed under AGPL-3.0, and some organizations don't allow
  AGPL software. Because the application only speaks OpenTelemetry to the collector, an organization
  that doesn't allow AGPL could use an Apache-2.0 stack (OpenTelemetry Collector with Prometheus, Jaeger
  and OpenSearch, not evaluated by the library) or [Grafana Enterprise](https://grafana.com/licensing/),
  without changing the application.
- The site runs the stack: storage, retention, high availability, backups and upgrades are its own.
- The library didn't evaluate Application Insights .NET SDK 3.x, which keeps `TelemetryClient` on top
  of OpenTelemetry, or the Microsoft OpenTelemetry Distro (`Microsoft.OpenTelemetry`), with an OTLP
  exporter. This skill moves the application to the OpenTelemetry APIs directly.
- See [Limitations observed in the sample](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/application-insights/README.md#limitations-observed-in-the-sample).
