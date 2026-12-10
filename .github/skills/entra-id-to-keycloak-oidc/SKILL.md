---
name: entra-id-to-keycloak-oidc
description: Migrate user sign-in in a .NET web API and browser app from Microsoft Entra ID (Microsoft.Identity.Web, AddMicrosoftIdentityWebApi, AddJwtBearer, MSAL.js) to Keycloak with Active Directory on Azure Local, using OpenID Connect with tokens that carry the same aud, scp, roles and oid claims, so that only settings change.
---

# Microsoft Entra ID to Keycloak for user sign-in on Azure Local

Entra ID sign-in needs the link to Azure. On Azure Local, Keycloak runs on site, reads users and groups
from Active Directory, and signs users in with OpenID Connect. When Keycloak issues the same claims as
Entra ID, apps written for Entra ID work against it with different settings only.

| | |
|---|---|
| Guide | [Microsoft Entra ID → Azure Local](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/entra-id/README.md) |
| Alternative | [Keycloak with Active Directory](https://github.com/Azure-Samples/portability-patterns-library/blob/main/resources/entra-id/alternatives/keycloak.md) |
| Recipe | None. Keycloak is a platform service; the Recipe Pack's `oauthIssuer` names its realm. |
| Portability class | `protocol-compatible` |
| Status | Draft. Based on the library's samples; not yet validated by a customer port. |

## When to use

Use this skill when the rulebook maps Microsoft Entra ID user sign-in to Keycloak, and the application
validates user access tokens (`AddMicrosoftIdentityWebApi`, `AddJwtBearer`) or signs users in from a
browser (MSAL.js).

For services that sign in as themselves, use `entra-workload-identity-to-keycloak` or
`azure-managed-identity-to-keycloak` instead.

## Inputs from the rulebook

- Whether the Azure path stays (both targets, the default) or is removed (Azure Local only).
- The claims the application reads: audience, scopes, roles, user ID, tenant ID, others.
- Whether the application calls Microsoft Graph.

## What carries over

- OpenID Connect and OAuth 2.0: authorization code flow with PKCE, bearer tokens, discovery.
- The claim names `aud`, `scp`, `roles` and `oid`, when Keycloak's protocol mappers issue them.
- `Microsoft.Identity.Web` and MSAL.js themselves. Only their settings change.
- Role checks in code (`RequireRole`, `[Authorize(Roles = ...)]`).

## Steps

1. **List what the application relies on.** Find where it validates tokens and what it reads from them:
   `aud`, `scp`, `roles`, `oid`, `tid`, `preferred_username`, groups, and calls to Microsoft Graph.
   Find where a browser app sets its authority.
2. **Read sign-in settings from configuration only.** The authority, audience, client ID, metadata
   address and browser scopes must come from configuration, not code. Move any hard-coded
   `login.microsoftonline.com` URL or tenant ID into configuration.
3. **Allow a metadata address.** Microsoft.Identity.Web appends `/v2.0` to an authority. For Keycloak,
   set `MetadataAddress` to `<realm URL>/.well-known/openid-configuration`. With `AddJwtBearer`, set
   `Authority` to the realm URL and accept the realm URL as the issuer.
4. **Keep claim names stable.** Set `MapInboundClaims = false` if the code reads short claim names, and
   `RoleClaimType = "roles"`. The roles and scopes come from Keycloak protocol mappers, set up by the
   platform team in the realm.
5. **Handle Entra-only claims.** Keycloak doesn't issue `tid`. If the application reads it, read the
   tenant from configuration instead, or ask the platform team for a hardcoded-claim mapper.
6. **Update a browser app.** In MSAL.js, set the authority to the realm URL, `protocolMode: "OIDC"`,
   and `knownAuthorities` to the Keycloak host, so MSAL doesn't check the authority against
   `login.microsoftonline.com`. Serve these values from configuration, for example a `config.json`
   endpoint, so one build runs on both targets.
7. **Replace Microsoft Graph calls** with another source, for example claims in the token, or the
   Keycloak Admin REST API. Graph isn't available on Azure Local. Record any that remain as gaps.
8. **Hand the realm requirements to the platform team:** the clients, client scopes, protocol mappers
   for `aud`, `scp`, `roles` and `oid`, and which Active Directory groups get which roles. Write them in
   the plan; don't create the realm from the application.
9. **Add tests** (see [Verification](#verification)).

## Concept map

| Entra ID | Keycloak | |
|---|---|---|
| Tenant | Realm | |
| Authority `https://login.microsoftonline.com/<tenant>/v2.0` | `https://<keycloak>/realms/<realm>` | Give Microsoft.Identity.Web the metadata address too. |
| App registration for an API, scope | Confidential client, client scope with the same name | |
| App registration for a browser app | Public client, standard flow with PKCE | |
| App roles assigned to users or groups | Realm roles granted to groups from Active Directory, mapped into `roles` | |
| Claims `aud`, `scp`, `roles`, `oid` | Protocol mappers with the same claim names | |
| `tid` | Not issued | Use configuration, or a hardcoded-claim mapper. |
| Conditional Access, MFA | Authentication flows with one-time passwords or WebAuthn | No device, location or risk policies. |
| Microsoft Graph | Keycloak Admin REST API | A different API |

## Configuration

Keep the application's existing settings section, for example `AzureAd` for Microsoft.Identity.Web, and
set different values on Azure Local:

| Setting | On Azure Local |
|---|---|
| `Authority` or `Instance` and `TenantId` | The realm URL, `https://<keycloak>/realms/<realm>` |
| `MetadataAddress` | `<realm URL>/.well-known/openid-configuration` |
| `ClientId`, `Audience` | The API's client ID in the realm |
| Browser app authority | The realm URL |
| Browser app `knownAuthorities` | The Keycloak host |
| Browser app scope | The client scope, for example `api://<api>/access_as_user` |

The Recipe Pack's `oauthIssuer` is the realm URL. Trust Keycloak's certificate through `SSL_CERT_FILE`,
which the Recipe Pack sets.

## Sample code

```csharp
// Microsoft.Identity.Web: unchanged code, different settings.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("AzureAd"));
```

```csharp
// AddJwtBearer against any OpenID Connect issuer.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = authority;
        if (!string.IsNullOrWhiteSpace(metadataAddress))
        {
            options.MetadataAddress = metadataAddress;
        }

        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuers = [authority.TrimEnd('/'), authority.TrimEnd('/') + "/"],
            ValidAudiences = [audience, $"api://{audience}"],
            RoleClaimType = "roles",
        };
    });
```

```js
// MSAL.js against Keycloak.
const msal = new msal.PublicClientApplication({
  auth: {
    clientId: config.clientId,
    authority: config.authority,          // https://<keycloak>/realms/<realm>
    knownAuthorities: [config.knownAuthority],
    protocolMode: "OIDC",
    redirectUri: window.location.origin,
  },
});
```

The Order Management sample's API uses `AddMicrosoftIdentityWebApi` unchanged
([Program.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Api/Program.cs)),
and its inventory service uses `AddJwtBearer`
([InventoryAuthentication.cs](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/src/OrderManagement.Inventory/InventoryAuthentication.cs)).
Its realm is [realm.json](https://github.com/Azure-Samples/portability-patterns-library/blob/main/samples/OrderManagementApp/infra/azurelocal/keycloak/realm.json).

## Don't

- Don't turn off issuer, audience or signature validation to make a token pass.
- Don't accept tokens from both Entra ID and Keycloak at once unless the rulebook asks for it.
- Don't hard-code a realm URL, client ID or secret.
- Don't change the role or scope names the application checks. Keycloak issues the same names.

## Verification

- `dotnet build` succeeds, and existing tests pass.
- Tests with tokens signed by a test key cover: a valid token is accepted; a wrong audience, wrong
  issuer, expired token and missing role are refused.
- An integration test against Keycloak in a container with a test realm gets a token and calls a
  protected endpoint. Report it as unverified if no container runtime is available.
- No `login.microsoftonline.com` URL or tenant ID is hard-coded.

## Known limitations

- No Conditional Access policies based on device, location or risk.
- No Microsoft Graph.
- Keycloak doesn't issue `tid`.
- The site runs Keycloak: its database, backups, certificates and signing keys.
