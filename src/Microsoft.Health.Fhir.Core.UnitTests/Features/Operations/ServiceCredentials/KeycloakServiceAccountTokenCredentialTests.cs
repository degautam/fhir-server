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
using Azure.Core;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// The Azure Local service credential (<see cref="KeycloakServiceAccountTokenCredential"/>): client credentials grant with
    /// the projected service-account token as client assertion, against a substituted token endpoint. No network is used.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.ServiceCredentials)]
    public sealed class KeycloakServiceAccountTokenCredentialTests : IDisposable
    {
        private const string DownstreamResource = "https://fhir-downstream.unit.test";

        private readonly ServiceCredentialTestContext _context = new ServiceCredentialTestContext();
        private readonly FakeTimeProvider _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 3, 0, 0, TimeSpan.Zero));

        public void Dispose()
        {
            _context.Dispose();
        }

        [Fact]
        public async Task GivenTheEndpointIssuesAToken_WhenGettingAToken_ThenOneClientCredentialsRequestWithTheServiceAccountAssertionIsSent()
        {
            string accessToken = ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN_1");
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody(accessToken, 300));
            KeycloakServiceAccountTokenCredential credential = _context.CreateCredential(_time);

            AccessToken token = await credential.GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource + "/.default" }), CancellationToken.None);

            Assert.Equal(accessToken, token.Token);
            Assert.Equal(_time.GetUtcNow().AddSeconds(300), token.ExpiresOn);

            RecordedRequest request = Assert.Single(_context.Endpoint.Requests);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(new Uri(ServiceCredentialTestContext.TokenEndpoint), request.Uri);
            Assert.Equal("application/x-www-form-urlencoded", request.ContentType);
            var expectedForm = new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = ServiceCredentialTestContext.ClientId,
                ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
                ["client_assertion"] = _context.ServiceAccountToken,
                ["scope"] = DownstreamResource,
            };
            Assert.Equal(
                expectedForm.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"),
                request.Form.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));
            Assert.DoesNotContain(request.HeaderNames, h => string.Equals(h, "Metadata", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(request.HeaderNames, h => string.Equals(h, "X-IDENTITY-HEADER", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(request.HeaderNames, h => string.Equals(h, "Authorization", StringComparison.OrdinalIgnoreCase));
            _context.HttpClientFactory.Received().CreateClient(KeycloakServiceAccountTokenCredential.HttpClientName);
        }

        [Fact]
        public async Task GivenATokenFileWithTrailingLineBreaks_WhenGettingAToken_ThenTheAssertionIsTheTrimmedContent()
        {
            string serviceAccountToken = ServiceCredentialTestContext.NewSentinel("SA_TOKEN");
            _context.RotateServiceAccountToken(serviceAccountToken + "\r\n\n");
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody(ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN"), 300));

            await _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None);

            Assert.Equal(serviceAccountToken, Assert.Single(_context.Endpoint.Requests).Form["client_assertion"]);
        }

        [Fact]
        public async Task GivenNoScope_WhenGettingAToken_ThenNoScopeParameterIsSent()
        {
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody(ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN"), 300));

            await _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(Array.Empty<string>()), CancellationToken.None);

            Assert.False(Assert.Single(_context.Endpoint.Requests).Form.ContainsKey("scope"));
        }

        [Theory]
        [InlineData(new[] { "https://fhir-downstream.unit.test/.default" }, "https://fhir-downstream.unit.test")]
        [InlineData(new[] { "https://fhir-downstream.unit.test/.DEFAULT" }, "https://fhir-downstream.unit.test")]
        [InlineData(new[] { "https://fhir-downstream.unit.test" }, "https://fhir-downstream.unit.test")]
        [InlineData(new[] { "fhir-downstream", " roles ", "" }, "fhir-downstream roles")]
        [InlineData(new[] { "/.default" }, "")]
        public void GivenScopes_WhenMapping_ThenTheAzureDefaultSuffixIsRemoved(string[] scopes, string expected)
        {
            Assert.Equal(expected, KeycloakServiceAccountTokenCredential.MapScope(scopes));
        }

        [Fact]
        public async Task GivenAValidCachedToken_WhenGettingATokenAgain_ThenTheEndpointIsNotCalledAgain()
        {
            string accessToken = ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN_1");
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody(accessToken, 300));
            KeycloakServiceAccountTokenCredential credential = _context.CreateCredential(_time);
            var requestContext = new TokenRequestContext(new[] { DownstreamResource + "/.default" });

            await credential.GetTokenAsync(requestContext, CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(200));
            AccessToken second = await credential.GetTokenAsync(requestContext, CancellationToken.None);

            Assert.Equal(accessToken, second.Token);
            Assert.Single(_context.Endpoint.Requests);
        }

        [Fact]
        public async Task GivenTheTokenNearsExpiryAndTheFileWasRotated_WhenGettingATokenAgain_ThenTheRotatedAssertionIsSent()
        {
            string original = _context.ServiceAccountToken;
            string firstToken = ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN_2");
            string secondToken = ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN_3");
            _context.Endpoint.Enqueue(HttpStatusCode.OK, "{\"access_token\":\"" + firstToken + "\",\"token_type\":\"bearer\",\"expires_in\":1,\"not-before-policy\":0,\"session_state\":\"unit\"}");
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody(secondToken, 300));
            KeycloakServiceAccountTokenCredential credential = _context.CreateCredential(_time);
            var requestContext = new TokenRequestContext(new[] { DownstreamResource + "/.default" });

            AccessToken first = await credential.GetTokenAsync(requestContext, CancellationToken.None);
            string rotated = ServiceCredentialTestContext.NewSentinel("SA_TOKEN_ROTATED");
            _context.RotateServiceAccountToken(rotated);
            _time.Advance(TimeSpan.FromSeconds(2));
            AccessToken second = await credential.GetTokenAsync(requestContext, CancellationToken.None);

            Assert.Equal(firstToken, first.Token);
            Assert.Equal(secondToken, second.Token);
            RecordedRequest[] requests = _context.Endpoint.Requests.ToArray();
            Assert.Equal(2, requests.Length);
            Assert.Equal(original, requests[0].Form["client_assertion"]);
            Assert.Equal(rotated, requests[1].Form["client_assertion"]);
        }

        [Fact]
        public async Task GivenDifferentScopes_WhenGettingTokens_ThenEachScopeGetsItsOwnToken()
        {
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody("BASELINE-SENTINEL-A", 300));
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody("BASELINE-SENTINEL-B", 300));
            KeycloakServiceAccountTokenCredential credential = _context.CreateCredential(_time);

            AccessToken a = await credential.GetTokenAsync(new TokenRequestContext(new[] { "https://a.unit.test/.default" }), CancellationToken.None);
            AccessToken b = await credential.GetTokenAsync(new TokenRequestContext(new[] { "https://b.unit.test/.default" }), CancellationToken.None);

            Assert.Equal("BASELINE-SENTINEL-A", a.Token);
            Assert.Equal("BASELINE-SENTINEL-B", b.Token);
            Assert.Equal(new[] { "https://a.unit.test", "https://b.unit.test" }, _context.Endpoint.Requests.Select(r => r.Form["scope"]).ToArray());
        }

        [Fact]
        public async Task GivenLowerCaseTokenTypeAndStringExpiry_WhenGettingAToken_ThenTheTokenIsAccepted()
        {
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody("BASELINE-SENTINEL-LOWER", "60", tokenType: "bearer"));

            AccessToken token = await _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None);

            Assert.Equal("BASELINE-SENTINEL-LOWER", token.Token);
            Assert.Equal(_time.GetUtcNow().AddSeconds(60), token.ExpiresOn);
        }

        [Fact]
        public void GivenTheSynchronousForm_WhenGettingAToken_ThenTheSameTokenIsReturned()
        {
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody("BASELINE-SENTINEL-SYNC", 300));

            AccessToken token = _context.CreateCredential(_time).GetToken(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None);

            Assert.Equal("BASELINE-SENTINEL-SYNC", token.Token);
            Assert.Single(_context.Endpoint.Requests);
        }

        [Fact]
        public async Task GivenTheTokenFileDoesNotExist_WhenGettingAToken_ThenItFailsNamingTheSettingWithoutThePathAndSendsNothing()
        {
            File.Delete(_context.TokenFilePath);

            AccessTokenProviderException exception = await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None).AsTask());

            Assert.Contains("IDENTITY_TOKEN_FILE", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(_context.TokenFilePath, exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sa-token", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Null(exception.InnerException);
            Assert.Empty(_context.Endpoint.Requests);
            Assert.DoesNotContain(_context.TokenFilePath, _context.Logger.AllText, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData("")]
        [InlineData("\r\n")]
        public async Task GivenTheTokenFileIsEmpty_WhenGettingAToken_ThenItFailsNamingTheSettingAndSendsNothing(string content)
        {
            _context.RotateServiceAccountToken(content);

            AccessTokenProviderException exception = await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None).AsTask());

            Assert.Contains("IDENTITY_TOKEN_FILE", exception.Message, StringComparison.Ordinal);
            Assert.Empty(_context.Endpoint.Requests);
        }

        [Fact]
        public async Task GivenTheClientIsRejected_WhenGettingAToken_ThenItFailsOnceWithoutFallbackOrDisclosure()
        {
            _context.Endpoint.Enqueue(HttpStatusCode.Unauthorized, "{\"error\":\"invalid_client\",\"error_description\":\"BASELINE-SENTINEL-DESCRIPTION\"}");

            AccessTokenProviderException exception = await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None).AsTask());

            Assert.Single(_context.Endpoint.Requests);
            Assert.Contains("401", exception.Message, StringComparison.Ordinal);
            Assert.Contains("invalid_client", exception.Message, StringComparison.Ordinal);
            Assert.Contains("IDENTITY_TOKEN_ENDPOINT", exception.Message, StringComparison.Ordinal);
            AssertNoSecretOrEndpoint(exception.Message);
            AssertNoSecretOrEndpoint(_context.Logger.AllText);
        }

        [Fact]
        public async Task GivenTheEndpointIsUnavailable_WhenGettingAToken_ThenItFailsWithoutFallback()
        {
            _context.Endpoint.Enqueue(HttpStatusCode.ServiceUnavailable, "BASELINE-SENTINEL-UNAVAILABLE token endpoint unavailable", "text/plain");

            AccessTokenProviderException exception = await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None).AsTask());

            Assert.Single(_context.Endpoint.Requests);
            Assert.Contains("503", exception.Message, StringComparison.Ordinal);
            AssertNoSecretOrEndpoint(exception.Message);
            AssertNoSecretOrEndpoint(_context.Logger.AllText);
        }

        [Fact]
        public async Task GivenTheEndpointCannotBeReached_WhenGettingAToken_ThenItFailsWithoutRepeatingTheEndpoint()
        {
            _context.Endpoint.ThrowOnSend = new HttpRequestException("No such host is known. (keycloak.unit.test:443)");

            AccessTokenProviderException exception = await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None).AsTask());

            Assert.Contains("IDENTITY_TOKEN_ENDPOINT", exception.Message, StringComparison.Ordinal);
            Assert.Contains(nameof(HttpRequestException), exception.Message, StringComparison.Ordinal);
            Assert.Null(exception.InnerException);
            AssertNoSecretOrEndpoint(exception.Message);
            AssertNoSecretOrEndpoint(_context.Logger.AllText);
        }

        [Theory]
        [InlineData("{\"token_type\":\"Bearer\",\"expires_in\":300}")]
        [InlineData("{\"access_token\":\"\",\"token_type\":\"Bearer\",\"expires_in\":300}")]
        [InlineData("{\"access_token\":\"BASELINE-SENTINEL-DPOP\",\"token_type\":\"DPoP\",\"expires_in\":300}")]
        [InlineData("{\"access_token\":\"BASELINE-SENTINEL-BADEXP\",\"token_type\":\"Bearer\",\"expires_in\":\"soon\"}")]
        [InlineData("BASELINE-SENTINEL-NOT-JSON")]
        [InlineData("[]")]
        public async Task GivenAnUnusableTokenResponse_WhenGettingAToken_ThenItFailsWithoutRepeatingTheResponse(string body)
        {
            _context.Endpoint.Enqueue(HttpStatusCode.OK, body);

            AccessTokenProviderException exception = await Assert.ThrowsAsync<AccessTokenProviderException>(
                () => _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None).AsTask());

            Assert.Contains("IDENTITY_TOKEN_ENDPOINT", exception.Message, StringComparison.Ordinal);
            AssertNoSecretOrEndpoint(exception.Message);
            AssertNoSecretOrEndpoint(_context.Logger.AllText);
        }

        [Fact]
        public async Task GivenACancelledRequest_WhenGettingAToken_ThenCancellationIsPropagated()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), cancellation.Token).AsTask());
        }

        [Fact]
        public async Task GivenASuccessfulRequest_WhenLogging_ThenNoTokenAssertionClientIdOrEndpointIsLogged()
        {
            string accessToken = ServiceCredentialTestContext.NewSentinel("ACCESS_TOKEN");
            _context.Endpoint.Enqueue(HttpStatusCode.OK, ServiceCredentialTestContext.SuccessBody(accessToken, 300));

            await _context.CreateCredential(_time).GetTokenAsync(new TokenRequestContext(new[] { DownstreamResource }), CancellationToken.None);

            Assert.NotEmpty(_context.Logger.Entries);
            Assert.DoesNotContain(accessToken, _context.Logger.AllText, StringComparison.Ordinal);
            AssertNoSecretOrEndpoint(_context.Logger.AllText);
            Assert.DoesNotContain("fhir-downstream", _context.Logger.AllText, StringComparison.Ordinal);
        }

        [Fact]
        public void GivenTheCredential_WhenInspectingItsType_ThenItIsNotAnAzureIdentityCredential()
        {
            KeycloakServiceAccountTokenCredential credential = _context.CreateCredential(_time);

            Assert.IsAssignableFrom<TokenCredential>(credential);
            Assert.NotEqual("Azure.Identity", credential.GetType().Assembly.GetName().Name);
            Assert.DoesNotContain(
                credential.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic),
                field => field.FieldType.Assembly.GetName().Name == "Azure.Identity");
        }

        [Fact]
        public void GivenMissingDependencies_WhenConstructing_ThenArgumentNullExceptionIsThrown()
        {
            ServiceIdentityOptions options = _context.Options;
            Assert.Throws<ArgumentNullException>(() => new KeycloakServiceAccountTokenCredential(null, _context.HttpClientFactory, _context.Logger));
            Assert.Throws<ArgumentNullException>(() => new KeycloakServiceAccountTokenCredential(options, null, _context.Logger));
            Assert.Throws<ArgumentNullException>(() => new KeycloakServiceAccountTokenCredential(options, _context.HttpClientFactory, null));
            Assert.Throws<ArgumentNullException>(() => new KeycloakServiceAccountTokenCredential(options, _context.HttpClientFactory, _context.Logger, null));
        }

        private void AssertNoSecretOrEndpoint(string text)
        {
            Assert.DoesNotContain("BASELINE-SENTINEL", text, StringComparison.Ordinal);
            Assert.DoesNotContain(_context.ServiceAccountToken, text, StringComparison.Ordinal);
            Assert.DoesNotContain(ServiceCredentialTestContext.ClientId, text, StringComparison.Ordinal);
            Assert.DoesNotContain(ServiceCredentialTestContext.TokenEndpointHost, text, StringComparison.Ordinal);
            Assert.DoesNotContain(_context.TokenFilePath, text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
