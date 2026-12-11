// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Health.Fhir.Api.Features.Binders;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;

namespace Microsoft.Health.Fhir.Web.UnitTests
{
    /// <summary>
    /// Tests the production configuration composition in <see cref="Program"/>: secrets come from Azure Key Vault
    /// when <c>KeyVault:Endpoint</c> is set (Azure), and from environment variables when it is unset or empty
    /// (Azure Local, Kubernetes Secrets created on site). The vault transport and credential are substituted.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.SecretsConfiguration)]
    public sealed class ProgramSecretsConfigurationTests : IDisposable
    {
        private const string Sentinel = "SYNTHETIC-SENTINEL";

        private readonly string _prefix = $"SecretsTest{Guid.NewGuid():N}";
        private readonly Uri _vaultUri = new($"https://kv{Guid.NewGuid():N}".Substring(0, 30) + ".vault.azure.net/");
        private readonly EnvironmentVariableScope _environment = new();
        private readonly IKeyVaultSecretClientFactory _clientFactory = Substitute.For<IKeyVaultSecretClientFactory>();
        private readonly TokenCredential _credential = Substitute.For<TokenCredential>();

        public void Dispose()
        {
            _environment.Dispose();
        }

        [Fact]
        public void GivenNoKeyVaultEndpoint_WhenComposingTheHost_ThenSecretsComeFromEnvironmentAndNoVaultIsUsed()
        {
            // Arrange
            _environment.Set($"{_prefix}__Sql__ConnectionString", $"Server=sql.local.test;Initial Catalog=fhir;Application Name={Sentinel}-1");
            _environment.Set($"{_prefix}__Map", "{ \"first\": \"one\", \"second\": \"two\" }");

            // Act
            using IWebHost host = BuildHost();
            IConfigurationRoot configuration = GetConfiguration(host);

            // Assert
            Assert.Null(configuration[KeyVaultConfigurationBuilderExtensions.KeyVaultEndpointSettingName]);
            Assert.Equal($"Server=sql.local.test;Initial Catalog=fhir;Application Name={Sentinel}-1", configuration[$"{_prefix}:Sql:ConnectionString"]);
            Assert.Equal("one", configuration[$"{_prefix}:Map:first"]);
            Assert.Equal("two", configuration[$"{_prefix}:Map:second"]);
            Assert.Single(configuration.Providers.OfType<DictionaryExpansionConfigurationProvider>());
            Assert.Empty(configuration.Providers.OfType<AzureKeyVaultConfigurationProvider>());
            AssertNoVaultClientOrCredentialCreated();
        }

        [Fact]
        public void GivenEmptyKeyVaultEndpoint_WhenComposingTheHost_ThenSecretsComeFromEnvironmentAndNoVaultIsUsed()
        {
            // Arrange
            _environment.Set($"{_prefix}__Secret", $"{Sentinel}-2");

            // Act
            using IWebHost host = BuildHost("--KeyVault:Endpoint=");
            IConfigurationRoot configuration = GetConfiguration(host);

            // Assert
            Assert.Equal(string.Empty, configuration[KeyVaultConfigurationBuilderExtensions.KeyVaultEndpointSettingName]);
            Assert.Equal($"{Sentinel}-2", configuration[$"{_prefix}:Secret"]);
            Assert.Empty(configuration.Providers.OfType<AzureKeyVaultConfigurationProvider>());
            AssertNoVaultClientOrCredentialCreated();
        }

        [Fact]
        public void GivenNoKeyVaultEndpoint_WhenTheHostIsComposedAgainWithAChangedValue_ThenTheNewValueIsRead()
        {
            // Arrange
            _environment.Set($"{_prefix}__Secret", $"{Sentinel}-before");
            string before;
            using (IWebHost first = BuildHost())
            {
                before = GetConfiguration(first)[$"{_prefix}:Secret"];
            }

            _environment.Set($"{_prefix}__Secret", $"{Sentinel}-after");

            // Act
            using IWebHost second = BuildHost();

            // Assert
            Assert.Equal($"{Sentinel}-before", before);
            Assert.Equal($"{Sentinel}-after", GetConfiguration(second)[$"{_prefix}:Secret"]);
            AssertNoVaultClientOrCredentialCreated();
        }

        [Theory]
        [InlineData("   ")]
        [InlineData("not-a-uri")]
        public void GivenAWhitespaceOrMalformedKeyVaultEndpoint_WhenComposingTheHost_ThenStartupFailsWithoutCreatingAVaultClientOrCredential(string endpoint)
        {
            // Arrange
            _environment.Set($"{_prefix}__Secret", $"{Sentinel}-3");

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => BuildHost($"--KeyVault:Endpoint={endpoint}"));

            // Assert
            List<Exception> chain = Flatten(exception);
            InvalidOperationException invalid = Assert.Single(chain.OfType<InvalidOperationException>());
            Assert.Contains("'KeyVault:Endpoint'", invalid.Message, StringComparison.Ordinal);
            Assert.IsType<UriFormatException>(invalid.InnerException);
            Assert.DoesNotContain(chain, e => e.Message.Contains(Sentinel, StringComparison.Ordinal));
            AssertNoVaultClientOrCredentialCreated();
        }

        [Fact]
        public void GivenAKeyVaultEndpoint_WhenComposingTheHost_ThenVaultSecretsAreMappedAndOverrideEarlierSources()
        {
            // Arrange
            _environment.Set($"{_prefix}__Shadowed", $"{Sentinel}-env-shadowed");
            _environment.Set($"{_prefix}__Disabled", "env-disabled");
            var handler = new FakeKeyVaultHandler(
                _vaultUri,
                new Dictionary<string, (string Value, bool Enabled)>
                {
                    [$"{_prefix}--Shadowed"] = ("vault-shadowed", true),
                    [$"{_prefix}--Nested--Triple--Key"] = ("vault-triple", true),
                    [$"{_prefix}-Single-Dash"] = ("vault-single-dash", true),
                    [$"{_prefix}--Disabled"] = ("vault-disabled", false),
                });
            SetUpAzureBranch(handler);

            // Act
            using IWebHost host = BuildHost($"--KeyVault:Endpoint={_vaultUri}");
            IConfigurationRoot configuration = GetConfiguration(host);

            // Assert
            Assert.Equal("vault-shadowed", configuration[$"{_prefix}:Shadowed"]);
            Assert.Equal("vault-triple", configuration[$"{_prefix}:Nested:Triple:Key"]);
            Assert.Equal("vault-single-dash", configuration[$"{_prefix}-Single-Dash"]);
            Assert.Equal("env-disabled", configuration[$"{_prefix}:Disabled"]);

            List<IConfigurationProvider> providers = configuration.Providers.ToList();
            IConfigurationProvider vaultProvider = Assert.Single(providers.OfType<AzureKeyVaultConfigurationProvider>());
            int expansionIndex = providers.IndexOf(Assert.Single(providers.OfType<DictionaryExpansionConfigurationProvider>()));
            Assert.Equal(expansionIndex + 1, providers.IndexOf(vaultProvider));
            Assert.Same(vaultProvider, providers[^1]);

            _clientFactory.Received(1).CreateCredential();
            _clientFactory.Received(1).CreateSecretClient(_vaultUri, _credential);
            Assert.Contains(_credential.ReceivedCalls(), call => call.GetMethodInfo().Name.StartsWith("GetToken", StringComparison.Ordinal));
            Assert.Equal(1, handler.ListOperations);
            Assert.All(handler.Requests, request => Assert.StartsWith(_vaultUri.Host + " ", request, StringComparison.Ordinal));
            Assert.DoesNotContain(handler.Requests, request => request.Contains("Disabled", StringComparison.Ordinal) && !request.EndsWith("/secrets", StringComparison.Ordinal));
        }

        [Fact]
        public void GivenAKeyVaultEndpoint_WhenTheVaultDeniesListing_ThenStartupFailsWithoutFallingBackToEnvironment()
        {
            // Arrange
            _environment.Set($"{_prefix}__Shadowed", $"{Sentinel}-env-shadowed");
            var handler = new FakeKeyVaultHandler(_vaultUri, new Dictionary<string, (string Value, bool Enabled)>())
            {
                ListFailureStatus = HttpStatusCode.Forbidden,
            };
            SetUpAzureBranch(handler);

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => BuildHost($"--KeyVault:Endpoint={_vaultUri}"));

            // Assert
            List<Exception> chain = Flatten(exception);
            RequestFailedException failure = Assert.Single(chain.OfType<RequestFailedException>());
            Assert.Equal((int)HttpStatusCode.Forbidden, failure.Status);
            Assert.DoesNotContain(chain, e => e.Message.Contains(Sentinel, StringComparison.Ordinal));
            Assert.All(handler.Requests, request => Assert.StartsWith(_vaultUri.Host + " ", request, StringComparison.Ordinal));
        }

        [Fact]
        public void GivenAKeyVaultEndpoint_WhenTheCredentialIsUnavailable_ThenStartupFailsWithoutAnotherCredential()
        {
            // Arrange
            const string message = "Synthetic: managed identity is not available.";
            var handler = new FakeKeyVaultHandler(_vaultUri, new Dictionary<string, (string Value, bool Enabled)>());
            SetUpAzureBranch(handler);
            _credential.GetTokenAsync(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>())
                .Returns<ValueTask<AccessToken>>(_ => throw new CredentialUnavailableException(message));
            _credential.GetToken(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>())
                .Returns<AccessToken>(_ => throw new CredentialUnavailableException(message));

            // Act
            Exception exception = Assert.ThrowsAny<Exception>(() => BuildHost($"--KeyVault:Endpoint={_vaultUri}"));

            // Assert
            Assert.Contains(Flatten(exception), e => e is CredentialUnavailableException && e.Message == message);
            _clientFactory.Received(1).CreateCredential();
            Assert.Equal(0, handler.ListOperations);
        }

        [Fact]
        public void GivenTheProductionFactory_WhenCreatingTheCredentialAndClient_ThenASystemAssignedManagedIdentityAndTheVaultUriAreUsed()
        {
            // Arrange
            var factory = new KeyVaultSecretClientFactory();

            // Act
            TokenCredential credential = factory.CreateCredential();
            SecretClient client = factory.CreateSecretClient(_vaultUri, credential);

            // Assert
            Assert.IsType<ManagedIdentityCredential>(credential);
            Assert.Equal(_vaultUri, client.VaultUri);
        }

        [Fact]
        public void GivenNoKeyVaultEndpoint_WhenAddingTheVaultSource_ThenTheBuilderIsUnchanged()
        {
            // Arrange
            var builder = new ConfigurationBuilder();
            IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string> { ["KeyVault:Endpoint"] = null }).Build();

            // Act
            IConfigurationBuilder result = builder.AddAzureKeyVaultIfConfigured(configuration, _clientFactory);

            // Assert
            Assert.Same(builder, result);
            Assert.Empty(builder.Sources);
            AssertNoVaultClientOrCredentialCreated();
        }

        private static IConfigurationRoot GetConfiguration(IWebHost host)
        {
            return Assert.IsAssignableFrom<IConfigurationRoot>(host.Services.GetRequiredService<IConfiguration>());
        }

        private static List<Exception> Flatten(Exception exception)
        {
            var result = new List<Exception>();
            var pending = new Stack<Exception>();
            pending.Push(exception);

            while (pending.Count > 0)
            {
                Exception current = pending.Pop();
                result.Add(current);

                if (current is AggregateException aggregate)
                {
                    foreach (Exception inner in aggregate.InnerExceptions)
                    {
                        pending.Push(inner);
                    }
                }
                else if (current.InnerException != null)
                {
                    pending.Push(current.InnerException);
                }
            }

            return result;
        }

        /// <summary>
        /// Builds the host through the production composition in <see cref="Program"/>, without running
        /// <see cref="Startup"/>, so only configuration is exercised.
        /// </summary>
        private IWebHost BuildHost(params string[] args)
        {
            return Program.CreateWebHostBuilder(args, _clientFactory)
                .Configure(_ => { })
                .Build();
        }

        private void SetUpAzureBranch(FakeKeyVaultHandler handler)
        {
            var production = new KeyVaultSecretClientFactory(new SecretClientOptions
            {
                Transport = new HttpClientTransport(new HttpClient(handler)),
            });

            _credential.GetTokenAsync(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>())
                .Returns(new ValueTask<AccessToken>(new AccessToken("synthetic-access-token", DateTimeOffset.UtcNow.AddHours(1))));
            _credential.GetToken(Arg.Any<TokenRequestContext>(), Arg.Any<CancellationToken>())
                .Returns(new AccessToken("synthetic-access-token", DateTimeOffset.UtcNow.AddHours(1)));

            _clientFactory.CreateCredential().Returns(_credential);
            _clientFactory.CreateSecretClient(Arg.Any<Uri>(), Arg.Any<TokenCredential>())
                .Returns(call => production.CreateSecretClient(call.ArgAt<Uri>(0), call.ArgAt<TokenCredential>(1)));
        }

        private void AssertNoVaultClientOrCredentialCreated()
        {
            Assert.Empty(_clientFactory.ReceivedCalls());
            Assert.Empty(_credential.ReceivedCalls());
        }
    }
}
