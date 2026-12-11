// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Xunit;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Non-parallel collection for every case that mutates the process environment (rule R6) or reads the process-wide tripwire.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class SecretsConfigurationCollection
    {
        public const string Name = "SecretsConfiguration (process environment)";
    }
}
