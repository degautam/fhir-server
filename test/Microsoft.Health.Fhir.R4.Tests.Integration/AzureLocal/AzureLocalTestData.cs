// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Reads the frozen test data of the Azure Local ports 2-7 (<c>.github/modernize/azure-local-r4-remaining-ports/test-cases/testdata</c>),
    /// linked unchanged into the test output under <c>AzureLocal/testdata</c> (rule R12).
    /// </summary>
    internal static class AzureLocalTestData
    {
        private static readonly Regex Placeholder = new(@"\{\{(?<kind>[A-Z_]+):(?<name>[^}]+)\}\}", RegexOptions.Compiled);

        public static string Root { get; } = Path.Combine(AppContext.BaseDirectory, "AzureLocal", "testdata");

        public static string PathOf(string relativePath)
        {
            string path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Frozen baseline file '{relativePath}' is missing from the test output.", path);
            }

            return path;
        }

        public static JsonObject Load(string relativePath)
        {
            return JsonNode.Parse(File.ReadAllText(PathOf(relativePath))).AsObject();
        }

        /// <summary>
        /// Applies a named overlay of an overlay file: the overlay's <c>baseFile</c> first (its <c>unset</c>, then <c>set</c>),
        /// then the overlay's own <c>unset</c> and <c>set</c> lists, in that order. Returns the base file's command line.
        /// </summary>
        public static string[] ApplyOverlay(ProcessEnvironmentScope environment, string overlaysFile, string overlayName, SentinelValues sentinels)
        {
            JsonObject overlay = Load(overlaysFile)["overlays"]?[overlayName]?.AsObject()
                ?? throw new InvalidOperationException($"Overlay '{overlayName}' is not defined in '{overlaysFile}'.");

            var commandLine = new List<string>();
            if (overlay["baseFile"] is JsonValue baseFile)
            {
                string[] reference = baseFile.GetValue<string>().Split('#', 2);
                if (reference.Length == 2)
                {
                    commandLine.AddRange(ApplyOverlay(environment, reference[0], reference[1], sentinels));
                }
                else
                {
                    commandLine.AddRange(ApplyBaseFile(environment, reference[0], sentinels));
                }
            }

            ApplyEnvironmentSection(environment, overlay["environment"] as JsonObject, sentinels);
            return commandLine.ToArray();
        }

        /// <summary>
        /// Applies a base configuration file (<c>configuration/*.base.env.json</c>) directly: its <c>unset</c> list, then its <c>set</c>
        /// values, in that order. Returns the file's command line.
        /// </summary>
        public static string[] ApplyBaseFile(ProcessEnvironmentScope environment, string baseFile, SentinelValues sentinels)
        {
            JsonObject baseConfiguration = Load(baseFile);
            ApplyEnvironmentSection(environment, baseConfiguration["environment"] as JsonObject, sentinels);
            return ReadStrings(baseConfiguration["commandLine"]).ToArray();
        }

        public static IReadOnlyList<string> ReadStrings(JsonNode node)
        {
            return node is JsonArray array ? array.Select(n => n.GetValue<string>()).ToList() : Array.Empty<string>();
        }

        /// <summary>
        /// Resolves every <c>{{RANDOM:&lt;n&gt;}}</c> (and every placeholder kind registered on <paramref name="sentinels"/>) in <paramref name="value"/>.
        /// </summary>
        public static string ResolvePlaceholders(string value, SentinelValues sentinels)
        {
            return Resolve(value, sentinels);
        }

        private static void ApplyEnvironmentSection(ProcessEnvironmentScope environment, JsonObject section, SentinelValues sentinels)
        {
            if (section == null)
            {
                return;
            }

            foreach (string name in ReadStrings(section["unset"]))
            {
                environment.Unset(name);
            }

            if (section["set"] is JsonObject set)
            {
                foreach (KeyValuePair<string, JsonNode> pair in set)
                {
                    environment.Set(pair.Key, Resolve(pair.Value?.GetValue<string>(), sentinels));
                }
            }
        }

        private static string Resolve(string value, SentinelValues sentinels)
        {
            if (value == null)
            {
                return null;
            }

            return Placeholder.Replace(value, match => match.Groups["kind"].Value switch
            {
                "RANDOM" => sentinels.Get(match.Groups["name"].Value),

                // Other kinds (for example TC-MI's {{TEMP_FILE:<n>}}) resolve only when the test registered them; otherwise fail loudly
                // instead of passing a literal placeholder.
                string kind => sentinels.TryResolve(kind, match.Groups["name"].Value, out string resolved)
                    ? resolved
                    : throw new NotSupportedException($"Placeholder kind '{kind}' is not supported by this loader."),
            });
        }

        /// <summary>
        /// The <c>{{RANDOM:&lt;n&gt;}}</c> values of one test: <c>BASELINE-SENTINEL-&lt;n&gt;-&lt;32 hex&gt;</c>, generated in memory (rule R12),
        /// never written to disk or logs.
        /// </summary>
        internal sealed class SentinelValues
        {
            private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);
            private readonly ConcurrentDictionary<string, Func<string, string>> _kinds = new(StringComparer.Ordinal);

            public IReadOnlyCollection<string> All => _values.Values.ToList();

            public string Get(string name)
            {
                return _values.GetOrAdd(name, n => $"BASELINE-SENTINEL-{n}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}");
            }

            /// <summary>
            /// Registers a resolver for another placeholder kind of rule R12 (for example <c>TEMP_FILE</c>) for this test only.
            /// </summary>
            public void RegisterKind(string kind, Func<string, string> resolve)
            {
                _kinds[kind] = resolve;
            }

            public bool TryResolve(string kind, string name, out string value)
            {
                if (_kinds.TryGetValue(kind, out Func<string, string> resolve))
                {
                    value = resolve(name);
                    return true;
                }

                value = null;
                return false;
            }
        }
    }
}
