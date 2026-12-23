// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Simulates Kubernetes Secret delivery (<c>containerEnvFromSecrets</c>) through the process environment (rule R6).
    /// Snapshots the whole process environment on creation and restores it exactly on <see cref="RestoreAndVerify"/>.
    /// </summary>
    internal sealed class ProcessEnvironmentScope
    {
        private static readonly StringComparer NameComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        private readonly Dictionary<string, string> _snapshot;
        private bool _restored;

        public ProcessEnvironmentScope()
        {
            _snapshot = Capture();
        }

        public IReadOnlyDictionary<string, string> Snapshot => _snapshot;

        public void Set(string name, string value)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Unset(string name)
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        /// <summary>
        /// Restores the snapshot, then throws if the process environment differs from it (same names, same values).
        /// </summary>
        public void RestoreAndVerify()
        {
            if (_restored)
            {
                return;
            }

            _restored = true;

            Dictionary<string, string> current = Capture();
            foreach (string name in current.Keys.Where(name => !_snapshot.ContainsKey(name)).ToList())
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            foreach (KeyValuePair<string, string> pair in _snapshot)
            {
                if (!current.TryGetValue(pair.Key, out string value) || !string.Equals(value, pair.Value, StringComparison.Ordinal))
                {
                    Environment.SetEnvironmentVariable(pair.Key, pair.Value);
                }
            }

            List<string> differences = Differences(_snapshot, Capture());
            if (differences.Count > 0)
            {
                // Names only; values are never reported.
                throw new InvalidOperationException($"The process environment was not restored. Differing variables: {string.Join(", ", differences)}.");
            }
        }

        public static List<string> Differences(IReadOnlyDictionary<string, string> expected, IReadOnlyDictionary<string, string> actual)
        {
            var names = new HashSet<string>(expected.Keys, NameComparer);
            names.UnionWith(actual.Keys);

            return names
                .Where(name => !expected.TryGetValue(name, out string e) || !actual.TryGetValue(name, out string a) || !string.Equals(e, a, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
        }

        public static Dictionary<string, string> Capture()
        {
            var result = new Dictionary<string, string>(NameComparer);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                result[(string)entry.Key] = (string)entry.Value;
            }

            return result;
        }
    }
}
