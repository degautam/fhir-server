// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Exceptions;
using Microsoft.Health.Fhir.Core.Features.Security;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Security
{
    /// <summary>
    /// OIDC discovery for an issuer that is not Microsoft Entra ID (a Keycloak realm on Azure Local): endpoints come from the
    /// realm's discovery document, and a failed discovery never falls back to the Entra ID URL pattern (TC-KC-013).
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.Security)]
    [Trait(Traits.Category, Categories.KeycloakAuthentication)]
    public class OidcDiscoveryServiceNonEntraAuthorityTests
    {
        private const string KeycloakHost = "keycloak.unit.test";
        private const string KeycloakAuthority = "https://" + KeycloakHost + "/realms/fhir";

        [Fact]
        public async Task GivenAKeycloakRealm_WhenDiscoverySucceeds_ThenTheRealmEndpointsAreReturned()
        {
            var handler = new RecordingHandler(_ => Json(
                $@"{{
                    ""issuer"": ""{KeycloakAuthority}"",
                    ""authorization_endpoint"": ""{KeycloakAuthority}/protocol/openid-connect/auth"",
                    ""token_endpoint"": ""{KeycloakAuthority}/protocol/openid-connect/token"",
                    ""jwks_uri"": ""{KeycloakAuthority}/protocol/openid-connect/certs""
                }}"));
            OidcDiscoveryService service = CreateService(handler, out _);

            var (authEndpoint, tokenEndpoint, issuer, jwksUri) = await service.ResolveEndpointsAsync(KeycloakAuthority + "/");

            Assert.Equal(KeycloakAuthority + "/protocol/openid-connect/auth", authEndpoint.ToString());
            Assert.Equal(KeycloakAuthority + "/protocol/openid-connect/token", tokenEndpoint.ToString());
            Assert.Equal(KeycloakAuthority, issuer);
            Assert.Equal(KeycloakAuthority + "/protocol/openid-connect/certs", jwksUri);
            Assert.Equal(new[] { KeycloakAuthority + "/.well-known/openid-configuration" }, handler.Requests);
        }

        [Theory]
        [InlineData(HttpStatusCode.NotFound, null)]
        [InlineData(HttpStatusCode.Unauthorized, null)]
        [InlineData(HttpStatusCode.OK, "{}")]
        [InlineData(HttpStatusCode.OK, "{\"issuer\": \"" + KeycloakAuthority + "\", \"jwks_uri\": \"" + KeycloakAuthority + "/protocol/openid-connect/certs\"}")]
        [InlineData(HttpStatusCode.OK, "not json")]
        public async Task GivenAKeycloakRealm_WhenDiscoveryFails_ThenNoEntraFallbackIsReturnedAndTheAuthorityIsNotLogged(HttpStatusCode status, string body)
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(status)
            {
                Content = new StringContent(body ?? "unavailable", Encoding.UTF8, "application/json"),
            });
            OidcDiscoveryService service = CreateService(handler, out RecordingLogger logger);

            await Assert.ThrowsAsync<OpenIdConfigurationException>(() => service.ResolveEndpointsAsync(KeycloakAuthority));

            Assert.All(handler.Requests, r => Assert.StartsWith("https://" + KeycloakHost + "/", r, StringComparison.Ordinal));
            Assert.Contains(logger.Messages, m => m.Contains("FhirServer:Security:Authentication:Authority", StringComparison.Ordinal));
            Assert.DoesNotContain(logger.Messages, m => m.Contains(KeycloakHost, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(logger.Messages, m => m.Contains("Falling back", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task GivenAKeycloakRealm_WhenTheIssuerIsUnreachable_ThenRetriesAreLoggedWithoutTheEndpointAndNoEntraFallbackIsReturned()
        {
            // A transport failure is retried by the existing policy (3 retries with back-off), then reported with no fallback.
            var handler = new RecordingHandler(_ => throw new HttpRequestException("synthetic refusal by " + KeycloakHost));
            OidcDiscoveryService service = CreateService(handler, out RecordingLogger logger);

            OpenIdConfigurationException exception = await Assert.ThrowsAsync<OpenIdConfigurationException>(() => service.ResolveEndpointsAsync(KeycloakAuthority));

            Assert.Equal(4, handler.Requests.Count);
            Assert.DoesNotContain("oauth2", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(KeycloakHost, exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(3, logger.Messages.FindAll(m => m.StartsWith("OIDC discovery retry", StringComparison.Ordinal)).Count);
            Assert.DoesNotContain(logger.Messages, m => m.Contains(KeycloakHost, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(logger.Messages, m => m.Contains("synthetic refusal", StringComparison.Ordinal));
        }

        [Fact]
        public async Task GivenAKeycloakRealm_WhenDiscoveryFailsAndThenRecovers_ThenTheFailureIsNotCached()
        {
            int calls = 0;
            var handler = new RecordingHandler(_ => ++calls == 1
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : Json($@"{{""authorization_endpoint"": ""{KeycloakAuthority}/protocol/openid-connect/auth"", ""token_endpoint"": ""{KeycloakAuthority}/protocol/openid-connect/token""}}"));
            OidcDiscoveryService service = CreateService(handler, out _);

            await Assert.ThrowsAsync<OpenIdConfigurationException>(() => service.ResolveEndpointsAsync(KeycloakAuthority));
            var (authEndpoint, _, _, _) = await service.ResolveEndpointsAsync(KeycloakAuthority);

            Assert.Equal(KeycloakAuthority + "/protocol/openid-connect/auth", authEndpoint.ToString());
            Assert.Equal(2, handler.Requests.Count);
        }

        [Theory]
        [InlineData("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001")]
        [InlineData("https://entra.baseline.test/00000000-0000-0000-0000-0000000000a1/v2.0")]
        public async Task GivenAnEntraIdAuthority_WhenDiscoveryFails_ThenTheEntraFallbackIsKept(string authority)
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
            OidcDiscoveryService service = CreateService(handler, out _);

            var (authEndpoint, tokenEndpoint, issuer, jwksUri) = await service.ResolveEndpointsAsync(authority);

            Assert.Equal(authority + "/oauth2/v2.0/authorize", authEndpoint.ToString());
            Assert.Equal(authority + "/oauth2/v2.0/token", tokenEndpoint.ToString());
            Assert.Equal(authority + "/v2.0", issuer);
            Assert.Equal(authority + "/discovery/v2.0/keys", jwksUri);
        }

        [Fact]
        public async Task GivenAKeycloakRealmWithAMetadataAddress_WhenResolved_ThenTheDocumentIsReadThereAndEndpointsAreAdvertisedUnderTheAuthority()
        {
            // Users reach Keycloak at its public address (the issuer); the server reads discovery in the cluster. Keycloak
            // reports back-channel endpoints at the address the request came to, so they are mapped back to the authority.
            const string InternalRealm = "https://keycloak.platform.svc.cluster.local:8443/realms/fhir";
            var handler = new RecordingHandler(_ => Json(
                $@"{{
                    ""issuer"": ""{KeycloakAuthority}"",
                    ""authorization_endpoint"": ""{KeycloakAuthority}/protocol/openid-connect/auth"",
                    ""token_endpoint"": ""{InternalRealm}/protocol/openid-connect/token"",
                    ""jwks_uri"": ""{InternalRealm}/protocol/openid-connect/certs""
                }}"));
            var authentication = new AuthenticationConfiguration { Authority = KeycloakAuthority + "/", MetadataAddress = InternalRealm + "/.well-known/openid-configuration" };
            OidcDiscoveryService service = CreateService(handler, out _, authentication);

            var (authEndpoint, tokenEndpoint, issuer, jwksUri) = await service.ResolveEndpointsAsync(KeycloakAuthority);

            Assert.Equal(new[] { InternalRealm + "/.well-known/openid-configuration" }, handler.Requests);
            Assert.Equal(KeycloakAuthority + "/protocol/openid-connect/auth", authEndpoint.ToString());
            Assert.Equal(KeycloakAuthority + "/protocol/openid-connect/token", tokenEndpoint.ToString());
            Assert.Equal(KeycloakAuthority, issuer);
            Assert.Equal(KeycloakAuthority + "/protocol/openid-connect/certs", jwksUri);
        }

        [Fact]
        public async Task GivenAMetadataAddress_WhenAnotherAuthorityIsResolved_ThenItsOwnDiscoveryDocumentIsRead()
        {
            const string OtherAuthority = "https://smart.unit.test/realms/apps";
            var handler = new RecordingHandler(_ => Json(
                $@"{{""authorization_endpoint"": ""{OtherAuthority}/auth"", ""token_endpoint"": ""{OtherAuthority}/token""}}"));
            var authentication = new AuthenticationConfiguration { Authority = KeycloakAuthority, MetadataAddress = "https://internal.unit.test/realms/fhir/.well-known/openid-configuration" };
            OidcDiscoveryService service = CreateService(handler, out _, authentication);

            var (authEndpoint, _, _, _) = await service.ResolveEndpointsAsync(OtherAuthority);

            Assert.Equal(new[] { OtherAuthority + "/.well-known/openid-configuration" }, handler.Requests);
            Assert.Equal(OtherAuthority + "/auth", authEndpoint.ToString());
        }

        private static OidcDiscoveryService CreateService(HttpMessageHandler handler, out RecordingLogger logger, AuthenticationConfiguration authentication = null)
        {
            var httpClientFactory = Substitute.For<IHttpClientFactory>();
            httpClientFactory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler, disposeHandler: false));
            logger = new RecordingLogger();
            return new OidcDiscoveryService(httpClientFactory, logger, TimeSpan.FromHours(24), authentication);
        }

        private static HttpResponseMessage Json(string json)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }

        private sealed class RecordingHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

            public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            {
                _respond = respond;
            }

            public List<string> Requests { get; } = new();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request.RequestUri.ToString());
                return Task.FromResult(_respond(request));
            }
        }

        private sealed class RecordingLogger : ILogger<OidcDiscoveryService>
        {
            private readonly List<string> _messages = new();

            public List<string> Messages => _messages;

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                _messages.Add(formatter(state, exception) + (exception == null ? string.Empty : " " + exception));
            }
        }
    }
}
