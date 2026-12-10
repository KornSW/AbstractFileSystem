# How-to: Setting up the AFS-Explorer SSH service (SFTP/SCP)

## Abstract and motivation

`AFS-Explorer.SshService` is a console application that publishes the AFS mount trees through **SSH**. Users connect
with the file transfer client they already use (FileZilla, WinSCP, Cyberduck, Total Commander, `sftp`, `scp`, `sshfs`)
and see the virtual mount tree of their profile. No AFS client component has to be installed.

The service is deployed **next to** the `AFS-Explorer.WebService` (same directory, same `appsettings.json`). It reads the
same mount store, secret store, profiles and provider connections (local, `ujmw`, OneDrive). Instead of HTTP it opens an
SSH server that offers exactly two things: the **SFTP subsystem** and **SCP**. There is no shell, no command execution
and no forwarding.

Because the endpoint is meant to be internet-facing, the service has an IP allowlist that is checked before the SSH
handshake, brute-force protection, session limits, timeouts and a persistent, encrypted host key.

## Why this approach (compared with alternatives)

| Alternative | Drawback | AFS-Explorer.SshService |
|---|---|---|
| OS OpenSSH with `ForceCommand internal-sftp` | publishes real OS directories only; virtual mounts (OneDrive, remote AFS hosts) need a FUSE layer; OS user accounts required | publishes the **virtual** AFS tree, users are configured in `appsettings.json` |
| Commercial SSH/SFTP server libraries | license costs | MIT transport (`Microsoft.DevTunnels.Ssh`), own SFTP v3/SCP implementation |
| AFS client component (`ujmw` mount) | requires the AFS-Explorer desktop or an AFS host on the client | any standard SFTP/SCP client works |
| Plain FTP server | unencrypted or complex FTPS certificate handling | always encrypted SSH, single port, simple host-key pinning |

## Getting started (minimal setup)

### Step 1: Deploy

Copy the build output of `AbstractFileSystem.Explorer.SshService` (`AFS-Explorer.SshService.exe` and its dependencies)
into the directory of the WebService, or into its own directory with its own `appsettings.json`. The service needs
**write access** to its secret directory (see "Host key").

### Step 2: Create a password hash

```
AFS-Explorer.SshService.exe hash-password
```

The command asks for the password twice (hidden input) and prints a line such as
`SHA256$5e884898da28047151d0e56f8dc6292773603d0d6aabbdd62a11ef721d1542d8`. For a more robust hash use:

```
AFS-Explorer.SshService.exe hash-password --pbkdf2
```

The password can also be passed as an argument (`hash-password <password>`), but then it ends up in the shell history.

The hash only protects the password **at rest in the configuration file**. At login the client sends the plain
password inside the already encrypted SSH channel. The service hashes it and compares the result with the configured
value in constant time.

### Step 3: Configure a user

```json
{
	"AfsExplorer": {
		"DefaultMountPoints": [
			{
				"MountPath": "/Data",
				"ProviderType": "local",
				"IsReadOnly": false,
				"Settings": { "RootDirectory": "D:\\Shares\\Data" }
			}
		],
		"AllowedLocalRoots": [ "D:\\Shares" ],
		"SshService": {
			"Enabled": true,
			"Port": 22,
			"Users": [
				{
					"UserName": "alice",
					"PasswordHash": "SHA256$5e884898da28047151d0e56f8dc6292773603d0d6aabbdd62a11ef721d1542d8",
					"Profile": "",
					"ReadOnly": false
				}
			]
		}
	}
}
```

- `Profile` empty means that the profile name equals the user name. The user sees the mount tree of this profile. A
	profile without its own mount tree gets the `DefaultMountPoints`.
- Always set `AllowedLocalRoots` for services. With an empty list, `local` mounts are unrestricted.

### Step 4: Start

```
AFS-Explorer.SshService.exe
```

Expected console output on the first start:

```
AFS-Explorer.SshService: a new host key has been generated: ...\MountTrees\Secrets\ssh_host_ecdsa_key
AFS-Explorer.SshService: host key ecdsa-sha2-nistp256 SHA256:Xy7...
AFS-Explorer.SshService: listening on 0.0.0.0:22 (SFTP + SCP). Press Ctrl+C to stop.
```

Write down the `SHA256:...` fingerprint. It identifies the server.

If port 22 is already in use (on Windows often by the OS OpenSSH server `sshd`), choose another port:

```
AFS-Explorer.SshService.exe --AfsExplorer:SshService:Port=2222
```

### Step 5: Connect with a client

| Client | Setting |
|---|---|
| FileZilla | Protocol **SFTP - SSH File Transfer Protocol**, host, port, user `alice`, password |
| WinSCP | File protocol **SFTP** (the default). Do **not** choose SCP (see "Known limitations") |
| Cyberduck | **SFTP (SSH File Transfer Protocol)** |
| OpenSSH | `sftp -P 2222 alice@host` or `scp -P 2222 file.txt alice@host:/Data/` |

On the first connection the client shows the server fingerprint and asks whether it should be trusted. Compare it with
the console output from step 4. Afterwards the client remembers the key.

## The host key (no manual setup required)

The host key is generated **automatically** on the first start. There is nothing to prepare.

| Aspect | Behavior |
|---|---|
| Location | `HostKeyFile`, default `<SecretStoreDirectory>\ssh_host_ecdsa_key`. `SecretStoreDirectory` defaults to `<MountStoreDirectory>\Secrets`, which defaults to `<bin>\MountTrees\Secrets`. Environment variables (`%VAR%`) are expanded. |
| Algorithm | `ecdsa-sha2-nistp256` (the transport library does not support `ssh-ed25519`) |
| Protection | stored as encrypted PKCS#8 with ASP.NET Data Protection. The key ring lives in `<SecretStoreDirectory>\KeyRing`. On Windows the key ring itself is protected with DPAPI (machine scope). |
| Subsequent starts | the key is loaded. The fingerprint is printed on every start. |
| Failure | if the file exists but cannot be decrypted (key ring missing, other machine), the service **stops with an error** instead of silently creating a new key. A silent key change would make clients warn about a possible man-in-the-middle attack, or, worse, train users to ignore that warning. |

### Operational rules

- **Back up together:** `ssh_host_ecdsa_key` and the `KeyRing` directory belong together. The host key file alone is
	useless.
- **Same key ring as the WebService:** the service uses the application name of the WebService for Data Protection.
	If both use the same `SecretStoreDirectory`, the SSH service can also decrypt the OneDrive connections of the
	WebService. Keep this directory when redeploying.
- **Moving to another Windows machine:** DPAPI binds the key ring to the machine, so the key cannot be moved. Delete
	`ssh_host_ecdsa_key`; a new key is generated on the next start. Clients will warn once about the changed key; tell
	users the new fingerprint. Importing an existing key (e.g. for a cluster with a shared identity) is not supported
	yet.
- **Linux:** DPAPI is not available, so the key ring is stored unencrypted. Restrict the directory to the service
	account (`chmod 700` on the directory, `chmod 600` on the files). The service does not set these permissions itself.
- **Intentional key rotation:** stop the service, delete `ssh_host_ecdsa_key`, start the service and distribute the new
	fingerprint.

## Advanced configuration

### Complete settings example

```json
{
	"AfsExplorer": {
		"MountStoreDirectory": "D:\\AfsData\\MountTrees",
		"SecretStoreDirectory": "D:\\AfsData\\Secrets",
		"EnableOneDrive": true,
		"AllowedClients": "",
		"AllowedLocalRoots": [ "D:\\Shares" ],
		"SshService": {
			"Enabled": true,
			"ListenAddress": "0.0.0.0",
			"Port": 22,
			"HostKeyFile": "",
			"AllowedClients": "203.0.113.0/24; office.example-dyndns.org; localhost",
			"MaxSessions": 50,
			"MaxSessionsPerIp": 5,
			"MaxAuthAttempts": 3,
			"LoginGraceSeconds": 30,
			"IdleTimeoutSeconds": 600,
			"BanAfterFailures": 10,
			"BanMinutes": 15,
			"Users": [
				{
					"UserName": "alice",
					"PasswordHash": "PBKDF2-SHA256$310000$...$...",
					"Profile": "team-a",
					"ReadOnly": false
				},
				{
					"UserName": "backup",
					"PasswordHash": "",
					"AuthorizedKeys": [ "ecdsa-sha2-nistp256 AAAAE2VjZHNh... backup@host" ],
					"Profile": "team-a",
					"ReadOnly": true
				}
			],
			"AllowBearerLogin": true,
			"BearerRequiredApiPermission": "AfsSftpAccess",
			"BearerReadOnly": false,
			"TokenValidation": {
				"ValidationMode": "LOCAL_JWT_VALIDATION",
				"JwtValidationKey": "<at least 32 characters, HS256 secret>",
				"ValidationEndpointUrl": ""
			}
		}
	}
}
```

Every value can be overridden through environment variables (`AfsExplorer__SshService__Port=2222`) or command-line
arguments (`--AfsExplorer:SshService:Port=2222`).

### Use case: automation with public keys

Scripts and backup jobs should not use passwords. Add the public key of the client (`authorized_keys` line format) to
`AuthorizedKeys` and leave `PasswordHash` empty to disable the password login of this user. Supported client key types:
ECDSA (`nistp256/384/521`) and RSA with `rsa-sha2-256/512`. `ssh-ed25519` keys are **not** supported by the transport
library; create an ECDSA key instead:

```
ssh-keygen -t ecdsa -b 256 -f backup_key
```

### Use case: read-only access

- `ReadOnly: true` on a user publishes all mount points of the profile read-only for this user.
- `IsReadOnly: true` on a mount point applies to everybody.
- `BearerReadOnly: true` makes all bearer logins read-only.

The restriction is enforced on the server. Mount configuration changes are never possible through SSH.

### Use case: login with an access token (`bearer`)

Users who already have an access token (for example the token of the AFS WebService) can log in without a configured
user:

| Field in the client | Value |
|---|---|
| User | `bearer` |
| Password | the access token (JWT) |

Requirements:

1. `AllowBearerLogin` is `true`.
2. `TokenValidation` uses a validating mode: `LOCAL_JWT_VALIDATION` (HS256 with `JwtValidationKey`),
	`OAUTH_INTROSPECTION_ENDPOINT` or `OAUTH_INTROSPECTION_ENDPOINT_HTTPGETONLY` (with `ValidationEndpointUrl`). Other
	modes would accept any token, so the bearer login stays disabled and the console prints a warning.
3. The token contains:

	| Claim | Value |
	|---|---|
	| `scope` | `API:AfsSftpAccess` (or `API:<BearerRequiredApiPermission>`), space separated, further scopes allowed |
	| `sub` | the subject; it becomes the **profile** |
	| `exp` | the expiry (unix time) |

The session is closed when the token expires.

### Use case: restricting clients by IP address

`AllowedClients` is a `;` separated list. An empty value means no restriction. `SshService:AllowedClients` replaces the
shared `AfsExplorer:AllowedClients` if it is not empty.

| Entry | Example |
|---|---|
| single IPv4/IPv6 | `203.0.113.7`, `2001:db8::1` |
| CIDR | `192.168.1.0/24`, `2001:db8::/48` |
| range | `192.168.1.10-192.168.1.50` |
| host name (DynDNS) | `office.example-dyndns.org` (resolved when matching) |
| loopback | `localhost` |

Rejected clients are disconnected **before** the SSH handshake (no banner). An invalid list stops the service at
startup.

### Brute-force protection and limits

| Setting | Default | Meaning |
|---|---|---|
| `MaxSessions` | 50 | concurrent sessions in total |
| `MaxSessionsPerIp` | 5 | concurrent sessions per client IP |
| `MaxAuthAttempts` | 3 | failed authentication attempts per connection |
| `LoginGraceSeconds` | 30 | time for the complete login |
| `IdleTimeoutSeconds` | 600 | sessions without data transfer are closed |
| `BanAfterFailures` | 10 | failed logins within 15 minutes, after which the IP is banned |
| `BanMinutes` | 15 | ban duration |

Failed logins are additionally slowed down with an exponential back-off.

### Running as a service

**Linux (systemd).** The service handles `SIGTERM` (graceful stop). Port 22 is granted without root through
`CAP_NET_BIND_SERVICE`:

```ini
[Unit]
Description=AFS-Explorer SSH service
After=network-online.target

[Service]
WorkingDirectory=/opt/afs-explorer
ExecStart=/opt/afs-explorer/AFS-Explorer.SshService
User=afs
AmbientCapabilities=CAP_NET_BIND_SERVICE
Restart=on-failure

[Install]
WantedBy=multi-user.target
```

**Windows.** The executable is a plain console application and has no native Windows service integration yet. Use a
service wrapper (for example WinSW or NSSM) or a scheduled task "at system startup". Run it under a dedicated account
without administrative privileges that has write access to the secret directory. Open the port in the Windows firewall.

## Requirements and properties

| # | Requirement | Status |
|---|---|---|
| 1 | Standard clients without an AFS component (SFTP v3, SCP) | implemented |
| 2 | Same configuration as the WebService | implemented (`appsettings.json`, section `AfsExplorer`) |
| 3 | Only SFTP and SCP; no shell, no arbitrary `exec`, no forwarding | implemented |
| 4 | SCP only via strictly parsed `scp -t`/`scp -f`, never through an OS shell | implemented |
| 5 | Path jail inside the virtual profile tree | implemented |
| 6 | Password hashes (`SHA256$`, `PBKDF2-SHA256$`), constant-time comparison | implemented |
| 7 | Public key login (`AuthorizedKeys`) | implemented (ECDSA, RSA-SHA2) |
| 8 | `bearer` + token login with scope, `sub` and `exp` checks | implemented |
| 9 | IP allowlist before the handshake | implemented |
| 10 | Session limits, back-off, temporary bans, timeouts | implemented |
| 11 | Persistent encrypted host key, never regenerated silently | implemented |
| 12 | Modern algorithms only | implemented with deviations, see below |
| 13 | Ed25519 host/client keys | **not supported** by the transport library |
| 14 | Shell command emulation for WinSCP SCP mode | **not implemented** |
| 15 | Pre-authentication banner (`Banner`) | **not supported** (setting reserved) |
| 16 | Native Windows service integration | **not implemented** (use a wrapper) |

### Algorithms

| Category | Algorithms |
|---|---|
| Key exchange | `ecdh-sha2-nistp384`, `ecdh-sha2-nistp256`, `diffie-hellman-group16-sha512` |
| Host key | `ecdsa-sha2-nistp256` |
| Client public keys | `ecdsa-sha2-nistp256/384/521`, `rsa-sha2-512`, `rsa-sha2-256` |
| Ciphers | `aes256-gcm@openssh.com`, `aes256-ctr` |
| MACs | `hmac-sha2-512-etm@openssh.com`, `hmac-sha2-256-etm@openssh.com` |
| Disabled | CBC ciphers, SHA-1 (`ssh-rsa`, `diffie-hellman-group1/14-sha1`) |

Very old clients that only offer CBC or SHA-1 algorithms cannot connect.

## Known limitations and troubleshooting

| Symptom | Cause / solution |
|---|---|
| `Address already in use` at startup | port 22 is used by another SSH server; configure another `Port` |
| Service stops: host key file "cannot be decrypted" | the `KeyRing` directory is missing or comes from another machine; restore it, or delete the host key file to generate a new identity |
| Client warns "host key has changed" | the host key was regenerated; verify the new fingerprint on the server console |
| WinSCP in SCP mode fails | WinSCP's SCP mode needs shell commands (`pwd`, `ls`); use SFTP mode |
| Ed25519 key is not accepted | not supported; use an ECDSA key |
| `bearer` login fails although the token is valid | check the console for "the 'bearer' login is disabled", the scope `API:AfsSftpAccess`, the `sub` claim and `exp` |
| Connection closed immediately without a banner | the client IP is not in `AllowedClients`, the IP is banned, or the session limits are reached |
| Session closed after some minutes | `IdleTimeoutSeconds` (no data transfer) or the bearer token expired |

## Important artifacts (bottom-up)

| Artifact | Project | Responsibility |
|---|---|---|
| `AfsSftpFileSystem` | `AbstractFileSystem.Explorer` (`Sftp/`) | jailed path normalization and file operations on the virtual mount tree |
| `AfsSftpServer` | `AbstractFileSystem.Explorer` (`Sftp/`) | transport-independent SFTP v3 protocol (`Run(Stream, Stream)`) |
| `AfsScpCommand`, `AfsScpServer` | `AbstractFileSystem.Explorer` (`Ssh/`) | strict SCP command parser and SCP source/sink protocol |
| `AfsPasswordHash` | `AbstractFileSystem.Explorer` | `SHA256$`/`PBKDF2-SHA256$` hashes, constant-time verification |
| `AfsSshServiceSettings`, `AfsSshUserDefinition` | `AbstractFileSystem.Explorer` (`Ssh/`) | configuration section `AfsExplorer:SshService` |
| `AfsSshAuthenticator` | `AbstractFileSystem.Explorer` (`Ssh/`) | password, public key and bearer authentication, profile mapping |
| `AfsSshConnectionGuard` | `AbstractFileSystem.Explorer` (`Ssh/`) | session limits, back-off and temporary bans |
| `AfsClientAllowList` | `AbstractFileSystem.Explorer` | IP allowlist shared with the WebService |
| `AfsSshHostKeyStore` | `AbstractFileSystem.Explorer.SshService` | generation, encrypted persistence and fingerprint of the host key |
| `AfsSubsystemRequestMessage` | `AbstractFileSystem.Explorer.SshService` | RFC 4254 `subsystem` channel request (not modeled by the library) |
| `AfsActivityTrackingStream` | `AbstractFileSystem.Explorer.SshService` | records channel activity for the idle timeout |
| `AfsSshServer` | `AbstractFileSystem.Explorer.SshService` | TCP listener, pre-handshake checks, SSH sessions, channel dispatch to SFTP/SCP |
| `Program` | `AbstractFileSystem.Explorer.SshService` | configuration, key ring, host key, providers, `hash-password` command |

Related documents: [epic: FTP-Connector, SSH/SFTP bridge host and IP allowlist](epics/epic-ftp-connector-and-ssh-bridge.md),
[OneDrive setup walkthrough](onedrive-setup-walkthrough.md).
