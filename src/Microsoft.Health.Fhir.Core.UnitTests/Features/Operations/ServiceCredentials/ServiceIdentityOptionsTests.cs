// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// Selection of the Azure Local service credential from <c>IDENTITY_TOKEN_FILE</c>, <c>IDENTITY_CLIENT_ID</c> and
    /// <c>IDENTITY_TOKEN_ENDPOINT</c> (config contract). Synthetic values only.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.ServiceCredentials)]
    public class ServiceIdentityOptionsTests
    {
        private const string TokenFile = "/var/run/secrets/tokens/BASELINE-SENTINEL-PATH/sa-token";
        private const string ClientId = "BASELINE-SENTINEL-CLIENT";
        private const string Endpoint = "https://keycloak.unit.test/realms/fhir/protocol/openid-connect/token";

        [Fact]
        public void GivenNoIdentitySetting_WhenReading_ThenNoServiceCredentialIsSelected()
        {
            Assert.Null(ServiceIdentityOptions.Read(Build()));
        }

        [Fact]
        public void GivenOnlyWhitespaceIdentitySettings_WhenReading_ThenNoServiceCredentialIsSelected()
        {
            Assert.Null(ServiceIdentityOptions.Read(Build(("IDENTITY_TOKEN_FILE", " "), ("IDENTITY_CLIENT_ID", string.Empty), ("IDENTITY_TOKEN_ENDPOINT", "\t"))));
        }

        [Fact]
        public void GivenAllIdentitySettings_WhenReading_ThenTheTrimmedValuesAreSelected()
        {
            ServiceIdentityOptions options = ServiceIdentityOptions.Read(Build(
                ("IDENTITY_TOKEN_FILE", " " + TokenFile + " "),
                ("IDENTITY_CLIENT_ID", " " + ClientId + " "),
                ("IDENTITY_TOKEN_ENDPOINT", " " + Endpoint + " ")));

            Assert.NotNull(options);
            Assert.Equal(TokenFile, options.TokenFilePath);
            Assert.Equal(ClientId, options.ClientId);
            Assert.Equal(new Uri(Endpoint), options.TokenEndpoint);
        }

        [Theory]
        [InlineData(null, ClientId, Endpoint, new[] { "IDENTITY_TOKEN_FILE" })]
        [InlineData(TokenFile, null, Endpoint, new[] { "IDENTITY_CLIENT_ID" })]
        [InlineData(TokenFile, ClientId, null, new[] { "IDENTITY_TOKEN_ENDPOINT" })]
        [InlineData(TokenFile, "  ", null, new[] { "IDENTITY_CLIENT_ID", "IDENTITY_TOKEN_ENDPOINT" })]
        [InlineData(null, null, Endpoint, new[] { "IDENTITY_TOKEN_FILE", "IDENTITY_CLIENT_ID" })]
        [InlineData(null, ClientId, null, new[] { "IDENTITY_TOKEN_FILE", "IDENTITY_TOKEN_ENDPOINT" })]
        public void GivenSomeIdentitySettings_WhenReading_ThenStartupFailsNamingEachMissingSettingWithoutAnyValue(string tokenFile, string clientId, string endpoint, string[] expectedMissing)
        {
            IConfiguration configuration = Build(("IDENTITY_TOKEN_FILE", tokenFile), ("IDENTITY_CLIENT_ID", clientId), ("IDENTITY_TOKEN_ENDPOINT", endpoint));

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => ServiceIdentityOptions.Read(configuration));

            string missingList = exception.Message.Substring(exception.Message.IndexOf("missing or empty", StringComparison.Ordinal));
            foreach (string name in new[] { "IDENTITY_TOKEN_FILE", "IDENTITY_CLIENT_ID", "IDENTITY_TOKEN_ENDPOINT" })
            {
                bool expected = Array.IndexOf(expectedMissing, name) >= 0;
                Assert.Equal(expected, missingList.Substring(0, missingList.IndexOf(". Set", StringComparison.Ordinal)).Contains(name, StringComparison.Ordinal));
            }

            AssertNoValue(exception.Message);
            Assert.Null(exception.InnerException);
        }

        [Theory]
        [InlineData("http://keycloak.unit.test/realms/fhir/protocol/openid-connect/token")]
        [InlineData("/realms/fhir/protocol/openid-connect/token")]
        [InlineData("BASELINE-SENTINEL-ENDPOINT")]
        [InlineData("ftp://keycloak.unit.test/token")]
        [InlineData("file:///BASELINE-SENTINEL-ENDPOINT")]
        [InlineData("https://BASELINE-SENTINEL-USER:BASELINE-SENTINEL-PASSWORD@keycloak.unit.test/token")]
        public void GivenAnUnusableTokenEndpoint_WhenReading_ThenStartupFailsNamingTheSettingWithoutItsValue(string endpoint)
        {
            IConfiguration configuration = Build(("IDENTITY_TOKEN_FILE", TokenFile), ("IDENTITY_CLIENT_ID", ClientId), ("IDENTITY_TOKEN_ENDPOINT", endpoint));

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => ServiceIdentityOptions.Read(configuration));

            Assert.Contains("IDENTITY_TOKEN_ENDPOINT", exception.Message, StringComparison.Ordinal);
            Assert.Contains("https", exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(endpoint, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.unit.test", exception.Message, StringComparison.Ordinal);
            AssertNoValue(exception.Message);
        }

        [Fact]
        public void GivenNoConfiguration_WhenReading_ThenArgumentNullExceptionIsThrown()
        {
            Assert.Throws<ArgumentNullException>(() => ServiceIdentityOptions.Read(null));
        }

        [Fact]
        public void GivenTheConfigContractNames_WhenReadingTheConstants_ThenTheyAreUnchanged()
        {
            Assert.Equal("IDENTITY_TOKEN_FILE", ServiceIdentityOptions.TokenFileSettingName);
            Assert.Equal("IDENTITY_CLIENT_ID", ServiceIdentityOptions.ClientIdSettingName);
            Assert.Equal("IDENTITY_TOKEN_ENDPOINT", ServiceIdentityOptions.TokenEndpointSettingName);
        }

        private static void AssertNoValue(string message)
        {
            Assert.DoesNotContain("BASELINE-SENTINEL", message, StringComparison.Ordinal);
            Assert.DoesNotContain("/var/run/secrets", message, StringComparison.Ordinal);
            Assert.DoesNotContain("keycloak.unit.test", message, StringComparison.Ordinal);
        }

        private static IConfiguration Build(params (string Key, string Value)[] settings)
        {
            var values = new Dictionary<string, string>();
            foreach ((string key, string value) in settings)
            {
                values[key] = value;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }
    }
}
