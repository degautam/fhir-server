// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Linq;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    /// <summary>
    /// A production <see cref="S3ObjectStore"/> (real AWS SDK client, created by <see cref="S3ObjectStore.CreateClient"/>)
    /// whose HTTP transport is an <see cref="InMemoryS3Handler"/>. Synthetic values only; the host is in the reserved
    /// <c>.test</c> domain.
    /// </summary>
    internal sealed class S3TestStore : IDisposable
    {
        public const string Host = "seaweedfs.unit.test";
        public const string Endpoint = "https://seaweedfs.unit.test:8333";
        public const string Bucket = "fhir.exports";

        public S3TestStore(bool createBucket = true)
        {
            AccessKeyId = "BASELINE-SENTINEL-AKID-" + Guid.NewGuid().ToString("N");
            SecretAccessKey = "BASELINE-SENTINEL-SECRET-" + Guid.NewGuid().ToString("N");
            Handler = createBucket ? new InMemoryS3Handler(Host, Bucket) : new InMemoryS3Handler(Host);
            Options = S3ObjectStorageOptions.Create(Endpoint, Bucket, AccessKeyId, SecretAccessKey);
            Store = new S3ObjectStore(Options, S3ObjectStore.CreateClient(Options, new InMemoryS3Handler.Factory(Handler)));
        }

        public string AccessKeyId { get; }

        public string SecretAccessKey { get; }

        public InMemoryS3Handler Handler { get; }

        public S3ObjectStorageOptions Options { get; }

        public S3ObjectStore Store { get; }

        public Uri ObjectUri(string escapedKey) => new Uri($"{Endpoint}/{Bucket}/{escapedKey}");

        /// <summary>
        /// Asserts that every request was signed with Signature V4 for the access key, and that the secret key never
        /// appears in a URL or header.
        /// </summary>
        public void AssertSignedWithoutSecret()
        {
            foreach (InMemoryS3Handler.RecordedRequest request in Handler.Requests)
            {
                Xunit.Assert.StartsWith($"AWS4-HMAC-SHA256 Credential={AccessKeyId}/", request.Authorization, StringComparison.Ordinal);
                Xunit.Assert.DoesNotContain(SecretAccessKey, request.Uri.OriginalString, StringComparison.Ordinal);
                Xunit.Assert.DoesNotContain(request.HeaderValues, value => value.Contains(SecretAccessKey, StringComparison.Ordinal));
                Xunit.Assert.Equal(Host, request.Uri.Host);
                Xunit.Assert.Equal(8333, request.Uri.Port);
            }

            Xunit.Assert.True(Handler.Requests.Any());
        }

        public void Dispose()
        {
            Store.Dispose();
            Handler.Dispose();
        }
    }
}
