// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using EnsureThat;
using Microsoft.Extensions.Configuration;
using Microsoft.Health.Fhir.Core.Features.Operations;

namespace Microsoft.Health.Fhir.Azure.S3ObjectStorage
{
    /// <summary>
    /// The S3-compatible object store (SeaweedFS on Azure Local) used for <c>$export</c>, <c>$import</c> and anonymization
    /// configuration instead of Azure Blob Storage.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The values come from the Radius connection named <c>storage</c>, which the platform gives the container as
    /// <c>CONNECTION_STORAGE_ENDPOINT</c>, <c>CONNECTION_STORAGE_CONTAINERNAME</c> (the bucket),
    /// <c>CONNECTION_STORAGE_ACCESSKEYID</c> and <c>CONNECTION_STORAGE_SECRETACCESSKEY</c> (the keys come from a Kubernetes
    /// Secret). When none of them is set the Azure Blob Storage implementation is used, exactly as before.
    /// </para>
    /// <para>
    /// Error messages name the settings but never echo their values, and <see cref="ToString"/> never shows the keys.
    /// </para>
    /// </remarks>
    public sealed class S3ObjectStorageOptions : IIntegrationDataStoreEndpoint
    {
        /// <summary>
        /// The HTTPS endpoint of the S3 store.
        /// </summary>
        public const string EndpointSettingName = "CONNECTION_STORAGE_ENDPOINT";

        /// <summary>
        /// The bucket that holds every export, import and anonymization object.
        /// </summary>
        public const string BucketSettingName = "CONNECTION_STORAGE_CONTAINERNAME";

        /// <summary>
        /// The S3 access key ID.
        /// </summary>
        public const string AccessKeyIdSettingName = "CONNECTION_STORAGE_ACCESSKEYID";

        /// <summary>
        /// The S3 secret access key.
        /// </summary>
        public const string SecretAccessKeySettingName = "CONNECTION_STORAGE_SECRETACCESSKEY";

        private static readonly string[] AzureStorageSettingNames =
        {
            "FhirServer:Operations:Export:StorageAccountUri",
            "FhirServer:Operations:Export:StorageAccountConnection",
            "FhirServer:Operations:IntegrationDataStore:StorageAccountUri",
            "FhirServer:Operations:IntegrationDataStore:StorageAccountConnection",
        };

        private S3ObjectStorageOptions(Uri endpoint, string bucketName, string accessKeyId, string secretAccessKey)
        {
            Endpoint = endpoint;
            BucketName = bucketName;
            AccessKeyId = accessKeyId;
            SecretAccessKey = secretAccessKey;
        }

        /// <summary>
        /// Gets the endpoint of the S3 store: an absolute <c>https</c> URI with scheme, host and optional port only.
        /// </summary>
        public Uri Endpoint { get; }

        /// <summary>
        /// Gets the bucket name.
        /// </summary>
        public string BucketName { get; }

        internal string AccessKeyId { get; }

        internal string SecretAccessKey { get; }

        /// <summary>
        /// Creates validated options.
        /// </summary>
        /// <param name="endpoint">The value of <c>CONNECTION_STORAGE_ENDPOINT</c>.</param>
        /// <param name="bucketName">The value of <c>CONNECTION_STORAGE_CONTAINERNAME</c>.</param>
        /// <param name="accessKeyId">The value of <c>CONNECTION_STORAGE_ACCESSKEYID</c>.</param>
        /// <param name="secretAccessKey">The value of <c>CONNECTION_STORAGE_SECRETACCESSKEY</c>.</param>
        /// <returns>The options.</returns>
        /// <exception cref="InvalidOperationException">A value is missing, empty or not usable.</exception>
        public static S3ObjectStorageOptions Create(string endpoint, string bucketName, string accessKeyId, string secretAccessKey)
        {
            var missing = new List<string>();
            AddIfMissing(missing, endpoint, EndpointSettingName);
            AddIfMissing(missing, bucketName, BucketSettingName);
            AddIfMissing(missing, accessKeyId, AccessKeyIdSettingName);
            AddIfMissing(missing, secretAccessKey, SecretAccessKeySettingName);

            if (missing.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The S3 object store needs '{EndpointSettingName}', '{BucketSettingName}', '{AccessKeyIdSettingName}' and '{SecretAccessKeySettingName}' together, but these settings are missing or empty: '{string.Join("', '", missing)}'. Set all four (the Radius connection 'storage' and its Kubernetes Secret provide them), or none of them to keep Azure Blob Storage.");
            }

            if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri endpointUri)
                || endpointUri.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrEmpty(endpointUri.Host)
                || !string.IsNullOrEmpty(endpointUri.UserInfo)
                || endpointUri.AbsolutePath != "/"
                || !string.IsNullOrEmpty(endpointUri.Query)
                || !string.IsNullOrEmpty(endpointUri.Fragment))
            {
                throw new InvalidOperationException(
                    $"The setting '{EndpointSettingName}' must be an absolute https URI of the S3 store with a host and an optional port only (no path, query or user information). The store's certificate is validated against the trusted CAs, which include the site CA given by 'SSL_CERT_FILE'.");
            }

            string bucket = bucketName.Trim();
            if (!IsValidBucketName(bucket))
            {
                throw new InvalidOperationException(
                    $"The setting '{BucketSettingName}' must be a valid S3 bucket name: 3 to 63 lower-case letters, digits, dots or hyphens, starting and ending with a letter or digit.");
            }

            return new S3ObjectStorageOptions(new Uri(endpointUri.GetLeftPart(UriPartial.Authority)), bucket, accessKeyId.Trim(), secretAccessKey.Trim());
        }

        /// <summary>
        /// Reads the S3 object store settings from configuration.
        /// </summary>
        /// <param name="configuration">The application configuration (environment variables included).</param>
        /// <returns>The options, or <c>null</c> when none of the four settings is set (Azure Blob Storage, the default).</returns>
        /// <exception cref="InvalidOperationException">
        /// Only some of the settings are set, a value is not usable, or an Azure storage account is configured as well.
        /// </exception>
        public static S3ObjectStorageOptions Read(IConfiguration configuration)
        {
            EnsureArg.IsNotNull(configuration, nameof(configuration));

            string endpoint = configuration[EndpointSettingName];
            string bucketName = configuration[BucketSettingName];
            string accessKeyId = configuration[AccessKeyIdSettingName];
            string secretAccessKey = configuration[SecretAccessKeySettingName];

            if (string.IsNullOrWhiteSpace(endpoint)
                && string.IsNullOrWhiteSpace(bucketName)
                && string.IsNullOrWhiteSpace(accessKeyId)
                && string.IsNullOrWhiteSpace(secretAccessKey))
            {
                return null;
            }

            string[] azureSettings = AzureStorageSettingNames.Where(name => !string.IsNullOrWhiteSpace(configuration[name])).ToArray();
            if (azureSettings.Length > 0)
            {
                throw new InvalidOperationException(
                    $"Both the S3 object store ('{EndpointSettingName}' and the other 'CONNECTION_STORAGE_*' settings) and Azure storage ('{string.Join("', '", azureSettings)}') are configured. Configure only one: remove the Azure storage settings on Azure Local, or the 'CONNECTION_STORAGE_*' settings on Azure.");
            }

            return Create(endpoint, bucketName, accessKeyId, secretAccessKey);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            // Never show the keys.
            return nameof(S3ObjectStorageOptions);
        }

        private static void AddIfMissing(List<string> missing, string value, string settingName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                missing.Add(settingName);
            }
        }

        private static bool IsValidBucketName(string name)
        {
            if (name.Length < 3 || name.Length > 63 || !IsLowerLetterOrDigit(name[0]) || !IsLowerLetterOrDigit(name[^1]))
            {
                return false;
            }

            return name.All(c => IsLowerLetterOrDigit(c) || c == '.' || c == '-')
                && !name.Contains("..", StringComparison.Ordinal);
        }

        private static bool IsLowerLetterOrDigit(char c)
        {
            return char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c);
        }
    }
}
