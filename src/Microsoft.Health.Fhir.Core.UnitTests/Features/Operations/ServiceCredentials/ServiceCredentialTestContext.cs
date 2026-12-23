// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.IO;
using System.Net.Http;
using Microsoft.Health.Fhir.Core.Features.Operations;
using NSubstitute;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// Shared fixtures for the Azure Local service credential tests: a synthetic projected service-account token file in a
    /// per-test temporary directory, a substituted token endpoint, and an in-memory log capture.
    /// Values are synthetic (<c>BASELINE-SENTINEL-*</c>); hosts use the reserved <c>.test</c> domain.
    /// </summary>
    internal sealed class ServiceCredentialTestContext : IDisposable
    {
        public const string ClientId = "fhir-server-workload-unit";
        public const string TokenEndpointHost = "keycloak.unit.test";
        public const string TokenEndpoint = "https://keycloak.unit.test/realms/fhir/protocol/openid-connect/token";

        private readonly string _directory;

        public ServiceCredentialTestContext()
        {
            _directory = Path.Combine(Path.GetTempPath(), "fhir-sa-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            TokenFilePath = Path.Combine(_directory, "sa-token");
            ServiceAccountToken = NewSentinel("SA_TOKEN");
            File.WriteAllText(TokenFilePath, ServiceAccountToken);

            HttpClientFactory = Substitute.For<IHttpClientFactory>();
            HttpClientFactory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(Endpoint, disposeHandler: false));
        }

        public string TokenFilePath { get; }

        public string ServiceAccountToken { get; private set; }

        public SubstitutedTokenEndpoint Endpoint { get; } = new SubstitutedTokenEndpoint();

        public IHttpClientFactory HttpClientFactory { get; }

        public CapturingLogger<KeycloakServiceAccountTokenCredential> Logger { get; } = new CapturingLogger<KeycloakServiceAccountTokenCredential>();

        public ServiceIdentityOptions Options => ServiceIdentityOptions.Create(TokenFilePath, ClientId, TokenEndpoint);

        public static string NewSentinel(string name) => $"BASELINE-SENTINEL-{name}-{Guid.NewGuid():N}";

        public KeycloakServiceAccountTokenCredential CreateCredential(TimeProvider timeProvider = null)
        {
            return new KeycloakServiceAccountTokenCredential(Options, HttpClientFactory, Logger, timeProvider ?? TimeProvider.System);
        }

        public void RotateServiceAccountToken(string content)
        {
            ServiceAccountToken = content;
            File.WriteAllText(TokenFilePath, content);
        }

        public static string SuccessBody(string accessToken, object expiresIn, string tokenType = "Bearer")
        {
            string expires = expiresIn is string s ? $"\"{s}\"" : Convert.ToString(expiresIn, System.Globalization.CultureInfo.InvariantCulture);
            return $"{{\"access_token\":\"{accessToken}\",\"token_type\":\"{tokenType}\",\"expires_in\":{expires},\"scope\":\"fhir-downstream\"}}";
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // Best effort: the directory is under the temporary path.
            }
        }
    }
}
