# Authentication
This article goes through the authentication settings for the FHIR server and how to make use of it in development and test scenarios.

## Authentication Settings
The current authentication settings exposed in configuration are the following:
```json
"FhirServer" : {
    "Security": {
        "Enabled":  true,
        "Authentication": {
            "Audience": "fhir-api",
            "Authority": "https://localhost:44348"
        }
    }
}
```
|Element|Description|
|---|---|
|Enabled|Whether or not the server has any security enabled.|
|Authentication:Audience|Identifies the recipient that the token is intended for. In this context it should be set to something representing the FHIR API itself.|
|Authentication:Authority|The issuer of the jwt token.|

## Keycloak with Active Directory (Azure Local)

On Azure Local the server signs users in through the site's Keycloak, which reads users and groups from Active
Directory. Only settings change; set them as environment variables and leave the committed `appsettings.json`
(the Azure defaults) unchanged:

|Environment variable|Value on Azure Local|
|---|---|
|`FhirServer__Security__Authentication__Authority`|The realm URL, `https://<keycloak>/realms/<realm>`.|
|`FhirServer__Security__Authentication__Audience`|The FHIR API's client ID in the realm.|
|`FhirServer__Security__EnableAadSmartOnFhirProxy`|`false`. The AAD SMART on FHIR proxy works with Microsoft Entra ID only.|
|`SSL_CERT_FILE`|The site CA bundle (set by the Azure Local Recipe Pack), so Keycloak's certificate is trusted. Certificate validation stays on.|

Authentication and authorization stay enabled, and tokens are validated as for Entra ID: signature from the realm's
discovery document and JWKS, issuer, audience and lifetime. When security is enabled and the authority isn't a
Microsoft Entra ID authority, the server fails at startup if the authority isn't an absolute `https` URI or the audience
is missing; the message names the setting, not its value. If the realm's discovery document can't be read, the server
doesn't fall back to Entra ID URLs: `/.well-known/smart-configuration` answers `503` and the capability statement lists
the OAuth service without endpoint URIs.

The platform team sets up the realm; the server doesn't create it:

- A client for the FHIR API (its client ID is the audience), public clients with the standard flow and PKCE (`S256`)
  for SMART apps, and the client credentials grant for service clients.
- Protocol mappers that put the same claims in the access token as Entra ID does: `aud` (the API's client ID),
  `roles` (realm roles named as in `roles.json`), `oid` (a stable user ID), `scope` (SMART scopes as client scopes) and
  `fhirUser`; optionally `patient` for patient launch context. Keycloak doesn't issue `tid`; the server doesn't read it.
- Active Directory groups (LDAP user federation) granted the realm roles.

## Service credentials on Azure Local

On Azure the server calls other services with its managed identity (`ManagedIdentityCredential`, and
`DefaultAzureCredential` as the injected `TokenCredential`). Managed identities need the link to Azure, so on Azure Local
each call uses what the called service accepts:

|Called service|Azure|Azure Local|
|---|---|---|
|The application's own services (through `IAccessTokenProvider` and the injected `TokenCredential`)|Managed identity|Keycloak service-account token, selected by the three variables below|
|Export, import and anonymization storage|Managed identity (`StorageAccountUri`)|S3 access keys from a Kubernetes Secret (object storage port)|
|SQL Server|`Authentication=ActiveDirectoryMSI`|SQL login from a Kubernetes Secret (SQL port)|
|Secrets (Key Vault)|Managed identity|Kubernetes Secrets as environment variables; `KeyVault__Endpoint` unset|
|Cosmos DB, Azure Container Registry, Azure OpenAI|Managed identity|Turned off (`DataStore=SqlServer`, `FhirServer__Operations__ConvertData__Enabled=false`, `FhirServer__CoreFeatures__VectorSearch__Enabled=false`)|

The Azure Local Recipe Pack sets these variables on every container:

|Environment variable|Value on Azure Local|
|---|---|
|`IDENTITY_TOKEN_FILE`|The projected Kubernetes service-account token, sent as the client assertion. It's read again for every token request, so rotation needs no restart.|
|`IDENTITY_CLIENT_ID`|The Keycloak client the server signs in as.|
|`IDENTITY_TOKEN_ENDPOINT`|The realm's token endpoint, `https://<keycloak>/realms/<realm>/protocol/openid-connect/token`.|

When all three are set, the server requests tokens with the client credentials grant and the service-account token as a
signed JWT client assertion, and no managed-identity or default Azure credential stays registered. A requested resource
`<uri>/.default` is sent as the scope `<uri>`. When only some are set, the server fails at startup naming each missing
variable; the token endpoint must be an absolute `https` URI. When none is set, the Azure credentials are unchanged.
Failures are reported to the caller; the server doesn't fall back to another credential, and it never logs tokens, the
assertion, the client ID or the endpoint. Storage and SQL never receive this token.

The platform team sets up, in the realm: a confidential client (`IDENTITY_CLIENT_ID`) with a service account and
"Signed JWT" client authentication that trusts the cluster's service-account token issuer; the client roles the called
services check; and, for each called service, a client scope named by its resource URI with an audience mapper. On Azure
Local today none of the server's token consumers is turned on (ACR, Cosmos DB and Azure OpenAI are off), so no client
scope is needed yet.

## SMART patient context

[Patient-level SMART scopes](https://hl7.org/fhir/smart-app-launch/scopes-and-launch-context.html#patient-specific-scopes)
authorize access for one patient, not for the logged-in practitioner's compartment.
For a token with `patient/` scopes (including the supported legacy forms such as
`patient.all.read`), the authenticated `patient` claim selects the Patient
compartment. Its value must be a single FHIR resource id, not a resource reference
or URL, and must satisfy the server's resource id length policy. Duplicate or
invalid patient claims are rejected with a `400 Bad Request` OperationOutcome.
The patient context must come from the authenticated token, not request headers
or query parameters.

For compatibility, when the `patient` claim is absent, an existing `fhirUser`
(or `extension_fhirUser`) identifying a Patient continues to select that patient's
compartment. A Practitioner identity without a patient context is rejected for
patient scopes, even when `ErrorOnMissingFhirUserClaim` is disabled, unless the
practitioner fallback described below is enabled. A valid
`patient` claim takes precedence over `fhirUser` and does not require that identity
claim to be present. Rejecting previously accepted practitioner fallback or invalid
patient context is an intentional security-related behavior change. `user/` and
`system/` scope behavior is unchanged.

### Practitioner fallback for patient scopes

Some identity providers return the launch patient only in the token response and
cannot add it to the access token. The server then has no patient to bind a
patient scope to. Deployments that must accept such tokens can set
`FhirServer:CoreFeatures:EnableSmartPatientScopePractitionerFallback`
to `true`. The default is `false`.

When the setting is enabled, a token with patient scopes, a Practitioner-valued
`fhirUser` (or `extension_fhirUser`) and no `patient` claim is authorized as if
its scopes were user-level. Access is limited to the practitioner's compartment
and to the resource types, permissions and search restrictions of the scopes.

This grants more than the SMART specification intends for a patient scope: the
application can read every patient in the practitioner's compartment, not only
the patient selected at launch. Enable it only when that is acceptable.

The setting changes nothing else. A valid `patient` claim still selects that
patient's compartment, and a Patient-valued `fhirUser` still selects that patient.
A duplicate or invalid `patient` claim, a missing `fhirUser`, and a `fhirUser` that
is neither a Patient nor a Practitioner are still rejected.

## SMART compartment reference identity

SMART compartment authorization requires references to identify the compartment root on this FHIR server. A relative reference such as `Patient/123` and an absolute reference to the same Patient under this server's FHIR base URL establish the same membership. An absolute reference to a different FHIR base does not establish local compartment membership, even when its resource type and ID match. This applies to searches, direct reads, and conditionally patient-assigned Devices when the SMART Device restriction is enabled.

This follows [FHIR reference identity](https://hl7.org/fhir/R4/references.html#literal). Ordinary reference-search matching is unchanged; compartment authorization additionally requires a local reference.

## Development Identity Provider
For the F5 experience and test environments, an in-process identity provider is included that can act as the authentication provider for the FHIR API. 

### Enabling DevelopmentIdentityProvider
To enable the development identity provider, add the following code to your app configuration:

```csharp
builder.AddDevelopmentAuthEnvironmentIfConfigured(configurationRoot);
```

`configurationRoot` object should had key "TestAuthEnvironment:FilePath" pointing to [TestAuthEnvironment.json](https://github.com/microsoft/fhir-server/blob/main/testauthenvironment.json) location.

The code above, along with the `TestAuthEnvironment.json` file will configure and start the identity provider for use by the FHIR API.

### TestAuthEnvironment.json
The `testauthenvironment.json` file located in the root directory holds the configuration used for the server. **This file is meant only for local and test environments.** The items represented in this file include the roles available for the API as well as users and client applications that have access to the API. During the F5 experience and local testing, the password/secret for both users and client applications is the same as the id of the item. 

### Authenticating using built in IdentityServer
To obtain a token issue the following command.
```
POST /connect/token HTTP/1.1
Host: https://localhost:44348
Content-Type: application/x-www-form-urlencoded

client_id=globalAdminServicePrincipal&client_secret=globalAdminServicePrincipal&grant_type=client_credentials&scope=fhir-api
```

To authenticate with the FHIR API take the `access_token` from the previous command and attach it as an `Authorization` header with the syntax: `Bearer {access_token}`.

Example token response
```json
{
    "access_token": "eyJhbGciOiJSUzI1NiIsImtpZCI6Ijc4YWJlMDM0OGEyNDg4NzU0MmUwOGJjNTg3YWFjY2Q4IiwidHlwIjoiSldUIn0.eyJuYmYiOjE1MjM1NTQ3OTQsImV4cCI6MTUyMzU1ODM5NCwiaXNzIjoiaHR0cDovL2xvY2FsaG9zdDo1MzcyNyIsImF1ZCI6WyJodHRwOi8vbG9jYWxob3N0OjUzNzI3L3Jlc291cmNlcyIsImZoaXItYXBpIl0sImNsaWVudF9pZCI6Imtub3duLWNsaWVudC1pZCIsInNjb3BlIjpbImZoaXItYXBpIl19.pZWIWy3RdDHp5zgcYs8bb9VrxIHXbYu8LolC3YTy6xWsPxMoPUQwbAltYmC6WDXFiDygpsC5ofkGlR4BH0Bt1FMvFWqFYhPcOOKvBqLLc055EHZfTcNcmiUUf4y4KRuQFqWZsH_HrfWwykSGVio2OnYcQvytrbjAi_EzHf2vrHJUHX2JFY4A_F6WpJbQiI1hUVEOd7h1jfmAptWlNGwNRbCF2Wd1Hf_Hodym8mEOKQz21VHdvNJ_B-owPMvLjalV5Nrvpv0yC9Ly5YablrkzB583eHwQNSA7A4ZMm49O8MWv8kUwwF5TF0lJJDyyw3ruqmPWCM-058chenU0rtCsPQ",
    "expires_in": 3600,
    "token_type": "Bearer",
    "scope": "fhir-api"
}
```

Example Authorization header

```
Authorization: Bearer eyJhbGciOiJSUzI1NiIsImtpZCI6Ijc4YWJlMDM0OGEyNDg4NzU0MmUwOGJjNTg3YWFjY2Q4IiwidHlwIjoiSldUIn0.eyJuYmYiOjE1MjM1NTQ3OTQsImV4cCI6MTUyMzU1ODM5NCwiaXNzIjoiaHR0cDovL2xvY2FsaG9zdDo1MzcyNyIsImF1ZCI6WyJodHRwOi8vbG9jYWxob3N0OjUzNzI3L3Jlc291cmNlcyIsImZoaXItYXBpIl0sImNsaWVudF9pZCI6Imtub3duLWNsaWVudC1pZCIsInNjb3BlIjpbImZoaXItYXBpIl19.pZWIWy3RdDHp5zgcYs8bb9VrxIHXbYu8LolC3YTy6xWsPxMoPUQwbAltYmC6WDXFiDygpsC5ofkGlR4BH0Bt1FMvFWqFYhPcOOKvBqLLc055EHZfTcNcmiUUf4y4KRuQFqWZsH_HrfWwykSGVio2OnYcQvytrbjAi_EzHf2vrHJUHX2JFY4A_F6WpJbQiI1hUVEOd7h1jfmAptWlNGwNRbCF2Wd1Hf_Hodym8mEOKQz21VHdvNJ_B-owPMvLjalV5Nrvpv0yC9Ly5YablrkzB583eHwQNSA7A4ZMm49O8MWv8kUwwF5TF0lJJDyyw3ruqmPWCM-058chenU0rtCsPQ
```
