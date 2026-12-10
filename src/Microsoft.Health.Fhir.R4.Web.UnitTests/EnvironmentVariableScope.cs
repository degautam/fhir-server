// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;

namespace Microsoft.Health.Fhir.Web.UnitTests
{
    /// <summary>
    /// Sets process environment variables for one test and restores their previous values on dispose.
    /// Tests use unique variable names, so they don't affect tests that run in parallel.
    /// </summary>
    internal sealed class EnvironmentVariableScope : IDisposable
    {
        private readonly Dictionary<string, string> _originalValues = new(StringComparer.OrdinalIgnoreCase);

        public void Set(string name, string value)
        {
            if (!_originalValues.ContainsKey(name))
            {
                _originalValues[name] = Environment.GetEnvironmentVariable(name);
            }

            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose()
        {
            foreach (KeyValuePair<string, string> original in _originalValues)
            {
                Environment.SetEnvironmentVariable(original.Key, original.Value);
            }
        }
    }
}
