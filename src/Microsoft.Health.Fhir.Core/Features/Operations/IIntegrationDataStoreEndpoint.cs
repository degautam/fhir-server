// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;

namespace Microsoft.Health.Fhir.Core.Features.Operations
{
    /// <summary>
    /// The endpoint of an integration data store that is not configured through
    /// <see cref="Configs.IntegrationDataStoreConfiguration"/>, for example the S3-compatible object store on Azure Local.
    /// </summary>
    /// <remarks>
    /// <c>$import</c> accepts only input URLs whose scheme and host match the configured store. When this service is
    /// registered, its endpoint is that store; otherwise the Azure storage account settings are used, as before.
    /// </remarks>
    public interface IIntegrationDataStoreEndpoint
    {
        /// <summary>
        /// Gets the absolute endpoint URI of the store (scheme, host and port).
        /// </summary>
        Uri Endpoint { get; }
    }
}
