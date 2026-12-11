// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Microsoft.Health.Fhir.Tests.Integration.AzureLocal
{
    /// <summary>
    /// Synthetic stand-ins for files the platform mounts into the container (<c>testdata/inputs/credentials/mounted-files.json</c>, rule R12):
    /// <c>{{TEMP_FILE:&lt;n&gt;}}</c> is a file created in a per-test temporary directory with the entry's content (placeholders resolved in
    /// memory), and <c>{{TEMP_PATH_NOT_CREATED:&lt;n&gt;}}</c> is a path in that directory that is never created. The file name is the entry
    /// name, so a disclosure check for the name also covers the path. The directory and its files are deleted on disposal.
    /// </summary>
    internal sealed class MountedFiles : IDisposable
    {
        public const string MountedFilesFile = "inputs/credentials/mounted-files.json";

        private readonly AzureLocalTestData.SentinelValues _sentinels;
        private readonly JsonObject _definitions;
        private readonly ConcurrentQueue<string> _contents = new();

        public MountedFiles(AzureLocalTestData.SentinelValues sentinels)
        {
            _sentinels = sentinels;
            _definitions = AzureLocalTestData.Load(MountedFilesFile)["files"].AsObject();
            Directory = Path.Combine(Path.GetTempPath(), "fhir-azlocal-mi-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);

            sentinels.RegisterKind("TEMP_FILE", Create);
            sentinels.RegisterKind("TEMP_PATH_NOT_CREATED", PathNotCreated);
        }

        public string Directory { get; }

        /// <summary>
        /// Gets the content of every file written in this test (the client assertions), for disclosure checks (rule R5).
        /// </summary>
        public IReadOnlyCollection<string> WrittenContents => _contents.ToList();

        public string PathOf(string name)
        {
            return Path.Combine(Directory, name);
        }

        /// <summary>
        /// Gets the current content of the named file.
        /// </summary>
        public string ContentOf(string name)
        {
            return File.ReadAllText(PathOf(name));
        }

        /// <summary>
        /// Overwrites the named file with <paramref name="content"/> (placeholders resolved), as a Kubernetes token rotation does.
        /// </summary>
        public string Overwrite(string name, string content)
        {
            string resolved = AzureLocalTestData.ResolvePlaceholders(content, _sentinels);
            File.WriteAllText(PathOf(name), resolved);
            _contents.Enqueue(resolved);
            return resolved;
        }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
                // Already gone.
            }
        }

        private string Create(string name)
        {
            string path = PathOf(name);
            if (!File.Exists(path))
            {
                string content = Definition(name)["content"]?.GetValue<string>()
                    ?? throw new InvalidOperationException($"Mounted file '{name}' has no content in '{MountedFilesFile}'.");
                Overwrite(name, content);
            }

            return path;
        }

        private string PathNotCreated(string name)
        {
            // The entry must exist and state that no content is created.
            Assert(Definition(name)["content"] == null, $"Mounted file '{name}' is not a not-created path in '{MountedFilesFile}'.");
            string path = PathOf(name);
            Assert(!File.Exists(path), $"Path for '{name}' unexpectedly exists.");
            return path;
        }

        private JsonObject Definition(string name)
        {
            return _definitions[name]?.AsObject() ?? throw new InvalidOperationException($"Mounted file '{name}' is not defined in '{MountedFilesFile}'.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
