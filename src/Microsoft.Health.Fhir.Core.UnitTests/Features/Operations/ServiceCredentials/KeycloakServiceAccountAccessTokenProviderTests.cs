// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// The Azure Local <see cref="IAccessTokenProvider"/> (<see cref="KeycloakServiceAccountAccessTokenProvider"/>) over the
    /// Keycloak service-account credential, against a substituted token endpoint.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.ServiceCredentials)]
    public sealed class KeycloakServiceAccountAccessTokenProviderTests : IDisposable
    {
        private readonly ServiceCredentialTestContext _context = new ServiceCredentialTestContext();

        public void Dispose()
        {
            _context.Dispose();
        }

        [Theory]
        [InlineData("https://fhir-downstream.unit.test", "https://fhir-downstream.unit.test")]
        [InlineData("https://fhir-downstream.unit.test/", "https://fhir-downstream.unit.test")]
        [InlineData("https://fhir-downstream.unit.test:8443/some/path?x=1", "https://fhir-downstream.unit.test:8443")]
        public async Task GivenAResource_WhenGettingAnAccessToken_ThenTheResourceRootIsRequestedAsTheScope(string resource, string expectedScope)
        {
            string accessToken = ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN_1");
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody(accessToken, 300));
            KeycloakServiceAccountAccessTokenProvider provider = CreateProvider();

            string token = await provider.GetAccessTokenForResourceAsync(new Uri(resource), CancellationToken.None);

            Assert.Equal(accessToken, token);
            RecordedRequest request = Assert.Single(_context.Endpoint.Requests);
            Assert.Equal(expectedScope, request.Form["scope"]);
            Assert.Equal(_context.ServiceAccountToken, request.Form["client_assertion"]);
        }

        [Fact]
        public void GivenTheProvider_WhenReadingItsTokenCredential_ThenItIsTheKeycloakCredentialAndNotAnAzureIdentityType()
        {
            KeycloakServiceAccountTokenCredential credential = _context.CreateCredential();
            var provider = new KeycloakServiceAccountAccessTokenProvider(credential, NullLogger<KeycloakServiceAccountAccessTokenProvider>.Instance);

            Assert.Same(credential, provider.TokenCredential);
            Assert.NotEqual("Azure.Identity", provider.TokenCredential.GetType().Assembly.GetName().Name);
        }

        [Fact]
        public async Task GivenTheTokenFileIsMissing_WhenGettingAnAccessToken_ThenItFailsWithoutAnyRequest()
        {
            System.IO.File.Delete(_context.TokenFilePath);

            AccessTokenProviderException exception = await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => CreateProvider().GetAccessTokenForResourceAsync(new Uri("https://fhir-downstream.unit.test"), CancellationToken.None));

            Assert.Contains("IDENTITY_TOKEN_FILE", exception.Message, StringComparison.Ordinal);
            Assert.Empty(_context.Endpoint.Requests);
        }

        [Fact]
        public async Task GivenTheClientIsRejected_WhenGettingAnAccessToken_ThenTheFailureIsReportedWithoutFallback()
        {
            _context.Endpoint.Enqueue(HttpStatusCode.Unauthorized, "{\"error\":\"invalid_client\"}");

            await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => CreateProvider().GetAccessTokenForResourceAsync(new Uri("https://fhir-downstream.unit.test"), CancellationToken.None));

            Assert.Single(_context.Endpoint.Requests);
        }

        [Fact]
        public async Task GivenNoResource_WhenGettingAnAccessToken_ThenArgumentNullExceptionIsThrown()
        {
            await Assert.ThrowsAsync<ArgumentNullException>(() => CreateProvider().GetAccessTokenForResourceAsync(null, CancellationToken.None));
            Assert.Empty(_context.Endpoint.Requests);
        }

        [Fact]
        public void GivenMissingDependencies_WhenConstructing_ThenArgumentNullExceptionIsThrown()
        {
            Assert.Throws<ArgumentNullException>(() => new KeycloakServiceAccountAccessTokenProvider(null, NullLogger<KeycloakServiceAccountAccessTokenProvider>.Instance));
            Assert.Throws<ArgumentNullException>(() => new KeycloakServiceAccountAccessTokenProvider(_context.CreateCredential(), null));
        }

        private KeycloakServiceAccountAccessTokenProvider CreateProvider()
        {
            return new KeycloakServiceAccountAccessTokenProvider(_context.CreateCredential(), NullLogger<KeycloakServiceAccountAccessTokenProvider>.Instance);
        }
    }
}
