# Walkthrough: Connecting the AFS-Explorer with OneDrive (Desktop and WebService)

## Abstract / motivation

The AFS-Explorer can mount a OneDrive (personal), a OneDrive for Business or a SharePoint document library as a regular
mount point (provider type `onedrive`). The access is done via **Microsoft Graph**. For this, Microsoft requires an
**app registration in Microsoft Entra ID** (formerly Azure AD). This document describes every click which is necessary -
from the empty Entra portal to a working mount - for both hosts:

- **Desktop** (`AFS-Explorer.exe`, WinForms + WebView2, trusted in-process host)
- **WebService** (`AFS-Explorer.WebService`, ASP.NET Core, administration protected via AuthTokenHandling)

### Why this way (differentiation)

| Aspect | AFS-Explorer approach | Typical alternatives |
|---|---|---|
| Login | OAuth **device code flow** - no redirect URI, no reachable callback, works for a headless server | Authorization code flow needs a public redirect URI per host |
| Secrets | Refresh token / client secret are stored **server-side**, encrypted (ASP.NET Data Protection, DPAPI) and **never** returned to the UI | Tokens in the browser / in config files |
| Mount definition | The mount only references a `ConnectionId` - no credentials inside the mount tree | Credentials per mount |
| Remote administration | A Desktop administrates a remote WebService through its `ujmw` mount (server-side forwarding, the bearer token never reaches the browser) | Separate admin portals |

## Overview of the whole chain

```
Entra ID app registration  -->  OneDrive connection (on the backend)  -->  'onedrive' mount (in a profile)
	(client id, tenant id,           (ConnectionId, Delegated/AppOnly,         (ConnectionId, DriveSelector,
	 public client flows,             device code login -> refresh token)        RootPath)
	 Graph permissions)
```

| # | Step | Desktop | WebService |
|---|---|---|---|
| 1 | Create the Entra app registration | required | required (same or own registration) |
| 2 | Make the administration reachable | nothing to do (trusted host) | configure token validation + obtain an admin JWT |
| 3 | Create the OneDrive connection + device code login | Mounts dialog, tab `Mounts` | Mounts dialog of a Desktop, tab `Mounts (@<backend name>)` |
| 4 | Create the `onedrive` mount | tab `Mounts` -> `Save mounts` | tab `Mounts (@<backend name>)` -> profile `default` -> `Save mounts of "default"` |

---

## Part 1: Entra ID app registration (every click)

> The portal layout changes from time to time. The click path below refers to the Microsoft Entra admin center
> (`https://entra.microsoft.com`). In the Azure portal (`https://portal.azure.com`) the same pages are reachable via
> **Microsoft Entra ID -> App registrations**.

### 1.1 Decide which accounts should be used

| You want to mount | "Supported account types" in the registration | `Tenant id` in the AFS connection |
|---|---|---|
| A personal OneDrive (outlook.com / live.com account) | *Accounts in any organizational directory ... and personal Microsoft accounts* | `consumers` (or `common`) |
| OneDrive for Business / SharePoint of **your** company | *Accounts in this organizational directory only (Single tenant)* | the **Directory (tenant) ID** (GUID) or the tenant domain |
| OneDrive for Business of several companies | *Accounts in any organizational directory (Multitenant)* | `organizations` |
| App-only access (no user login, e.g. `users/{upn}/drive`) | *Single tenant* | the **Directory (tenant) ID** (mandatory, `common`/`organizations`/`consumers` are rejected) |

### 1.2 Register the application

1. Open `https://entra.microsoft.com` and sign in (you need at least the role *Application Developer*; for the admin consent in 1.5 a *Cloud Application Administrator* or *Global Administrator*).
2. Left navigation: **Identity** -> **Applications** -> **App registrations**.
3. Click **+ New registration**.
4. **Name**: e.g. `AFS-Explorer`.
5. **Supported account types**: choose according to the table in 1.1.
6. **Redirect URI**: leave **empty** (the device code flow does not use a redirect URI).
7. Click **Register**.
8. On the **Overview** page copy:
	 - **Application (client) ID** -> later the field `Client id` (must be a GUID).
	 - **Directory (tenant) ID** -> later the field `Tenant id` (only for single tenant / app-only).

### 1.3 Allow the device code flow (public client flows)

The AFS-Explorer requests the device code **without a client secret** (public client). Without this switch the login fails
with `AADSTS7000218` (*"The request body must contain the following parameter: 'client_assertion' or 'client_secret'"*).

1. In the app registration: left navigation **Authentication**.
2. Scroll down to **Advanced settings**.
3. **Allow public client flows** -> set to **Yes**.
4. Click **Save** (top of the page).

> In the newer "Authentication (Preview)" page this switch is located on the tab **Settings** -> *Allow public client flows* -> **Enabled** -> **Save**.

### 1.4 API permissions for the delegated mode (default, recommended)

The AFS-Explorer requests these delegated scopes by default: `Files.ReadWrite.All User.Read offline_access`.

1. Left navigation: **API permissions**.
2. `User.Read` (Microsoft Graph, Delegated) is usually already present. If not, add it like below.
3. Click **+ Add a permission** -> **Microsoft Graph** -> **Delegated permissions**.
4. Search `Files` -> expand **Files** -> check **Files.ReadWrite.All**.
5. Search `offline_access` -> expand **OpenId permissions** -> check **offline_access**.
6. Click **Add permissions**.

### 1.5 Admin consent (work/school tenants)

Many company tenants do not allow users to consent to `Files.ReadWrite.All` themselves. Then the login ends with
*"Need admin approval"* (`AADSTS65001` / `AADSTS90094`).

1. **API permissions** -> click **Grant admin consent for <your tenant>**.
2. Confirm with **Yes**.
3. The column **Status** must show a green *Granted for <your tenant>* for every permission.

For personal Microsoft accounts no admin consent exists - the user consents during the first login.

### 1.6 Optional: app-only mode (no user, client credentials)

Only for work/school tenants. The backend then accesses drives without a signed-in user - so **every** drive of the
tenant is accessible. Use it only if you really need it.

1. **API permissions** -> **+ Add a permission** -> **Microsoft Graph** -> **Application permissions**.
2. Search `Files` -> check **Files.ReadWrite.All** (or for SharePoint only: `Sites.ReadWrite.All` / `Sites.Selected`).
3. **Add permissions**.
4. **Grant admin consent for <your tenant>** -> **Yes** (mandatory for application permissions).
5. Left navigation: **Certificates & secrets** -> tab **Client secrets** -> **+ New client secret**.
6. **Description**: e.g. `AFS-Explorer WebService`, **Expires**: choose a period -> **Add**.
7. Copy the **Value** immediately (NOT the *Secret ID*; the value is shown only once) -> later the field `Client secret`.

---

## Part 2A: Desktop

The Desktop host is trusted (in-process, not reachable via network) - the administration is available without a token.

1. Start `AFS-Explorer.exe`.
2. Click **⚙ Mounts** in the toolbar.
3. The first tab **Mounts** opens. Below the mount editor you find the section **Provider setup: OneDrive connections**.
	 (The section **Administration access** shows `This host: OK (<backend name>)` - if it shows an error, see troubleshooting.)
4. Click **+ Add connection** and fill in:

	 | Field | Value |
	|---|---|
	| `Display name` | free text, e.g. `My OneDrive` (required - this is what you choose later in the mount) |
	| `Client id` | the **Application (client) ID** from 1.2 ('8bff340d-8a45-4c7e-b5d2-8307c025793a'); the ⓘ next to the field opens this walkthrough |

	 Everything else is collapsed under **Advanced settings** and has suitable defaults:

	| Field | Default |
	|---|---|
	| `Auth mode` | `Delegated` |
	| `Tenant id` | `common` - see table 1.1 (`consumers`, `organizations`, `common` or tenant GUID) |
	| `Client secret` | empty (only for `AppOnly`) |
	| `Scopes` | `Files.ReadWrite.All User.Read offline_access` |

	 The technical connection id is generated internally (it is only shown as tooltip of the connection name).

5. Click **Save connection**. The connection appears with the status `NotAuthorized`.
6. Click **Login…** in the row of the connection. A box with a link (`https://microsoft.com/devicelogin`) and a code appears.
7. Click the code (copies it), click the link (the Desktop opens it in your **default browser**, because the Microsoft
	 login does not work inside the embedded WebView; you can also use any browser on another device), paste the code, click **Next**.
8. Sign in with the account **whose OneDrive should be used**, accept the requested permissions with **Accept**.
9. Back in the AFS-Explorer the box switches to `Succeeded: ...` automatically (polling), the status becomes `Authorized`.
10. Click **Test** -> the status line shows `Test OK: <drive description>`.
11. Scroll up to the mount editor of the tab **Mounts**, click **+ Add mount** and fill in:

		| Column / setting | Value |
		|---|---|
		| Mount path | e.g. `/OneDrive` |
		| Provider | `onedrive` (*OneDrive / SharePoint (Microsoft Graph)*) |
		| `ConnectionId` | choose the connection by its display name from the combobox (e.g. `My OneDrive`) |
		| `DriveSelector` | empty or `me/drive` (own drive); alternatives: `users/{upn}/drive`, `drives/{id}`, `sites/{id}/drive` |
		| `RootPath` | optional folder inside the drive, e.g. `Documents/Projects` |

12. Click **Save mounts**. The tree reloads and shows `/OneDrive`.

Storage (Desktop): `%APPDATA%\AFS-Explorer\onedrive-connections.json` (refresh token encrypted, key ring in
`%APPDATA%\AFS-Explorer\KeyRing`).

---

## Part 2B: WebService

The WebService is a non-trusted host: the administration (incl. OneDrive connections) is **only** reachable with a bearer
token containing the scope `API:AfsAdministration`. Without a configured token validation the administration is disabled
(fail closed).

> Important: the browser UI of the WebService itself does **not** send a bearer token. Therefore the OneDrive connection of
> a WebService is administrated **through a Desktop** (or any other AFS-Explorer host) that has the WebService mounted as
> `ujmw` mount. The host forwards the administration calls server-side incl. the `AuthorizationHeader` of the mount.

### 2B.1 Configure the WebService (`appsettings.json`)

```json
"AfsExplorer": {
	"MountStoreDirectory": "",
	"SecretStoreDirectory": "",
	"EnableOneDrive": true,
	"Administration": {
		"Enabled": true,
		"RequiredApiPermission": "AfsAdministration",
		"TokenValidation": {
			"ValidationMode": "LOCAL_JWT_VALIDATION",
			"JwtValidationKey": "<at least 32 characters, HS256 secret>",
			"ValidationEndpointUrl": ""
		}
	}
}
```

- `EnableOneDrive` must be `true` (otherwise the provider type `onedrive` and the connections do not exist).
- Alternatively `ValidationMode` = `OAUTH_INTROSPECTION_ENDPOINT` with `ValidationEndpointUrl` (an existing OAuth server).
- Start the WebService. The console must show:
	`AFS-Explorer: the backend administration is enabled (LOCAL_JWT_VALIDATION) on the UJMW route '/afs-explorer/api/repository' and requires the scope 'API:AfsAdministration'.`
	If it shows `... the backend administration is disabled ...`, the `TokenValidation` section is missing or invalid.

Storage (WebService): `<SecretStoreDirectory>` (default: `<MountStoreDirectory>\Secrets`, default
`<bin>\MountTrees\Secrets`) contains `onedrive-connections.json` and the `KeyRing` (DPAPI, machine scope on Windows).
Keep this directory when redeploying - otherwise the refresh tokens can not be decrypted anymore.

### 2B.2 Create the administration token (JWT)

For `LOCAL_JWT_VALIDATION` the token must be an **HS256** signed JWT with the `JwtValidationKey` as secret and contain:

| Claim | Value |
|---|---|
| `scope` | `API:AfsAdministration` (space separated, further scopes allowed) |
| `exp` | expiry (unix time) - expired tokens are rejected |
| `sub` | any subject, e.g. the admin's mail |

Any JWT tool works (e.g. an "online JWT builder" with algorithm HS256 and the key from `JwtValidationKey`).
Treat the token like a password.

### 2B.3 Mount the WebService in a Desktop (as `ujmw`)

1. Start the Desktop, click **⚙ Mounts**, tab **Mounts**, **+ Add mount**:

	 | Column / setting | Value |
	|---|---|
	| Mount path | e.g. `/Svc` |
	| Provider | `ujmw` |
	| `Url` | `http(s)://<host>:<port>/afs-explorer/api/repository` |
	| `AuthorizationHeader` | `Bearer <JWT from 2B.2>` (including the prefix `Bearer `) |

2. Click **Save mounts**.
3. Close and reopen **⚙ Mounts**. The section **Administration access** shows one line per `ujmw` mount:
	 - `/Svc (<url>): OK (<backend name>)` -> an additional tab **Mounts (@<backend name>)** appears.
	 - otherwise `/Svc (<url>): no access – <reason>` (see troubleshooting).

### 2B.4 Create the OneDrive connection on the WebService

1. Switch to the tab **Mounts (@<backend name>)**.
2. Section **Provider setup: OneDrive connections** -> **+ Add connection** -> fill in the fields as in Part 2A step 4.
	 (For `AppOnly`: `Auth mode` = `AppOnly`, `Tenant id` = tenant GUID, `Client secret` = the **Value** from 1.6.)
3. **Save connection**.
4. Delegated: click **Login…**, open `https://microsoft.com/devicelogin`, enter the code, sign in with the account whose
	 OneDrive the **WebService** should use, **Accept**. The status becomes `Authorized`.
	 The refresh token is stored on the **WebService** - the Desktop only shows the status.
5. Click **Test** (AppOnly: enter a drive selector like `users/someone@contoso.com/drive`) -> `Test OK: ...`.

### 2B.5 Create the `onedrive` mount on the WebService

1. In the tab **Mounts (@<backend name>)**, section **Mounts**: `Profile` = `default` (the WebService uses `default` for
	 unauthenticated browser users, otherwise the authenticated user name) -> **Load**.
2. **+ Add mount** -> Mount path `/OneDrive`, Provider `onedrive`, `ConnectionId` = your connection (combobox), `DriveSelector` empty or
	 `me/drive` (AppOnly: `users/{upn}/drive` or `sites/{id}/drive`), `RootPath` optional.
3. Click **Save mounts of "default"**.
4. Verify: open `http(s)://<host>:<port>/afs-explorer/` in a browser (shows `/OneDrive`) and in the Desktop below `/Svc/OneDrive`.

---

## Shared folders ("Shared with me")

Folders which other people shared with you are shown inside the mount as soon as they were added to your own drive
(OneDrive web: *Shared* -> folder -> **Add shortcut to My files**). Graph delivers them as `remoteItem` (a link into the
drive of the owner); the connector recognizes them as folders and addresses their content via
`drives/{driveId}/items/{itemId}` of the owner's drive. Deleting or renaming such a folder at its top level only affects
the link in your drive - never the original of the owner. Moving items between your drive and a shared folder is not
supported by Graph (copy instead).

## Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| Login: `AADSTS7000218` (client_assertion or client_secret) | public client flows disabled | 1.3: **Allow public client flows** = **Yes** |
| Login: `AADSTS700016` (application not found in the directory) | wrong client id or wrong tenant / account type | check `Client id`, `Tenant id` and "Supported account types" (1.1) |
| Login: `AADSTS50020` / `AADSTS50194` (user account ... does not exist in tenant / not multi-tenant) | `common`/`organizations` with a single tenant registration | use the tenant GUID as `Tenant id` |
| Login with personal account fails | registration does not allow personal accounts | 1.1: account type incl. *personal Microsoft accounts*, `Tenant id` = `consumers` |
| "Need admin approval" / `AADSTS65001` | user consent blocked in the tenant | 1.5: **Grant admin consent** |
| `Save connection`: "The client id must be a GUID." | Object ID or name entered | use **Application (client) ID** |
| `Save connection`: "The app-only mode requires a concrete tenant id" | `AppOnly` with `common`/`organizations`/`consumers` | use the tenant GUID |
| Status `Error: ... invalid_grant` after some time | refresh token revoked/expired (password change, 90 days inactivity, admin revocation) | **Login…** again |
| `Test` fails with 403 in AppOnly | application permission or admin consent missing | 1.6 steps 1-4 |
| Administration access: `HTTP 401` | `AuthorizationHeader` missing, without `Bearer `, wrong key or expired | 2B.2 / 2B.3 |
| Administration access: `HTTP 403` | token valid, but scope `API:AfsAdministration` missing | add the scope claim |
| Administration access: `HTTP 404` | administration disabled on the WebService or `Url` not `.../afs-explorer/api/repository` | 2B.1 console output, check `Url` |
| Administration access: `HTTP 502` / `HTTP 504` | WebService not reachable | start the WebService, check host/port/firewall |
| Provider `onedrive` not offered on the WebService | `EnableOneDrive` = `false` | 2B.1 |
| After redeploy all connections show `Error` | key ring lost | keep `SecretStoreDirectory`, otherwise login again |

## Requirements (summary)

| Requirement | Where |
|---|---|
| Entra app registration with **Allow public client flows = Yes** | 1.3 |
| Delegated Graph permissions `Files.ReadWrite.All`, `User.Read`, `offline_access` (+ admin consent if required) | 1.4, 1.5 |
| Application permission + client secret (only AppOnly) | 1.6 |
| WebService: `EnableOneDrive = true` and a validating `TokenValidation` | 2B.1 |
| WebService admin JWT (HS256, scope `API:AfsAdministration`, `exp`) | 2B.2 |
| Desktop `ujmw` mount with `AuthorizationHeader = Bearer <jwt>` | 2B.3 |
| Persistent `SecretStoreDirectory` (key ring) on the WebService | 2B.1 |

## Important artifacts (bottom-up)

| Artifact | Role |
|---|---|
| `AfsMicrosoftIdentityClient` (OneDriveConnector) | OAuth v2.0 endpoints of `https://login.microsoftonline.com/{tenant}/oauth2/v2.0/` (`devicecode`, `token`): device code, refresh token (rotation), client credentials (`https://graph.microsoft.com/.default`) |
| `AfsOneDriveConnector` | `IAfsRepository` on Microsoft Graph for one drive (`DriveSelector`, `RootPath`) |
| `AfsOneDriveConnectionManager` | server-side connections (`onedrive-connections.json`), encrypted secrets, pending device logins |
| `AfsOneDriveRepositoryProviderFactory` | provider type `onedrive`, settings `ConnectionId`, `DriveSelector`, `RootPath` |
| `IAfsBackendAdministrationService` | `GetOneDriveConnections`, `SaveOneDriveConnection`, `BeginOneDriveDeviceLogin`, `PollOneDriveDeviceLogin`, `TestOneDriveConnection`, `SignOutOneDriveConnection`, `DeleteOneDriveConnection` - on route `/afs-explorer/api/repository`, scope `API:AfsAdministration` |
| `mount-admin/{method}` endpoint | forwards administration calls to the backend of a `ujmw` mount incl. its `AuthorizationHeader` (server-side) |
