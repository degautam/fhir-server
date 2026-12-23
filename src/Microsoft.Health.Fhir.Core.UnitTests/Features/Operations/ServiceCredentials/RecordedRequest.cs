// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Net.Http;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Operations.ServiceCredentials
{
    /// <summary>
    /// A request recorded by <see cref="SubstitutedTokenEndpoint"/>.
    /// </summary>
    internal sealed record RecordedRequest(HttpMethod Method, Uri Uri, string ContentType, IReadOnlyList<string> HeaderNames, IReadOnlyDictionary<string, string> Form);
}
