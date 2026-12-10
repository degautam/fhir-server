// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Microsoft.Health.Fhir.Tests.Integration.SecretsConfiguration
{
    /// <summary>
    /// Reads the frozen 001-setupBaseline test data (linked unchanged into the test output, rule R12).
    /// </summary>
    internal static class BaselineTestData
    {
        public static string Root { get; } = Path.Combine(AppContext.BaseDirectory, "SecretsConfiguration", "testdata");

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
        /// Applies a configuration input file to the environment scope: its <c>baseFile</c> first, then its own
        /// <c>unset</c> and <c>set</c> lists. Returns the combined command line.
        /// </summary>
        public static string[] ApplyEnvironmentFile(ProcessEnvironmentScope environment, string relativePath, IReadOnlyDictionary<string, string> placeholders = null)
        {
            JsonObject file = Load(relativePath);
            var commandLine = new List<string>();

            if (file["baseFile"] is JsonValue baseFile)
            {
                commandLine.AddRange(ApplyEnvironmentFile(environment, baseFile.GetValue<string>(), placeholders));
            }

            ApplyEnvironmentSection(environment, file["environment"] as JsonObject, placeholders);
            commandLine.AddRange(ReadStrings(file["commandLine"]));

            return commandLine.ToArray();
        }

        /// <summary>
        /// Applies an <c>environment</c> section (<c>unset</c> list, then <c>set</c> map).
        /// </summary>
        public static void ApplyEnvironmentSection(ProcessEnvironmentScope environment, JsonObject section, IReadOnlyDictionary<string, string> placeholders = null)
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
                    string value = pair.Value?.GetValue<string>();
                    if (value != null && placeholders != null && placeholders.TryGetValue(pair.Key, out string replacement) && value.StartsWith('<'))
                    {
                        value = replacement;
                    }

                    environment.Set(pair.Key, value);
                }
            }
        }

        public static IReadOnlyList<string> ReadStrings(JsonNode node)
        {
            return node is JsonArray array ? array.Select(n => n.GetValue<string>()).ToList() : Array.Empty<string>();
        }

        /// <summary>
        /// Reads a vault input file. <c>baseFile</c> + <c>replace</c> (vault v2) is resolved by name.
        /// </summary>
        public static IReadOnlyList<VaultSecret> LoadVaultSecrets(string relativePath)
        {
            JsonObject file = Load(relativePath);
            var secrets = new List<VaultSecret>();

            if (file["baseFile"] is JsonValue baseFile)
            {
                secrets.AddRange(LoadVaultSecrets(baseFile.GetValue<string>()));
            }

            foreach (JsonNode node in (file["secrets"] as JsonArray) ?? new JsonArray())
            {
                secrets.Add(VaultSecret.From(node));
            }

            foreach (JsonNode node in (file["replace"] as JsonArray) ?? new JsonArray())
            {
                VaultSecret replacement = VaultSecret.From(node);
                int index = secrets.FindIndex(s => s.Name == replacement.Name);
                if (index < 0)
                {
                    secrets.Add(replacement);
                }
                else
                {
                    secrets[index] = replacement;
                }
            }

            return secrets;
        }
    }
}
