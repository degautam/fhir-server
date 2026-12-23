// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Self-checks for the test infrastructure, so that a zero tripwire count or a clean environment is meaningful: the outbound
    /// tripwire records a request sent through a real network handler, attributes only positively identified test-runner telemetry
    /// to the runner, and the environment scope restores what a case changed.
    /// No packet leaves the process: the handler's connect callback fails before any DNS lookup or connection.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SecretsConfiguration)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class SecretsTestInfrastructureTests
    {
        private const string IngestionHost = OutboundRequest.TestPlatformTelemetryHost;
        private const string RunnerEvents = "dotnet/testingplatform/host/testhostbuilt;dotnet/testingplatform/host/consoletesthostexit";

        [Theory]
        [InlineData(IngestionHost, RunnerEvents, true)]
        [InlineData(IngestionHost, "Microsoft.Health.Fhir/synthetic-host-event", false)]
        [InlineData(IngestionHost, "dotnet/testingplatform/host/testhostbuilt;GET Patient/baseline-patient-001", false)]
        [InlineData(IngestionHost, "", false)]
        [InlineData("baseline-kv.vault.azure.net", RunnerEvents, false)]
        public async Task GivenAnIngestionShapedRequest_WhenARealHandlerSendsIt_ThenOnlyTestRunnerTelemetryIsExcludedFromTheHostRequests(string host, string events, bool attributedToRunner)
        {
            // Arrange
            OutboundRequestTripwire tripwire = OutboundRequestTripwire.Instance;
            tripwire.Reset();
            string[] eventNames = events.Split(';', StringSplitOptions.RemoveEmptyEntries);
            using var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                ConnectCallback = (_, _) => throw new InvalidOperationException("Synthetic: connections are blocked in this self-check."),
            };
            using var client = new HttpClient(handler);
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"https://{host}{OutboundRequest.TestPlatformTelemetryPath}"))
            {
                Content = TelemetryBatch(new MemoryStream(Gzip(eventNames))),
            };

            // Act
            await Assert.ThrowsAnyAsync<Exception>(() => client.SendAsync(request, TestContext.Current.CancellationToken));

            // Assert
            bool Sent(OutboundRequest r) => r.Host == host && r.TelemetryEventNames.SequenceEqual(eventNames);
            Assert.Equal(attributedToRunner, tripwire.TestPlatformTelemetryRequests.Any(Sent));
            Assert.Equal(!attributedToRunner, tripwire.HttpRequests.Any(Sent));
            tripwire.Reset();
        }

        [Fact]
        public async Task GivenATelemetryBatch_WhenTheTripwireReadsItsEventNames_ThenTheContentIsNotConsumed()
        {
            // Arrange
            string[] eventNames = RunnerEvents.Split(';');
            byte[] body = Gzip(eventNames);
            using var stream = new MemoryStream(body);
            using HttpContent content = TelemetryBatch(stream);
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"https://{IngestionHost}{OutboundRequest.TestPlatformTelemetryPath}")) { Content = content };

            // Act
            OutboundRequest described = OutboundRequestTripwire.Describe(request);

            // Assert
            Assert.Equal(eventNames, described.TelemetryEventNames);
            Assert.True(described.IsTestPlatformTelemetry);
            Assert.Equal(body, await content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        }

        [Fact]
        public void GivenANonSeekableTelemetryPayload_WhenTheTripwireDescribesIt_ThenTheRequestStaysAttributedToTheHost()
        {
            // Arrange
            string[] eventNames = RunnerEvents.Split(';');
            using var stream = new NonSeekableStream(Gzip(eventNames));
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"https://{IngestionHost}{OutboundRequest.TestPlatformTelemetryPath}"))
            {
                Content = TelemetryBatch(stream),
            };

            // Act
            OutboundRequest described = OutboundRequestTripwire.Describe(request);

            // Assert
            Assert.Empty(described.TelemetryEventNames);
            Assert.False(described.IsTestPlatformTelemetry);
            Assert.Equal(0, stream.BytesRead);
        }

        [Fact]
        public async Task GivenTheOutboundTripwire_WhenARealHandlerSendsARequest_ThenTheRequestIsRecorded()
        {
            // Arrange
            OutboundRequestTripwire tripwire = OutboundRequestTripwire.Instance;
            tripwire.Reset();
            using var handler = new SocketsHttpHandler
            {
                ConnectCallback = (_, _) => throw new InvalidOperationException("Synthetic: connections are blocked in this self-check."),
            };
            using var client = new HttpClient(handler);

            // Act
            await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(new Uri("https://tripwire.baseline.test/probe"), TestContext.Current.CancellationToken));

            // Assert
            Assert.Contains("GET tripwire.baseline.test/probe", tripwire.HttpRequests.Select(r => r.Request));
            tripwire.Reset();
        }

        [Fact]
        public void GivenAnEnvironmentScope_WhenVariablesAreSetAndRemoved_ThenRestoreReturnsTheExactSnapshot()
        {
            // Arrange
            string added = $"SecretsSelfCheck{Guid.NewGuid():N}__Added";
            var scope = new ProcessEnvironmentScope();
            string existingName = null;
            foreach (string name in scope.Snapshot.Keys)
            {
                existingName = name;
                break;
            }

            // Act
            scope.Set(added, "synthetic");
            scope.Unset(existingName);
            scope.RestoreAndVerify();

            // Assert
            Assert.Null(Environment.GetEnvironmentVariable(added));
            Assert.Equal(scope.Snapshot[existingName], Environment.GetEnvironmentVariable(existingName));
            Assert.Empty(ProcessEnvironmentScope.Differences(scope.Snapshot, ProcessEnvironmentScope.Capture()));
        }

        /// <summary>
        /// Builds a synthetic Application Insights envelope batch (gzip JSON lines) shaped like the test-platform telemetry flush.
        /// </summary>
        private static byte[] Gzip(string[] eventNames)
        {
            var lines = new StringBuilder();
            foreach (string name in eventNames)
            {
                lines.Append("{\"name\":\"AppEvents\",\"data\":{\"baseType\":\"EventData\",\"baseData\":{\"ver\":2,\"name\":\"").Append(name).Append("\"}}}\n");
            }

            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            {
                byte[] raw = Encoding.UTF8.GetBytes(lines.ToString());
                gzip.Write(raw, 0, raw.Length);
            }

            return compressed.ToArray();
        }

        private static StreamContent TelemetryBatch(Stream body)
        {
            var content = new StreamContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/x-json-stream");
            content.Headers.ContentEncoding.Add("gzip");
            return content;
        }

        private sealed class NonSeekableStream : MemoryStream
        {
            public NonSeekableStream(byte[] buffer)
                : base(buffer)
            {
            }

            public int BytesRead { get; private set; }

            public override bool CanSeek => false;

            public override int Read(byte[] buffer, int offset, int count)
            {
                int read = base.Read(buffer, offset, count);
                BytesRead += read;
                return read;
            }

            public override int Read(Span<byte> buffer)
            {
                int read = base.Read(buffer);
                BytesRead += read;
                return read;
            }
        }
    }
}
