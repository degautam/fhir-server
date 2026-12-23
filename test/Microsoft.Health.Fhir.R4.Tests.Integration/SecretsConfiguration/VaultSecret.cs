// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// One synthetic vault secret from <c>testdata/inputs/vault</c>.
    /// </summary>
    internal sealed record VaultSecret(string Name, bool Enabled, string Value, DateTimeOffset UpdatedOn)
    {
        public static VaultSecret From(JsonNode node)
        {
            return new VaultSecret(
                node["name"].GetValue<string>(),
                node["enabled"].GetValue<bool>(),
                node["value"].GetValue<string>(),
                DateTimeOffset.Parse(node["updatedOn"].GetValue<string>(), CultureInfo.InvariantCulture));
        }
    }
}
