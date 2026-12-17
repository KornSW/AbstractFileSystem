# Quickstart: AFS-ProxyService as Windows service

This guide takes you from the build output to a **running Windows service** that has:

- a configured **administration key**, so that the AFS-Explorer Desktop can configure it remotely,
- **HTTPS** with a self-generated CA (and the CA certificate trusted on the clients),
- **configured connectors** (FTP/SFTP, Git, OneDrive) and mounts,
- **SFTP/SCP** access for standard clients.

Background and all settings in detail: [ssh-setup-howto.md](ssh-setup-howto.md) (SSH, users, host key, limits),
[afs-explorer.md](afs-explorer.md) (explorer, providers, remote connections),
[onedrive-setup-walkthrough.md](onedrive-setup-walkthrough.md) (Entra app registration for OneDrive).

## Overview

```
 AFS-Explorer Desktop  --(ujmw mount, HTTPS :5481, Bearer JWT)-->  +---------------------------+
																																		|  AFS-ProxyService         |
 Browser / AFS clients --(UJMW, HTTP :5480 / HTTPS :5481)-------->  |  (Windows service)        |--> local / FTP / SFTP /
																																		|  mounts + connections     |    Git / OneDrive / ujmw
 WinSCP, FileZilla, sftp, scp --(SSH :22)------------------------>  |  (one store for both)     |
																																		+---------------------------+
```

| What | Where it is configured |
|---|---|
| Allowlists, administration token validation (key), SSH users, certificate, ports | `appsettings.json` on the server (**only** there) |
| Mounts per profile, OneDrive / FTP / SFTP / Git connections | remotely from the AFS-Explorer Desktop (stored in the mount / secret store of the service) |

## Prerequisites

- Windows 10 / Windows Server 2016 or newer, **.NET 10 ASP.NET Core Runtime** (x64) installed on the server.
- An **elevated** PowerShell on the server (or append `--elevate` to the service commands).
- The AFS-Explorer Desktop on the admin workstation.
- Ports: `5480` (HTTP), `5481` (HTTPS), `22` (SSH) - adjustable, see step 3.

## Step 1: Deploy the files

1. Build the solution (`dotnet\AFS.sln`, configuration `Release`) or use an existing build. The output is in
	`dotnet\dist\AfsProxyService`.
2. Copy the **whole folder** (incl. `appsettings.json` and `Properties\launchSettings.json`) to the server, e.g.
	`C:\Program Files\AFS-ProxyService`.
3. Create a data directory outside the program folder, e.g. `C:\ProgramData\AFS-ProxyService`. Mounts, connections
	(encrypted secrets), the key ring and the SSH host key will be stored there - so updates of the program folder do not
	touch them.

## Step 2: Create the administration key

The administration key is the HS256 secret with which the service validates the admin tokens (JWT) of the Desktop.
Create a random key (PowerShell):

```powershell
$bytes = New-Object byte[] 48
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$key = [Convert]::ToBase64String($bytes)
$key
```

Keep `$key` secret (password manager). Anybody who knows it can create admin tokens.

## Step 3: Configure `appsettings.json`

Edit `C:\Program Files\AFS-ProxyService\appsettings.json` (only the relevant parts are shown):

```json
{
	"SelfHosting": {
		"Certificate": {
			"Mode": "AutoGenerate",
			"AdditionalHostNames": [ "afs.example.org" ],
			"CaName": "",
			"ServerCertificateValidityDays": 397,
			"ExportCaTo": ""
		}
	},
	"AfsExplorer": {
		"DisplayName": "AFS-ProxyService",
		"MountStoreDirectory": "C:\\ProgramData\\AFS-ProxyService\\MountTrees",
		"SecretStoreDirectory": "C:\\ProgramData\\AFS-ProxyService\\Secrets",
		"AllowedClients": "192.168.1.0/24; localhost",
		"AllowedLocalRoots": [ "D:\\Shares" ],
		"EnableOneDrive": true,
		"EnableFtp": true,
		"Administration": {
			"Enabled": true,
			"RequiredApiPermission": "AfsAdministration",
			"TokenValidation": {
				"ValidationMode": "LOCAL_JWT_VALIDATION",
				"JwtValidationKey": "<the key from step 2>",
				"ValidationEndpointUrl": ""
			}
		},
		"SshService": {
			"Enabled": true,
			"Port": 22,
			"AllowedClients": "",
			"Users": []
		}
	}
}
```

Notes:

- `AdditionalHostNames`: every DNS name under which clients reach the server **in addition** to the machine name, its
	FQDN and its IP addresses (those are added automatically). The HTTPS certificate is only valid for these names.
- `AllowedClients` restricts the HTTP/HTTPS endpoints (and SSH, if `SshService:AllowedClients` is empty). **Set it** for
	every server reachable from a network: the explorer UI and the repository endpoint of the profile `default` are not
	token protected - only the administration is. An invalid list stops the service at startup (fail closed).
- `AllowedLocalRoots`: only directories below these roots can be mounted with the `local` provider. Empty = unrestricted.
- Port 22 is often used by the Windows OpenSSH server (`sshd`). Use e.g. `2222` then.
- HTTP / HTTPS ports: `applicationUrl` of the profile `SelfHost` in `Properties\launchSettings.json`
	(default `https://*:5481;http://*:5480`).

## Step 4: Create the SSH users (optional, for SFTP/SCP)

```powershell
cd "C:\Program Files\AFS-ProxyService"
.\AFS-ProxyService.exe hash-password --pbkdf2
```

Enter the password twice and add the printed hash to `AfsExplorer:SshService:Users`:

```json
"Users": [
	{ "UserName": "alice", "PasswordHash": "PBKDF2-SHA256$310000$...$...", "Profile": "default", "ReadOnly": false }
]
```

`Profile` selects the mount tree the user sees. With `"default"` the SSH user sees the same tree as the HTTP endpoint;
empty means profile = user name (then configure the mounts for that profile in step 9). Public keys and token logins:
see [ssh-setup-howto.md](ssh-setup-howto.md).

## Step 5: Install and start the Windows service

```powershell
cd "C:\Program Files\AFS-ProxyService"
.\AFS-ProxyService.exe InstallService AFS-ProxyService "AFS-ProxyService" LaunchProfile=SelfHost --start
.\AFS-ProxyService.exe OpenFirewall
.\AFS-ProxyService.exe ServiceStatus
```

What happens:

- The service is registered (start type automatic, account `LocalSystem`) with the launch profile `SelfHost`
	(environment `Production`, URLs from `launchSettings.json`).
- Because the installation runs elevated, the **CA and the HTTPS server certificate are generated** (step 6).
- `OpenFirewall` creates a program based inbound rule - it covers HTTP, HTTPS **and** SSH.
- On the first start the service creates the key ring and the SSH host key in the `SecretStoreDirectory`.

Check: `http://<server>:5480/afs-explorer/` and `https://<server>:5481/afs-explorer/` (the latter after step 6) open the
explorer UI. The service log (warnings and errors) is in the Windows **Event Viewer** (Windows Logs / Application).

## Step 6: Get the CA certificate for HTTPS

With `"Mode": "AutoGenerate"` the service creates its **own CA** (10 years, restricted by name constraints to the host
names of this server) and an HTTPS server certificate signed by it. The CA is trusted on the server automatically
(`LocalMachine\Root`). **Every client must trust it once.**

The public CA certificate (no private key - safe to distribute) is available in two ways:

| Way | Location |
|---|---|
| File on the server | `AFS-ProxyService-RootCA.crt` next to the EXE (or in the directory `SelfHosting:Certificate:ExportCaTo`) |
| Download | `http://<server>:5480/ca.crt` (also via HTTPS, anonymous) |

The console output of `InstallService` also shows the CA subject (`AFS-ProxyService on <host> (local)`, or `CaName`),
its thumbprint and the file path.

Trust it on a **Windows client**:

```powershell
Invoke-WebRequest http://<server>:5480/ca.crt -OutFile "$env:TEMP\AFS-ProxyService-RootCA.crt"

# for all users of the machine (elevated):
Import-Certificate -FilePath "$env:TEMP\AFS-ProxyService-RootCA.crt" -CertStoreLocation Cert:\LocalMachine\Root
# or only for the current user (a confirmation dialog appears):
Import-Certificate -FilePath "$env:TEMP\AFS-ProxyService-RootCA.crt" -CertStoreLocation Cert:\CurrentUser\Root
```

Alternatives: double-click the `.crt` -> **Install certificate** -> store **Trusted Root Certification Authorities**;
`certutil -addstore -f Root AFS-ProxyService-RootCA.crt`; for many machines roll it out via **GPO**
(Computer Configuration / Windows Settings / Security Settings / Public Key Policies / Trusted Root Certification
Authorities).

Linux client: copy it to `/usr/local/share/ca-certificates/AFS-ProxyService-RootCA.crt` and run
`sudo update-ca-certificates`.

Test: `https://<server>:5481/afs-explorer/` opens in the browser without certificate warning (restart the browser after
the import).

Lifecycle:

- The server certificate is renewed automatically (30 days before expiry, or when host names / IP addresses changed) at
	the next service start.
- If the host names are no longer covered by the CA, the **CA is re-created** - clients then have to trust the new CA
	again (console/log: `WARNING: the CA must be re-created ...`).
- Alternatives to `AutoGenerate`: `"Mode": "Store"` (`StoreThumbprint` of an existing certificate in `LocalMachine\My`),
	`"File"` (`FilePath` + `FilePassword` of a `.pfx`), `"None"` (HTTP only, e.g. behind a reverse proxy).

## Step 7: Create the admin token (JWT) for the Desktop

The Desktop authenticates with an **HS256** JWT signed with the key from step 2. Required claims: `scope` =
`API:AfsAdministration`, `exp` (expiry), `sub` (any name, e.g. the admin's mail). PowerShell (works with Windows
PowerShell 5.1 and PowerShell 7):

```powershell
$key = "<the key from step 2>"
$days = 365
$subject = "admin@example.org"

function ConvertTo-B64Url([byte[]] $b) { [Convert]::ToBase64String($b).TrimEnd('=').Replace('+', '-').Replace('/', '_') }
$header  = ConvertTo-B64Url ([Text.Encoding]::UTF8.GetBytes('{"alg":"HS256","typ":"JWT"}'))
$exp     = [DateTimeOffset]::UtcNow.AddDays($days).ToUnixTimeSeconds()
$payload = ConvertTo-B64Url ([Text.Encoding]::UTF8.GetBytes("{""sub"":""$subject"",""scope"":""API:AfsAdministration"",""exp"":$exp}"))
$hmac    = New-Object Security.Cryptography.HMACSHA256 (, [Text.Encoding]::UTF8.GetBytes($key))
$sig     = ConvertTo-B64Url ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes("$header.$payload")))
"Bearer $header.$payload.$sig"
```

The printed line (`Bearer eyJ...`) is the value for the `AuthorizationHeader` in step 8. Treat it like a password. To
revoke all tokens, change `JwtValidationKey` and restart the service.

Quick check (expected: `200` and a list of provider types; without the header: `401`):

```powershell
Invoke-WebRequest https://<server>:5481/afs-explorer/api/repository/GetProviderTypes -Method Post -Body '{}' `
	-ContentType 'application/json' -Headers @{ Authorization = "Bearer <token>" } -UseBasicParsing
```

## Step 8: Connect the AFS-Explorer Desktop

1. Start the Desktop, click **⚙ Mounts**, tab **Mounts**, **+ Add mount**:

	| Setting | Value |
	|---|---|
	| Mount path | e.g. `/Proxy` |
	| Provider | `ujmw` |
	| `Url` | `https://<server>:5481/afs-explorer/api/repository` |
	| `AuthorizationHeader` | `Bearer eyJ...` from step 7 (incl. the prefix `Bearer `) |

2. **Save mounts**, close and reopen **⚙ Mounts**.
3. The section **Administration access** shows `/Proxy (<url>): OK (AFS-ProxyService)` and new tabs appear:
	**Mounts (@AFS-ProxyService)**, **OneDrive connections (@AFS-ProxyService)**, **FTP / SFTP connections (@AFS-ProxyService)**
	and **Git connections (@AFS-ProxyService)**. Everything in these tabs is stored **on the service**.

## Step 9: Configure connectors and mounts on the service

1. **Connections** (one tab per connector type, all with the suffix `(@AFS-ProxyService)`):
	- **FTP / SFTP connections**: host, port, user, password / key, optional FTPS - **Save**, **Test**.
	- **Git connections**: repository URL, branch, authentication (`Token` = PAT, `Bearer`, `Anonymous`), read-only,
		commit author - **Save**, **Test**. Details: [afs-explorer.md](afs-explorer.md#remote-connections-ftpftps-sftp-git).
	- **OneDrive connections**: requires an Entra app registration; follow
		[onedrive-setup-walkthrough.md](onedrive-setup-walkthrough.md) (part 2B.4: device login, the refresh token is stored on
		the service).

	Secrets are stored encrypted in the `SecretStoreDirectory` (Data Protection key ring, DPAPI machine scope).
2. **Mounts** (tab **Mounts (@AFS-ProxyService)**): `Profile` = `default` (HTTP endpoint and SSH users with `"Profile": "default"`) or the profile of an SSH
	user -> **Load** -> **+ Add mount**, e.g.:

	| Mount path | Provider | Settings |
	|---|---|---|
	| `/Shares` | `local` | `RootDirectory` = `D:\Shares\Team` (below `AllowedLocalRoots`) |
	| `/Ftp` | `ftp` / `sftp` | `ConnectionId` = the connection, `RootPath` optional |
	| `/Repo` | `git` | `ConnectionId` = the connection, `RootPath` optional |
	| `/OneDrive` | `onedrive` | `ConnectionId`, `DriveSelector` (`me/drive`, `users/{upn}/drive`, ...) |

3. **Save mounts of "default"**. The changes are effective immediately - for the HTTP endpoint and for new SSH logins.

## Step 10: Verify

- Desktop: `/Proxy` shows the configured mounts.
- Browser: `https://<server>:5481/afs-explorer/`.
- SFTP: `sftp -P 22 alice@<server>` or WinSCP / FileZilla (protocol **SFTP**). On the first connection compare the host
	key fingerprint with the log line `SSH host key ecdsa-sha2-nistp256 SHA256:...` (console run) - in service mode run
	`StopService`, start `AFS-ProxyService.exe LaunchProfile=SelfHost` once in a console to read it, then `StartService`.

## Operations

| Task | Command / action |
|---|---|
| Status / stop / start | `AFS-ProxyService.exe ServiceStatus` / `StopService` / `StartService` |
| Update | `StopService`, replace the program files (keep `appsettings.json`), `StartService` |
| Change security settings | edit `appsettings.json`, `StopService` + `StartService` |
| Backup | the whole data directory (`MountTrees`, `Secrets` incl. `KeyRing` and `ssh_host_ecdsa_key`) - they belong together |
| Uninstall | `AFS-ProxyService.exe UninstallService --remove-ca` (removes the service, the certificates and the CA), `CloseFirewall` |

## Troubleshooting

| Symptom | Cause / solution |
|---|---|
| Log: `HTTPS endpoints skipped (no certificate available ...)` | the certificate was never generated elevated - run `StopService`, `StartService` (the service runs as `LocalSystem`) or start once elevated |
| Browser / Desktop: certificate not trusted | the CA is not imported on the client (step 6), or the host name used is not in the certificate (add it to `AdditionalHostNames`, restart the service, re-import the CA if it was re-created) |
| Desktop: `no access – 401` | `AuthorizationHeader` missing / without `Bearer `, wrong key, token expired |
| Desktop: `no access – 403` | token valid, but the scope `API:AfsAdministration` is missing |
| Log: `the backend administration is disabled ...` | `TokenValidation` missing or `ValidationMode` not validating (step 3) |
| Connection refused / closed immediately | client IP not in `AllowedClients`, firewall (`OpenFirewall`), wrong port |
| Service does not start | invalid `AllowedClients`, SSH port in use (`sshd`), host key not decryptable (key ring missing) - see Event Viewer |
| SSH user sees an empty tree | the user's profile has no mounts - configure them for that profile (step 9) or set `"Profile": "default"` |

Known limitation: some SSH operational messages (failed logins, bans) are still written to the console only and are not
visible in service mode (backlog).
