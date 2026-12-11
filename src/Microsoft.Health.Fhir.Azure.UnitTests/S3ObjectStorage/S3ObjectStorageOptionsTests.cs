// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.Azure.S3ObjectStorage;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Azure.UnitTests.S3ObjectStorage
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.S3ObjectStorage)]
    public class S3ObjectStorageOptionsTests
    {
        private const string Endpoint = "https://seaweedfs.unit.test:8333";
        private const string Bucket = "fhir.exports";
        private const string AccessKeyId = "BASELINE-SENTINEL-AKID";
        private const string SecretAccessKey = "BASELINE-SENTINEL-SECRET";

        [Fact]
        public void GivenNoStorageConnectionSetting_WhenReading_ThenNullIsReturnedSoAzureBlobStorageStaysSelected()
        {
            Assert.Null(S3ObjectStorageOptions.Read(Build()));
        }

        [Fact]
        public void GivenNoStorageConnectionSettingAndAzureStorage_WhenReading_ThenNullIsReturned()
        {
            Assert.Null(S3ObjectStorageOptions.Read(Build(("FhirServer:Operations:Export:StorageAccountUri", "https://account.blob.core.windows.net"))));
        }

        [Fact]
        public void GivenAllStorageConnectionSettings_WhenReading_ThenTheOptionsHoldTheValuesWithoutShowingTheKeys()
        {
            S3ObjectStorageOptions options = S3ObjectStorageOptions.Read(Build(
                ("CONNECTION_STORAGE_ENDPOINT", " " + Endpoint + "/ "),
                ("CONNECTION_STORAGE_CONTAINERNAME", Bucket),
                ("CONNECTION_STORAGE_ACCESSKEYID", AccessKeyId),
                ("CONNECTION_STORAGE_SECRETACCESSKEY", SecretAccessKey)));

            Assert.NotNull(options);
            Assert.Equal(new Uri(Endpoint), options.Endpoint);
            Assert.Equal(Bucket, options.BucketName);
            Assert.Equal(AccessKeyId, options.AccessKeyId);
            Assert.Equal(SecretAccessKey, options.SecretAccessKey);
            Assert.DoesNotContain("BASELINE-SENTINEL", options.ToString(), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("CONNECTION_STORAGE_ENDPOINT")]
        [InlineData("CONNECTION_STORAGE_CONTAINERNAME")]
        [InlineData("CONNECTION_STORAGE_ACCESSKEYID")]
        [InlineData("CONNECTION_STORAGE_SECRETACCESSKEY")]
        public void GivenOneStorageConnectionSettingMissing_WhenReading_ThenStartupFailsNamingItWithoutAnyValue(string missing)
        {
            var settings = new List<(string, string)>
            {
                ("CONNECTION_STORAGE_ENDPOINT", Endpoint),
                ("CONNECTION_STORAGE_CONTAINERNAME", Bucket),
                ("CONNECTION_STORAGE_ACCESSKEYID", AccessKeyId),
                ("CONNECTION_STORAGE_SECRETACCESSKEY", SecretAccessKey),
            };
            settings.RemoveAll(s => s.Item1 == missing);

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => S3ObjectStorageOptions.Read(Build(settings.ToArray())));

            Assert.Contains($"these settings are missing or empty: '{missing}'", exception.Message, StringComparison.Ordinal);
            AssertNoValue(exception.Message);
        }

        [Theory]
        [InlineData("http://seaweedfs.unit.test:8333")]
        [InlineData("https://seaweedfs.unit.test:8333/s3")]
        [InlineData("https://user:pass@seaweedfs.unit.test:8333")]
        [InlineData("https://seaweedfs.unit.test:8333/?x=1")]
        [InlineData("seaweedfs.unit.test:8333")]
        public void GivenAnUnusableEndpoint_WhenReading_ThenStartupFailsNamingTheSettingWithoutItsValue(string endpoint)
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => S3ObjectStorageOptions.Create(endpoint, Bucket, AccessKeyId, SecretAccessKey));

            Assert.Contains("CONNECTION_STORAGE_ENDPOINT", exception.Message, StringComparison.Ordinal);
            AssertNoValue(exception.Message);
        }

        [Theory]
        [InlineData("ab")]
        [InlineData("Fhir.Exports")]
        [InlineData("fhir_exports")]
        [InlineData("-fhir")]
        [InlineData("fhir..exports")]
        public void GivenAnInvalidBucketName_WhenReading_ThenStartupFailsNamingTheSetting(string bucket)
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => S3ObjectStorageOptions.Create(Endpoint, bucket, AccessKeyId, SecretAccessKey));

            Assert.Contains("CONNECTION_STORAGE_CONTAINERNAME", exception.Message, StringComparison.Ordinal);
            AssertNoValue(exception.Message);
        }

        [Theory]
        [InlineData("FhirServer:Operations:Export:StorageAccountUri", "https://baselinestorage.blob.core.windows.net")]
        [InlineData("FhirServer:Operations:Export:StorageAccountConnection", "DefaultEndpointsProtocol=https;AccountName=baselinestorage;AccountKey=BASELINE-SENTINEL-KEY")]
        [InlineData("FhirServer:Operations:IntegrationDataStore:StorageAccountUri", "https://baselinestorage.blob.core.windows.net")]
        [InlineData("FhirServer:Operations:IntegrationDataStore:StorageAccountConnection", "DefaultEndpointsProtocol=https;AccountName=baselinestorage;AccountKey=BASELINE-SENTINEL-KEY")]
        public void GivenS3AndAzureStorageSettings_WhenReading_ThenStartupFailsNamingBothWithoutAnyValue(string azureSetting, string azureValue)
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => S3ObjectStorageOptions.Read(Build(
                ("CONNECTION_STORAGE_ENDPOINT", Endpoint),
                ("CONNECTION_STORAGE_CONTAINERNAME", Bucket),
                ("CONNECTION_STORAGE_ACCESSKEYID", AccessKeyId),
                ("CONNECTION_STORAGE_SECRETACCESSKEY", SecretAccessKey),
                (azureSetting, azureValue))));

            Assert.Contains("CONNECTION_STORAGE_ENDPOINT", exception.Message, StringComparison.Ordinal);
            Assert.Contains(azureSetting, exception.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("baselinestorage", exception.Message, StringComparison.Ordinal);
            AssertNoValue(exception.Message);
        }

        [Fact]
        public void GivenOnlyAKeyWithoutAnEndpoint_WhenReading_ThenStartupFailsInsteadOfFallingBackToAzure()
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => S3ObjectStorageOptions.Read(Build(("CONNECTION_STORAGE_ACCESSKEYID", AccessKeyId))));

            Assert.Contains("CONNECTION_STORAGE_ENDPOINT", exception.Message, StringComparison.Ordinal);
            AssertNoValue(exception.Message);
        }

        private static void AssertNoValue(string message)
        {
            Assert.DoesNotContain("BASELINE-SENTINEL", message, StringComparison.Ordinal);
            Assert.DoesNotContain("seaweedfs.unit.test", message, StringComparison.Ordinal);
            Assert.DoesNotContain("user:pass", message, StringComparison.Ordinal);
        }

        private static IConfiguration Build(params (string Key, string Value)[] settings)
        {
            var values = new Dictionary<string, string>();
            foreach ((string key, string value) in settings)
            {
                values[key] = value;
            }

            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }
    }
}
