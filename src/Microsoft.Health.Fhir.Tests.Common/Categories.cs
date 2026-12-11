// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Microsoft.Health.Fhir.Tests.Common
{
    public static class Categories
    {
        public const string AnonymizedExport = nameof(AnonymizedExport);

        public const string AssemblyValidation = nameof(AssemblyValidation);

        public const string Audit = nameof(Audit);

        public const string Authorization = nameof(Authorization);

        public const string BackgroundJobs = nameof(BackgroundJobs);

        public const string BulkDelete = nameof(BulkDelete);

        public const string BulkUpdate = nameof(BulkUpdate);

        public const string Bundle = nameof(Bundle);

        public const string BundleTransaction = nameof(BundleTransaction);

        public const string BundleOrchestrator = nameof(BundleOrchestrator);

        public const string CompartmentSearch = nameof(CompartmentSearch);

        public const string ConditionalOperations = nameof(ConditionalOperations);

        /// <summary>
        /// Set of tests validating FHIR domain related logic.
        /// </summary>
        public const string Conformance = nameof(Conformance);

        public const string ConvertData = nameof(ConvertData);

        public const string Cors = nameof(Cors);

        public const string Create = nameof(Create);

        public const string CustomConvertData = nameof(CustomConvertData);

        public const string CustomHeaders = nameof(CustomHeaders);

        public const string CustomSearch = nameof(CustomSearch);

        public const string DataConversion = nameof(DataConversion);

        /// <summary>
        /// Set of tests validating data source functionalities (like, SQL, Cosmos, Storage Accounts).
        /// </summary>
        public const string DataSourceValidation = nameof(DataSourceValidation);

        public const string DomainLogicValidation = nameof(DomainLogicValidation);

        public const string Export = nameof(Export);

        public const string ExportDataValidation = nameof(ExportDataValidation);

        public const string ExportLongRunning = nameof(ExportLongRunning);

        public const string ExportData = nameof(ExportData);

        public const string Get = nameof(Get);

        public const string History = nameof(History);

        public const string Import = nameof(Import);

        public const string IndexAndReindex = nameof(IndexAndReindex);

        /// <summary>
        /// Sign-in with an OpenID Connect issuer other than Microsoft Entra ID (Keycloak on Azure Local): startup settings
        /// checks and discovery without an Entra ID fallback.
        /// </summary>
        public const string KeycloakAuthentication = nameof(KeycloakAuthentication);

        /// <summary>
        /// Marks tests that exercise the full reindex operation. Allows CI cosmos pipeline to skip them
        /// (kept SQL-only) without affecting other IndexAndReindex-tagged tests like BulkDelete or
        /// CustomSearchParam, which still validate reindex-adjacent behavior on cosmos.
        /// </summary>
        public const string ReindexOperation = nameof(ReindexOperation);

        public const string Logging = nameof(Logging);

        public const string MemberMatch = nameof(MemberMatch);

        public const string Operations = nameof(Operations);

        public const string Patch = nameof(Patch);

        public const string PatientEverything = nameof(PatientEverything);

        public const string Profiles = nameof(Profiles);

        public const string Schema = nameof(Schema);

        public const string Search = nameof(Search);

        public const string SecretsConfiguration = nameof(SecretsConfiguration);

        public const string Security = nameof(Security);

        public const string SearchParameterStatus = nameof(SearchParameterStatus);

        /// <summary>
        /// Set of tests validating serialization and deserialization logic.
        /// </summary>
        public const string Serialization = nameof(Serialization);

        /// <summary>
        /// Service credentials for Azure Local: the Keycloak service-account credential selected by IDENTITY_TOKEN_FILE,
        /// IDENTITY_CLIENT_ID and IDENTITY_TOKEN_ENDPOINT in place of the Azure managed identity, with no fallback.
        /// </summary>
        public const string ServiceCredentials = nameof(ServiceCredentials);

        public const string ServiceRuntimeState = nameof(ServiceRuntimeState);

        /// <summary>
        /// Object storage on Azure Local: the S3 implementation (SeaweedFS) of the export destination, the import integration
        /// data store and the anonymization configuration provider, selected by the CONNECTION_STORAGE_* settings, with no
        /// Azure Blob fallback.
        /// </summary>
        public const string S3ObjectStorage = nameof(S3ObjectStorage);

        public const string SmartOnFhir = nameof(SmartOnFhir);

        public const string Sort = nameof(Sort);

        /// <summary>
        /// Offline production-host SQL connection selection for Azure Local; no connection is opened.
        /// </summary>
        public const string SqlServerContainer = nameof(SqlServerContainer);

        /// <summary>
        /// Telemetry exporter selection for Azure Local: OpenTelemetry over OTLP (Telemetry__Exporter).
        /// </summary>
        public const string TelemetryOtlp = nameof(TelemetryOtlp);

        public const string Throttling = nameof(Throttling);

        public const string Validate = nameof(Validate);

        public const string Web = nameof(Web);

        public const string Xml = nameof(Xml);
    }
}
