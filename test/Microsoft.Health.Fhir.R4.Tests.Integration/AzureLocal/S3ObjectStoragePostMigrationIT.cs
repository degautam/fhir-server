// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Microsoft.ApplicationInsights.AspNetCore.Extensions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Azure.IntegrationDataStore;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Export;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.ExportDestinationClient;
using Microsoft.Health.Fhir.Core.Features.Operations.Export.Models;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Exactly one test per frozen TC-S3 case. Only external boundaries are substituted;
    /// production R4 composition, option binding, provider selection and AWS signing run unchanged.
    /// These tests do not establish live SeaweedFS, TLS or Kubernetes compatibility.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    [Collection(SecretsConfigurationCollection.Name)]
    public sealed class S3ObjectStoragePostMigrationIT : SecretsConfigurationTestBase
    {
        private const string Overlays = "configuration/s3.overlays.json";
        private readonly AzureLocalTestData.SentinelValues _sentinels = new();
        private readonly JsonObject _expected = AzureLocalTestData.Load("expectations/s3/storage-contract.expected.json");

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task TcS3001_AzureTwin()
        {
            // Arrange / Act: both frozen registration rows, without replacing any of the four services.
            _sentinels.RegisterKind("RANDOM_BASE64", _ => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
            Composer.PreserveStorageRegistrations = true;
            foreach (string row in new[] { "azure-uri", "azure-connection-string" })
            {
                string[] args = AzureLocalTestData.ApplyOverlay(Environment, Overlays, row, _sentinels);
                using IWebHost host = Composer.CreateBuilder(args).ConfigureTestServices(SubstituteAzureTelemetry).Build();
                using IServiceScope scope = host.Services.CreateScope();
                IServiceProvider services = scope.ServiceProvider;

                // Assert: production selection, not a test registration.
                Assert.Equal("AzureExportDestinationClient", services.GetRequiredService<IExportDestinationClient>().GetType().Name);
                Assert.Equal("AzureBlobIntegrationDataStoreClient", services.GetRequiredService<IIntegrationDataStoreClient>().GetType().Name);
                Assert.Equal(row == "azure-uri" ? "AzureAccessTokenClientInitializer" : "AzureConnectionStringClientInitializer", services.GetRequiredService<IExportClientInitializer<BlobServiceClient>>().GetType().Name);
                Assert.Equal(row == "azure-uri" ? "AzureAccessTokenClientInitializerV2" : "AzureConnectionStringClientInitializerV2", services.GetRequiredService<IIntegrationDataStoreClientInitializer>().GetType().Name);
                Assert.Null(services.GetService<S3ObjectStore>());
                AssertNoOutboundRequests();
            }

            // Additional operation proof: production Azure writer/reader with substituted transport.
            Composer.PreserveStorageRegistrations = false;
            using var blob = new SubstitutedBlobService();
            Composer.ExportClientInitializer.GetAuthorizedClient().Returns(blob.CreateServiceClient());
            Composer.ExportClientInitializer.GetAuthorizedClient(Arg.Any<ExportJobConfiguration>()).Returns(blob.CreateServiceClient());
            Composer.IntegrationClientInitializer.GetAuthorizedBlobClientAsync(Arg.Any<Uri>()).Returns(c => blob.CreateBlobClient(c.Arg<Uri>()));
            string[] operationArgs = AzureLocalTestData.ApplyOverlay(Environment, Overlays, "azure-uri", _sentinels);
            using IWebHost operationHost = Composer.CreateBuilder(operationArgs).ConfigureTestServices(SubstituteAzureTelemetry).Build();
            using IServiceScope operationScope = operationHost.Services.CreateScope();
            IExportDestinationClient writer = operationScope.ServiceProvider.GetRequiredService<IExportDestinationClient>();
            await writer.ConnectAsync(Ct, "exportbaseline");
            writer.WriteFilePart("Patient-1.ndjson", Lines()[0]);
            Uri uri = writer.CommitFile("Patient-1.ndjson");
            byte[] expected = Encoding.UTF8.GetBytes(Lines()[0] + System.Environment.NewLine);
            Assert.Equal(expected, blob.Get("exportbaseline", "Patient-1.ndjson"));
            IIntegrationDataStoreClient reader = operationScope.ServiceProvider.GetRequiredService<IIntegrationDataStoreClient>();
            using Stream stream = reader.DownloadResource(uri, 0, Ct);
            Assert.Equal(expected, await Read(stream));
            Assert.NotEmpty(blob.Requests);
            Assert.Empty(blob.Violations);
            Assert.Empty(OutboundRequestTripwire.Instance.HttpRequests);
        }

        [Fact]
        public async Task TcS3002_Export()
        {
            // Arrange
            using var context = Local(false);
            IExportDestinationClient client = context.Export;
            string[] lines = Lines();
            JsonObject input = AzureLocalTestData.Load("inputs/storage/export-lines.json");
            string file = input["fileName"].GetValue<string>();

            // Act
            await client.ConnectAsync(Ct, input["containerId"].GetValue<string>());
            foreach (string line in lines)
            {
                client.WriteFilePart(file, line);
            }

            IDictionary<string, Uri> result = client.Commit();

            // Assert
            Assert.Equal(_expected["export"]["commitUri"].GetValue<string>(), Assert.Single(result).Value.AbsoluteUri);
            byte[] bytes = Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + System.Environment.NewLine)));
            Assert.Equal(bytes, context.Store.Get(_expected["export"]["expectedObjectKey"].GetValue<string>()));
            Assert.Equal(_expected["export"]["lineCount"].GetValue<int>(), lines.Length);
            Assert.Single(context.Store.Keys);
            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3003_Multipart()
        {
            // Arrange
            using var context = Local(false);
            long minimum = AzureLocalTestData.Load(SubstitutedS3Store.SeedFile)["generators"]["export-12MiB"]["lengthBytes"].GetValue<long>();
            using var written = new MemoryStream();
            await context.Export.ConnectAsync(Ct, "exportlarge");

            // Act
            for (int n = 0; written.Length < minimum; n++)
            {
                string line = "{\"resourceType\":\"Observation\",\"id\":\"obs-" + n.ToString("D8", CultureInfo.InvariantCulture) + "\",\"status\":\"final\"}";
                context.Export.WriteFilePart("Observation-1.ndjson", line);
                written.Write(Encoding.UTF8.GetBytes(line + System.Environment.NewLine));
            }

            Uri uri = context.Export.CommitFile("Observation-1.ndjson");

            // Assert
            Assert.Equal(context.Uri("exportlarge/Observation-1.ndjson"), uri);
            byte[] actual = context.Store.Get("exportlarge/Observation-1.ndjson");
            Assert.Equal(written.Length, actual.LongLength);
            Assert.Equal(SHA256.HashData(written.ToArray()), SHA256.HashData(actual));
            Assert.Contains(context.Store.Requests, r => r.Query.Contains("uploadId=", StringComparison.Ordinal));
            Assert.Equal(0, context.Store.PendingMultipartUploads);
            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3004_ExportKey()
        {
            // Arrange
            using var context = Local(false);
            const string file = "Patient ü+#1.ndjson";
            await context.Export.ConnectAsync(Ct, "exportbaseline");

            // Act
            context.Export.WriteFilePart(file, Lines()[0]);
            Uri uri = Assert.Single(context.Export.Commit()).Value;

            // Assert
            Assert.Equal("/" + context.Store.Bucket + "/exportbaseline/" + file, Uri.UnescapeDataString(uri.AbsolutePath));
            Assert.Equal("exportbaseline/" + file, Assert.Single(context.Store.Keys));
            Assert.Equal(Encoding.UTF8.GetBytes(Lines()[0] + System.Environment.NewLine), context.Store.Get("exportbaseline/" + file));
            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3005_AccessDenied()
        {
            // Arrange
            using var context = Local(false);
            context.Store.FailureBehavior = "put-access-denied";
            await context.Export.ConnectAsync(Ct, "exportfail");

            // Act
            Exception error = Record.Exception(() =>
            {
                context.Export.WriteFilePart("Patient-1.ndjson", Lines()[0]);
                context.Export.Commit();
            });

            // Assert
            AssertError(error, _expected["export"]["accessDenied"]);
            Assert.Empty(context.Store.Keys);
            context.AssertLocal(error);
        }

        [Fact]
        public async Task TcS3006_Unreachable()
        {
            // Arrange
            using var context = Local(false);
            context.Store.FailureBehavior = "endpoint-unreachable";

            // Act / Assert
            Exception error = await Record.ExceptionAsync(() => context.Export.ConnectAsync(Ct, "exportbaseline"));
            AssertError(error, _expected["export"]["unreachable"]);
            context.AssertLocal(error);
            context.Store.FailureBehavior = null;
            Exception disconnected = Record.Exception(() => context.Export.WriteFilePart("Patient-1.ndjson", Lines()[0]));
            AssertError(disconnected, _expected["export"]["notConnected"]);
            Assert.Empty(context.Store.Keys);
            context.AssertLocal(disconnected);
        }

        [Fact]
        public async Task TcS3007_Properties()
        {
            // Arrange
            using var context = Local(true);
            byte[] bytes = File.ReadAllBytes(AzureLocalTestData.PathOf("seed-data/import/patients.ndjson"));

            // Act
            Dictionary<string, object> properties = await context.Import.GetPropertiesAsync(context.Uri("import/patients.ndjson"), Ct);

            // Assert
            AssertProperties(properties, bytes);
            Assert.Equal("HEAD", Assert.Single(context.Store.Requests).Method);
            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3008_Download()
        {
            // Arrange
            using var context = Local(true);
            byte[] bytes = File.ReadAllBytes(AzureLocalTestData.PathOf("seed-data/import/patients.ndjson"));

            // Act
            using Stream stream = context.Import.DownloadResource(context.Uri("import/patients.ndjson"), 0, Ct);
            byte[] actual = await Read(stream);

            // Assert
            Assert.Equal(bytes, actual);
            AssertRanges(context, "import/patients.ndjson", 0, bytes.Length);
            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3009_Ranges()
        {
            // Arrange
            using var context = Local(true);
            byte[] patients = File.ReadAllBytes(AzureLocalTestData.PathOf("seed-data/import/patients.ndjson"));
            int offset = Array.IndexOf(patients, (byte)'\n') + 1;
            foreach (var row in new[] { (Key: "import/patients.ndjson", Offset: offset, Bytes: patients), (Key: "import/large-20MiB.ndjson", Offset: 0, Bytes: context.Store.Generate("large-20MiB")) })
            {
                // Act
                using Stream stream = context.Import.DownloadResource(context.Uri(row.Key), row.Offset, Ct);
                byte[] actual = await Read(stream);

                // Assert
                Assert.Equal(row.Bytes.Length - row.Offset, actual.Length);
                Assert.Equal(SHA256.HashData(row.Bytes.AsSpan(row.Offset)), SHA256.HashData(actual));
                AssertRanges(context, row.Key, row.Offset, row.Bytes.Length);
            }

            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3010_Empty()
        {
            // Arrange
            using var context = Local(true);
            Uri uri = context.Uri("import/empty.ndjson");

            // Act
            Dictionary<string, object> properties = await context.Import.GetPropertiesAsync(uri, Ct);
            using Stream stream = context.Import.DownloadResource(uri, 0, Ct);

            // Assert
            AssertProperties(properties, Array.Empty<byte>());
            Assert.Equal(_expected["import"]["properties"]["import/empty.ndjson"]["ETag"].GetValue<string>(), properties["ETag"]);
            Assert.Equal(0, stream.Read(new byte[1], 0, 1));
            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3011_ImportKey()
        {
            // Arrange
            using var context = Local(true);
            const string key = "import/patients ü 2026+#1.ndjson";
            byte[] bytes = File.ReadAllBytes(AzureLocalTestData.PathOf("seed-data/import/patients.ndjson"));
            Uri uri = context.Uri(key);

            // Act
            Dictionary<string, object> properties = await context.Import.GetPropertiesAsync(uri, Ct);
            using Stream stream = context.Import.DownloadResource(uri, 0, Ct);
            byte[] actual = await Read(stream);

            // Assert
            AssertProperties(properties, bytes);
            Assert.Equal(bytes, actual);
            Assert.All(context.Store.Requests, r => Assert.Equal(key, r.Key));
            Assert.DoesNotContain(context.Store.Requests, r => r.Key.Contains('%', StringComparison.Ordinal));
            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3012_MissingForeign()
        {
            // Arrange
            using var context = Local(true);
            context.Store.FailureBehavior = "object-missing";

            // Act / Assert
            Exception missing = await Record.ExceptionAsync(() => context.Import.GetPropertiesAsync(context.Uri("import/missing.ndjson"), Ct));
            AssertError(missing, _expected["import"]["missing"]);
            Assert.Single(context.Store.Requests);
            Uri foreign = new(AzureLocalTestData.Load(Overlays)["overlays"]["local-s3-with-azure-storage"]["environment"]["set"]["FhirServer__Operations__Export__StorageAccountUri"].GetValue<string>() + "/fhir/import/patients.ndjson");
            Exception error = await Record.ExceptionAsync(() => context.Import.GetPropertiesAsync(foreign, Ct));
            AssertError(error, _expected["import"]["foreignHost"]);
            Assert.Single(context.Store.Requests);
            context.AssertLocal(error);
        }

        [Fact]
        public async Task TcS3013_Anonymization()
        {
            // Arrange
            using var context = Local(true);
            byte[] bytes = File.ReadAllBytes(AzureLocalTestData.PathOf("inputs/storage/anonymization-config.json"));
            foreach (string etag in new[] { null, SubstitutedS3Store.ETagOf(bytes) })
            {
                using var target = new MemoryStream();

                // Act
                await context.Artifact.FetchAsync(Config(_expected["anonymization"]["configName"].GetValue<string>(), etag), target, Ct);

                // Assert
                Assert.Equal(bytes, target.ToArray());
                Assert.Equal(etag, context.Store.Requests.Last(r => r.Method == "GET").IfMatch);
            }

            context.AssertLocal();
        }

        [Fact]
        public async Task TcS3014_ETag()
        {
            // Arrange
            using var context = Local(true);
            using var target = new MemoryStream();
            context.Store.FailureBehavior = "precondition-failed";

            // Act
            Exception error = await Record.ExceptionAsync(() => context.Artifact.FetchAsync(Config("anonymization-config.json", "\"00000000000000000000000000000000\""), target, Ct));

            // Assert
            AssertError(error, _expected["anonymization"]["etagMismatch"]);
            Assert.Equal(0, target.Length);
            context.AssertLocal(error);
        }

        [Fact]
        public async Task TcS3015_ConfigErrors()
        {
            // Arrange
            using var context = Local(true);
            foreach (var row in new[] { (Name: "missing-config.json", Expected: "notFound"), (Name: "too-large.json", Expected: "tooLarge") })
            {
                using var target = new MemoryStream();

                // Act
                Exception error = await Record.ExceptionAsync(() => context.Artifact.FetchAsync(Config(row.Name, null), target, Ct));

                // Assert
                AssertError(error, _expected["anonymization"][row.Expected]);
                Assert.Equal(0, target.Length);
                Assert.DoesNotContain(context.Store.Requests, r => r.Method == "GET" && r.Key == "anonymization/" + row.Name);
                context.AssertLocal(error);
            }
        }

        [Fact]
        public void TcS3016_MissingSettings()
        {
            // Arrange / Act / Assert: each row independently composes the real Startup.
            foreach (string row in new[] { "local-s3-missing-secret", "local-s3-missing-container" })
            {
                AssertStartupFailure(row);
            }
        }

        [Fact]
        public void TcS3017_Ambiguous()
        {
            // Arrange / Act / Assert
            AssertStartupFailure("local-s3-with-azure-storage");
        }

        [Fact]
        public async Task TcS3018_ErrorFile()
        {
            // Arrange
            using var context = Local(false);
            string[] blocks = new[] { "0001", "0002", "0003" }.Select(s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))).ToArray();

            // Act
            Uri uri = await context.Import.PrepareResourceAsync("importerrors", "err-1.ndjson", Ct);
            for (int i = 0; i < 2; i++)
            {
                using var block = new MemoryStream(Encoding.UTF8.GetBytes(i == 0 ? "A\n" : "B\n"));
                await context.Import.UploadBlockAsync(uri, block, blocks[i], Ct);
            }

            await context.Import.CommitAsync(uri, blocks.Take(2).ToArray(), Ct);

            // Assert / Act / Assert: intermediate and final states, paging, lease pairing.
            Assert.Equal(context.Uri("importerrors/err-1.ndjson"), uri);
            Assert.Equal(Encoding.UTF8.GetBytes("A\nB\n"), context.Store.Get("importerrors/err-1.ndjson"));
            using var third = new MemoryStream(Encoding.UTF8.GetBytes("C\n"));
            await context.Import.UploadBlockAsync(uri, third, blocks[2], Ct);
            await context.Import.AppendCommitAsync(uri, new[] { blocks[2] }, Ct);
            Assert.Equal(Encoding.UTF8.GetBytes("A\nB\nC\n"), context.Store.Get("importerrors/err-1.ndjson"));
            string lease = await context.Import.TryAcquireLeaseAsync(uri, null, Ct);
            Assert.False(string.IsNullOrEmpty(lease));
            await context.Import.TryReleaseLeaseAsync(uri, lease, Ct);
            Assert.Equal("importerrors/err-1.ndjson", Assert.Single(context.Store.Keys));
            Assert.Contains(context.Store.Requests, r => r.Query.Contains("continuation-token=", StringComparison.Ordinal));
            context.AssertLocal();
        }

        private static string[] Lines() => AzureLocalTestData.ReadStrings(AzureLocalTestData.Load("inputs/storage/export-lines.json")["lines"]).ToArray();

        private static void SubstituteAzureTelemetry(IServiceCollection services)
        {
            // Same approved external telemetry boundaries as TC-MI-001; never contact IMDS for AI enrichment.
            services.AddSingleton(Substitute.For<ITelemetryChannel>());
            services.AddSingleton(Substitute.For<IApplicationIdProvider>());
            services.PostConfigure<ApplicationInsightsServiceOptions>(options =>
            {
                options.EnableQuickPulseMetricStream = false;
                options.EnableAzureInstanceMetadataTelemetryModule = false;
            });
        }

        private static async Task<byte[]> Read(Stream stream)
        {
            using var target = new MemoryStream();
            await stream.CopyToAsync(target, Ct);
            return target.ToArray();
        }

        private static ExportJobRecord Config(string location, string etag) => new(new Uri("https://fhir.baseline.test/$export"), ExportJobType.All, "ndjson", null, null, "hash", 64, anonymizationConfigurationLocation: location, anonymizationConfigurationFileETag: etag);

        private void AssertProperties(Dictionary<string, object> properties, byte[] bytes)
        {
            Assert.Equal(AzureLocalTestData.ReadStrings(_expected["import"]["propertyKeys"]).OrderBy(k => k), properties.Keys.OrderBy(k => k));
            Assert.Equal(_expected["import"]["lengthType"].GetValue<string>(), properties["Length"].GetType().FullName);
            Assert.Equal(_expected["import"]["etagType"].GetValue<string>(), properties["ETag"].GetType().FullName);
            Assert.Equal(bytes.LongLength, properties["Length"]);
            Assert.Equal(SubstitutedS3Store.ETagOf(bytes), properties["ETag"]);
        }

        private void AssertRanges(LocalContext context, string key, long offset, long length)
        {
            long next = offset;
            var requests = context.Store.Requests.Where(r => r.Key == key && r.Method == "GET").ToArray();
            Assert.NotEmpty(requests);
            foreach (SubstitutedS3Store.S3Request request in requests)
            {
                RangeItemHeaderValue range = Assert.Single(RangeHeaderValue.Parse(request.Range).Ranges);
                Assert.Equal(next, range.From);
                Assert.InRange(range.To.Value - range.From.Value + 1, 1, _expected["import"]["rangedRead"]["maxRangeLengthBytes"].GetValue<long>());
                next = Math.Min(range.To.Value + 1, length);
            }

            Assert.Equal(length, next);
        }

        private static void AssertError(Exception error, JsonNode expected)
        {
            Assert.NotNull(error);
            Assert.Equal(expected["exceptionType"].GetValue<string>(), error.GetType().FullName);
            if (expected["message"] != null)
            {
                Assert.Equal(expected["message"].GetValue<string>(), error.Message);
            }

            if (expected["statusCode"] != null || expected["statusCodeAnyOf"] != null)
            {
                int status = (int)(HttpStatusCode)error.GetType().GetProperty("StatusCode").GetValue(error);
                if (expected["statusCode"] != null)
                {
                    Assert.Equal(expected["statusCode"].GetValue<int>(), status);
                }
                else
                {
                    Assert.Contains(status, expected["statusCodeAnyOf"].AsArray().Select(n => n.GetValue<int>()));
                }
            }
        }

        private void AssertStartupFailure(string row)
        {
            using var recorder = new CredentialConstructionRecorder();
            Composer.PreserveStorageRegistrations = true;
            string[] args = AzureLocalTestData.ApplyOverlay(Environment, Overlays, row, _sentinels);
            Exception error = Record.Exception(() => { using IWebHost host = Composer.CreateBuilder(args).ConfigureTestServices(recorder.Wrap).Build(); });
            JsonNode expected = _expected["startupFailures"][row];
            AssertError(error, expected);
            foreach (string key in new[] { "messageMustContain", "messageMustContainAll" })
            {
                foreach (string text in AzureLocalTestData.ReadStrings(expected[key]))
                {
                    Assert.Contains(text, error.Message, StringComparison.Ordinal);
                }
            }

            if (expected["messageMustContainAnyOf"] != null)
            {
                Assert.Contains(AzureLocalTestData.ReadStrings(expected["messageMustContainAnyOf"]), text => error.Message.Contains(text, StringComparison.Ordinal));
            }

            foreach (string text in AzureLocalTestData.ReadStrings(expected["messageMustNotContain"]))
            {
                Assert.DoesNotContain(text, error.Message, StringComparison.Ordinal);
            }

            Assert.Empty(recorder.AzureIdentityCredentials);
            Assert.Empty(recorder.AzureIdentityEvents);
            AssertNoOutboundRequests();
            AssertNoVaultOrCredential();
            AssertNoDisclosure(error, _sentinels.All.ToArray());
        }

        private LocalContext Local(bool seeded) => new(this, seeded);

        private sealed class LocalContext : IDisposable
        {
            private readonly S3ObjectStoragePostMigrationIT _owner;
            private readonly CredentialConstructionRecorder _recorder = new();
            private readonly IWebHost _host;
            private readonly IServiceScope _scope;

            public LocalContext(S3ObjectStoragePostMigrationIT owner, bool seeded)
            {
                _owner = owner;
                Store = new SubstitutedS3Store(seeded);
                owner.Composer.PreserveStorageRegistrations = true;
                string[] args = AzureLocalTestData.ApplyOverlay(owner.Environment, Overlays, "local-s3", owner._sentinels);
                _host = owner.Composer.CreateBuilder(args).ConfigureTestServices(services =>
                {
                    services.AddSingleton(Store.Factory);
                    _recorder.Wrap(services);
                }).Build();
                _scope = _host.Services.CreateScope();
                Export = _scope.ServiceProvider.GetRequiredService<IExportDestinationClient>();
                Import = _scope.ServiceProvider.GetRequiredService<IIntegrationDataStoreClient>();
                Artifact = _scope.ServiceProvider.GetRequiredService<IArtifactProvider>();
                Assert.IsType<S3ExportDestinationClient>(Export);
                Assert.IsType<S3IntegrationDataStoreClient>(Import);
                Assert.IsType<S3AnonymizationConfigurationArtifactProvider>(Artifact);
                Assert.Null(_scope.ServiceProvider.GetService<IExportClientInitializer<BlobServiceClient>>());
                Assert.Null(_scope.ServiceProvider.GetService<IIntegrationDataStoreClientInitializer>());
                S3ObjectStorageOptions options = _scope.ServiceProvider.GetRequiredService<S3ObjectStorageOptions>();
                Assert.Equal(Store.Bucket, options.BucketName);
            }

            public SubstitutedS3Store Store { get; }

            public IExportDestinationClient Export { get; }

            public IIntegrationDataStoreClient Import { get; }

            public IArtifactProvider Artifact { get; }

            public Uri Uri(string key)
            {
                string endpoint = _host.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["CONNECTION_STORAGE_ENDPOINT"];
                return new Uri(endpoint + "/" + Store.Bucket + "/" + string.Join("/", key.Split('/').Select(System.Uri.EscapeDataString)));
            }

            public void AssertLocal(Exception error = null)
            {
                Assert.Empty(Store.Violations);
                Assert.All(Store.Requests, request =>
                {
                    Assert.Equal(SubstitutedS3Store.AllowedAuthority, request.Authority);
                    Assert.StartsWith("AWS4-HMAC-SHA256 Credential=" + _owner._sentinels.Get("S3_ACCESS_KEY_ID") + "/", request.Authorization, StringComparison.Ordinal);
                    Assert.DoesNotContain(_owner._sentinels.Get("S3_SECRET_ACCESS_KEY"), request.Uri.AbsoluteUri, StringComparison.Ordinal);
                    Assert.All(request.HeaderValues, value => Assert.DoesNotContain(_owner._sentinels.Get("S3_SECRET_ACCESS_KEY"), value, StringComparison.Ordinal));
                });
                Assert.Empty(_recorder.AzureIdentityCredentials);
                Assert.Empty(_recorder.AzureIdentityEvents);
                _owner.AssertNoOutboundRequests();
                _owner.AssertNoVaultOrCredential();
                _owner.AssertNoDisclosure(error, _owner._sentinels.All.ToArray());
            }

            public void Dispose()
            {
                _scope.Dispose();
                _host.Dispose();
                Store.Dispose();
                _recorder.Dispose();
            }
        }
    }
}
