// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using Medino;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Health.Core.Features.Context;
using Microsoft.Health.Fhir.Api.Controllers;
using Microsoft.Health.Fhir.Api.Features.ActionResults;
using Microsoft.Health.Fhir.Api.Features.Operations.Import;
using Microsoft.Health.Fhir.Core.Configs;
using Microsoft.Health.Fhir.Core.Exceptions;
using Microsoft.Health.Fhir.Core.Features.Context;
using Microsoft.Health.Fhir.Core.Features.Operations;
using Microsoft.Health.Fhir.Core.Features.Operations.Import.Models;
using Microsoft.Health.Fhir.Core.Features.Routing;
using Microsoft.Health.Fhir.Core.Messages.Import;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using NSubstitute;
using Xunit;
using Task = System.Threading.Tasks.Task;

namespace Microsoft.Health.Fhir.Api.UnitTests.Controllers
{
    /// <summary>
    /// <c>$import</c> input URLs when the integration data store is the S3 object store (Azure Local): the store registers its
    /// endpoint, which is then the only accepted host, with no Azure storage account configured.
    /// </summary>
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public class ImportControllerS3EndpointTests
    {
        private readonly IMediator _mediator = Substitute.For<IMediator>();
        private readonly RequestContextAccessor<IFhirRequestContext> _fhirRequestContextAccessor = Substitute.For<RequestContextAccessor<IFhirRequestContext>>();
        private readonly IUrlResolver _urlResolver = Substitute.For<IUrlResolver>();

        [Fact]
        public async Task GivenTheS3StoreEndpoint_WhenTheInputIsInTheStore_ThenTheImportIsAccepted()
        {
            var baseUri = new Uri("https://fhir.unit.test/");
            _fhirRequestContextAccessor.RequestContext.Uri.Returns(baseUri);
            _urlResolver.ResolveOperationResultUrl(Arg.Any<string>(), Arg.Any<string>()).Returns(baseUri);
            _mediator.SendAsync(Arg.Any<CreateImportRequest>(), Arg.Any<CancellationToken>()).Returns(new CreateImportResponse(Guid.NewGuid().ToString()));

            ImportController controller = GetController();

            IActionResult response = await controller.Import(Request("https://seaweedfs.unit.test:8333/fhir.exports/import/patients.ndjson").ToParameters());

            Assert.Equal(HttpStatusCode.Accepted, Assert.IsType<ImportResult>(response).StatusCode);
        }

        [Theory]
        [InlineData("https://baselinestorage.blob.core.windows.net/fhir/import/patients.ndjson")]
        [InlineData("http://seaweedfs.unit.test:8333/fhir.exports/import/patients.ndjson")]
        public async Task GivenTheS3StoreEndpoint_WhenTheInputIsElsewhere_ThenTheImportIsRefused(string inputUrl)
        {
            ImportController controller = GetController();

            RequestNotValidException exception = await Assert.ThrowsAsync<RequestNotValidException>(() => controller.Import(Request(inputUrl).ToParameters()));

            Assert.Equal("input.url must match the configured integration storage account endpoint.", exception.Message);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void GivenTheControllerActivator_WhenTheEndpointIsOrIsNotRegistered_ThenTheControllerIsCreated(bool registerEndpoint)
        {
            // MVC creates controllers with ActivatorUtilities.CreateFactory; on Azure no endpoint is registered and the
            // optional parameter keeps today's Azure storage account behavior.
            var services = new ServiceCollection();
            services.AddSingleton(_mediator);
            services.AddSingleton(_fhirRequestContextAccessor);
            services.AddSingleton(_urlResolver);
            services.AddSingleton(Options.Create(new OperationsConfiguration { Import = new ImportJobConfiguration { Enabled = true } }));
            services.AddSingleton(Options.Create(new Microsoft.Health.Fhir.Api.Configs.FeatureConfiguration()));
            services.AddSingleton(Options.Create(new IntegrationDataStoreConfiguration { StorageAccountUri = "https://client.example.org" }));
            services.AddSingleton<ILogger<ImportController>>(NullLogger<ImportController>.Instance);
            if (registerEndpoint)
            {
                var endpoint = Substitute.For<IIntegrationDataStoreEndpoint>();
                endpoint.Endpoint.Returns(new Uri("https://seaweedfs.unit.test:8333"));
                services.AddSingleton(endpoint);
            }

            using ServiceProvider provider = services.BuildServiceProvider();
            ObjectFactory factory = ActivatorUtilities.CreateFactory(typeof(ImportController), Type.EmptyTypes);

            Assert.IsType<ImportController>(factory(provider, null));
        }

        private ImportController GetController()
        {
            var operations = new OperationsConfiguration { Import = new ImportJobConfiguration { Enabled = true } };
            var endpoint = Substitute.For<IIntegrationDataStoreEndpoint>();
            endpoint.Endpoint.Returns(new Uri("https://seaweedfs.unit.test:8333"));

            var controller = new ImportController(
                _mediator,
                _fhirRequestContextAccessor,
                _urlResolver,
                Options.Create(operations),
                Options.Create(new Microsoft.Health.Fhir.Api.Configs.FeatureConfiguration()),
                Options.Create(new IntegrationDataStoreConfiguration()),
                NullLogger<ImportController>.Instance,
                endpoint);
            controller.ControllerContext = new ControllerContext(new ActionContext(Substitute.For<HttpContext>(), new RouteData(), new ControllerActionDescriptor()));
            return controller;
        }

        private static ImportRequest Request(string inputUrl)
        {
            return new ImportRequest
            {
                InputFormat = "application/fhir+ndjson",
                InputSource = new Uri("https://other-server.unit.test"),
                Input = new List<InputResource> { new InputResource { Type = "Patient", Url = new Uri(inputUrl) } },
                StorageDetail = new ImportRequestStorageDetail(),
            };
        }
    }
}
