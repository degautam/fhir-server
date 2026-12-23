// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Health.Fhir.Api.Configs;
using Microsoft.Health.Fhir.Core.Logging.Metrics;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Web.UnitTests
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, "AzureLocalHostingUnit")]
    public class AzureLocalHostingTests
    {
        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("false", false)]
        [InlineData("true", true)]
        [InlineData("TRUE", true)]
        public void GivenHostingConfiguration_WhenBindingForwardedHeaders_ThenOnlyExplicitOptInChangesAzureDefaults(string enabled, bool expectedEnabled)
        {
            // Arrange
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ASPNETCORE_FORWARDEDHEADERS_ENABLED"] = enabled,
                ["FhirServer:ForwardedHeaders:KnownNetworks:0"] = "10.244.0.0/16",
                ["FhirServer:ForwardedHeaders:AllowedHosts:0"] = "fhir.site.test",
            }).Build();
            var services = new ServiceCollection();
            services.AddFhirServer(configuration);
            using ServiceProvider provider = services.BuildServiceProvider();

            // Act
            ForwardedHeadersOptions options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

            // Assert
            Assert.Equal(expectedEnabled, options.ForwardedHeaders.HasFlag(Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedHost));
            Assert.Equal(expectedEnabled, options.ForwardedHeaders.HasFlag(Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedPrefix));
            if (expectedEnabled)
            {
                Assert.Empty(options.KnownProxies);
                Assert.Single(options.KnownIPNetworks, n => n.Equals(System.Net.IPNetwork.Parse("10.244.0.0/16")));
                Assert.Equal(new[] { "fhir.site.test" }, options.AllowedHosts);
            }
            else
            {
                Assert.Single(options.KnownProxies, p => p.Equals(IPAddress.IPv6Loopback));
                Assert.Single(options.KnownIPNetworks, n => n.Equals(System.Net.IPNetwork.Parse("127.0.0.0/8")));
                Assert.Empty(options.AllowedHosts);
            }
        }

        [Theory]
        [InlineData("true", "10.244.1.5", "fhir.site.test", "https|fhir.site.test")]
        [InlineData("true", "192.0.2.10", "fhir.site.test", "http|localhost")]
        [InlineData("true", "10.244.1.5", "attacker.test", "https|localhost")]
        [InlineData("false", "10.244.1.5", "fhir.site.test", "http|localhost")]
        public async Task GivenTlsIngress_WhenForwardingPublicOrigin_ThenOnlyConfiguredPeersAndHostsAreTrusted(
            string enabled,
            string peer,
            string forwardedHost,
            string expectedOrigin)
        {
            // Arrange: the ASP.NET Core web-host opt-in supplies For/Proto; production
            // AddFhirServer supplies Host/Prefix and the explicit trusted-peer/host lists.
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ASPNETCORE_FORWARDEDHEADERS_ENABLED"] = enabled,
                ["FhirServer:ForwardedHeaders:KnownNetworks:0"] = "10.244.0.0/16",
                ["FhirServer:ForwardedHeaders:AllowedHosts:0"] = "fhir.site.test",
            }).Build();
            var registrations = new ServiceCollection();
            registrations.AddFhirServer(configuration);
            using IHost host = await new HostBuilder()
                .ConfigureWebHostDefaults(web => web
                    .UseTestServer()
                    .UseSetting("ForwardedHeaders_Enabled", enabled)
                    .ConfigureServices(services =>
                    {
                        // Exercise the real options registrations without starting unrelated
                        // FHIR middleware or dependency workers in this focused unit test.
                        foreach (ServiceDescriptor descriptor in registrations.Where(d => d.ServiceType == typeof(IConfigureOptions<ForwardedHeadersOptions>)))
                        {
                            services.Add(descriptor);
                        }
                    })
                    .Configure(app =>
                    {
                        app.Run(context => context.Response.WriteAsync($"{context.Request.Scheme}|{context.Request.Host}"));
                    }))
                .StartAsync();

            // Act
            HttpContext result = await host.GetTestServer().SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
                context.Request.Scheme = "http";
                context.Request.Host = new HostString("localhost");
                context.Request.Path = "/";
                context.Request.Headers["X-Forwarded-Proto"] = "https";
                context.Request.Headers["X-Forwarded-Host"] = forwardedHost;
            });
            using var reader = new StreamReader(result.Response.Body);
            string body = await reader.ReadToEndAsync();

            // Assert
            Assert.Equal(StatusCodes.Status200OK, result.Response.StatusCode);
            Assert.Equal(expectedOrigin, body);
        }

        [Theory]
        [InlineData(HealthStatus.Healthy, HttpStatusCode.OK)]
        [InlineData(HealthStatus.Degraded, HttpStatusCode.OK)]
        [InlineData(HealthStatus.Unhealthy, HttpStatusCode.ServiceUnavailable)]
        public async Task GivenProbeDependencyStatus_WhenCallingProductionHealthEndpoint_ThenAnonymousStatusAndDescriptionArePreserved(
            HealthStatus status,
            HttpStatusCode expectedStatus)
        {
            // Arrange: only the dependency check and metrics sink are substituted.
            IHealthCheck check = Substitute.For<IHealthCheck>();
            check.CheckHealthAsync(Arg.Any<HealthCheckContext>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new HealthCheckResult(status, "Synthetic site dependency status.")));
            using IHost host = await new HostBuilder()
                .ConfigureWebHost(web => web
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddControllers();
                        services.Configure<FhirServerConfiguration>(_ => { });
                        services.AddSingleton(Substitute.For<IServiceMetricHandler>());
                        services.AddHealthChecks().AddCheck("site-store", check);
                    })
                    .Configure(app => app.UseFhirServer()))
                .StartAsync();
            using HttpClient client = host.GetTestClient();

            // Act: no token; this is the unchanged production route and response writer.
            using HttpResponseMessage response = await client.GetAsync("/health/check");
            string body = await response.Content.ReadAsStringAsync();

            // Assert
            Assert.Equal(expectedStatus, response.StatusCode);
            Assert.Empty(response.Headers.WwwAuthenticate);
            Assert.Contains("\"description\":\"Synthetic site dependency status.\"", body, StringComparison.Ordinal);
            Assert.Contains($"\"overallStatus\":\"{status}\"", body, StringComparison.Ordinal);
        }
    }
}
