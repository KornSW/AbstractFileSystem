# Epic: FTP-Connector, SSH/SFTP bridge host and IP allowlist

## Status

Part B (SshService), part C (allowlist) and part D (SSH authentication) are implemented. Part A (FTP/SFTP connectors) is still open. Setup guide: [ssh-setup-howto.md](../ssh-setup-howto.md).
Note: `AFS-Explorer.SshService` has since been renamed to `AFS-ProxyService` (project `AbstractFileSystem.ProxyService`); the names below are kept as historical record.

Implementation notes for part B (deviations from the concept are marked):

- SSH transport: `Microsoft.DevTunnels.Ssh` (MIT) - decision of B.5. SFTP v3 (`AfsSftpServer`) and SCP (`AfsScpServer`) are our own implementations in `AbstractFileSystem.Explorer` (no package dependency).
- **Deviation (S2):** the library supports neither `ssh-ed25519` nor `curve25519-sha256` nor `chacha20-poly1305`. Used instead: host key `ecdsa-sha2-nistp256` (file `<SecretStoreDirectory>\ssh_host_ecdsa_key`, encrypted with data protection), key exchange `ecdh-sha2-nistp384/256` and `diffie-hellman-group16-sha512`, ciphers `aes256-gcm@openssh.com`/`aes256-ctr`, MACs `hmac-sha2-512/256-etm`. CBC, SHA-1 and `ssh-rsa` are removed. Client keys: ECDSA and RSA (`rsa-sha2-256/512`).
- The allowlist, IP bans and session limits are checked before the SSH handshake (own `TcpListener`).
- `Banner` is not supported by the library (reserved). Additional settings: `BanAfterFailures`, `BanMinutes`, `BearerReadOnly`.
- WinSCP in SCP mode needs a shell for `pwd`/`ls` - the shell emulation of S1 is not implemented; WinSCP must use SFTP (default).
- `hash-password [--pbkdf2] [password]` creates `PasswordHash` values (hidden console input without argument).
- Bearer profile mapping (open decision 6): the token `sub` claim.

## Motivation

The AFS-Explorer can mount local folders, remote AFS hosts (`ujmw`) and OneDrive. Two scenarios are still missing:

1. **Accessing existing file servers** through FTP, FTPS or SFTP. Many hosting providers, NAS systems and legacy
	 systems only provide these protocols.
2. **Comfortable access to a server endpoint with standard clients** - without any AFS client component. Users simply
	 connect with a "normal" file transfer client (WinSCP, FileZilla, Cyberduck, Total Commander, `sftp`, `scp`, `sshfs`)
	 on port 22 and see the mount tree of their profile. As a side effect this forms a **bridge** together with the
	 FTP-Connector: another AFS host can mount the published tree via the `sftp` provider.

All endpoints will be reachable from the internet, so the epic also adds an **IP allowlist** to the WebService and to the
new SSH service. It is an additional security layer on top of authentication.

## Scope overview

| Part | Deliverable |
|---|---|
| A | `AfsFtpConnector` / `AfsSftpConnector` (`IAfsRepository`) + provider factories `ftp` and `sftp` |
| B | Command-line application `AFS-Explorer.SshService`, which hosts the configured mount trees through SFTP and SCP for standard clients |
| C | IP allowlist (`AllowedClients`) for the WebService and the SSH service (shared implementation) |
| D | SSH authentication: configured users with password hashes, or the user name `bearer` + token as password |

---

## Part A: FTP-Connector (client side)

### A.1 Protocol permutations

The connector supports all common variants. One provider type per transport family keeps the settings understandable:

| Provider type | Transport | Encryption mode (`Encryption`) | Default port |
|---|---|---|---|
| `ftp` | FTP | `None` (plain FTP; **only allowed with explicit opt-in** `AllowUnencrypted=true`) | 21 |
| `ftp` | FTPS explicit (`AUTH TLS`, RFC 4217) | `Explicit` (**default**) | 21 |
| `ftp` | FTPS implicit | `Implicit` | 990 |
| `ftp` | FTPS explicit, opportunistic | `ExplicitIfAvailable` (falls back to plain only if `AllowUnencrypted=true`) | 21 |
| `sftp` | SSH File Transfer Protocol (SSH-2) | always encrypted | 22 |

Further FTP permutations that can be combined with the table above:

| Setting | Values | Default |
|---|---|---|
| `DataConnectionMode` | `Passive` (PASV/EPSV), `Active` (PORT/EPRT), `AutoPassive` | `AutoPassive` |
| `DataChannelProtection` | `Private` (PROT P), `Clear` (PROT C; only if `AllowUnencrypted=true`) | `Private` |
| `TlsProtocols` | `Tls12`, `Tls13`, `Tls12,Tls13` | `Tls12,Tls13` (TLS 1.0/1.1/SSL are not supported) |
| `ServerCertificateValidation` | `System` (chain + host name), `Pinned` (`ServerCertificateThumbprint` SHA-256), `AcceptAny` (only if `AllowInsecureCertificate=true`, intended for tests) | `System` |
| `ClientCertificate` | optional reference to a client certificate (store/thumbprint or protected PFX) | none |
| `TlsSessionReuse` | `true`/`false` (some servers, e.g. vsftpd with `require_ssl_reuse`, need it) | `true` |
| `ListingParser` | `Auto` (MLSD, fallback LIST with Unix/Windows/IIS parser), `Mlsd`, `Unix`, `Windows` | `Auto` |
| `Encoding` | `UTF8` (OPTS UTF8 ON), `Latin1`, ... | `UTF8` |
| `TransferType` | `Binary` (always for file content) | `Binary` |

SFTP settings:

| Setting | Values | Default |
|---|---|---|
| `HostKeyFingerprint` | `SHA256:<base64>` (mandatory; trust-on-first-use is only offered interactively in the UI and requires confirmation) | none |
| `Authentication` | `Password`, `PrivateKey`, `KeyboardInteractive`, `PrivateKeyAndPassword` | `Password` |
| `KeepAliveSeconds` | integer | 30 |

Settings shared by both providers: `Host`, `Port`, `RootPath`, `ConnectionId`, `TimeoutSeconds`, `MaxConnections`.

### A.2 Credentials (same pattern as OneDrive)

Mount definitions never contain credentials. In the same way as `AfsOneDriveConnectionManager`, a server-side
**connection store** (`ftp-connections.json`, encrypted with `IAfsSecretProtector`) keeps user name, password, private key
(+ passphrase), client certificate and pinned fingerprints. The mount only references `ConnectionId`. The administration
works through `IAfsBackendAdministrationService` (new methods with disjoint names, for example `GetFtpConnections`,
`SaveFtpConnection`, `TestFtpConnection`, `DeleteFtpConnection`). The UI shows the section **Provider setup: FTP/SFTP
connections** below the mounts, like OneDrive. Secrets are write-only.

### A.3 Mapping to `IAfsRepository`

| IAfsRepository concept | FTP/FTPS | SFTP |
|---|---|---|
| list | `MLSD` (fallback `LIST`) | `SSH_FXP_READDIR` |
| metadata | `MLST`, `SIZE`, `MDTM` | `SSH_FXP_STAT` |
| read stream | `RETR` (with `REST` for ranges) | `SSH_FXP_READ` with offset |
| write stream | `STOR` / `APPE` | `SSH_FXP_WRITE` |
| move / rename | `RNFR` + `RNTO` | `SSH_FXP_RENAME` (posix-rename extension if available) |
| delete | `DELE` / `RMD` (recursive client-side) | `SSH_FXP_REMOVE` / `SSH_FXP_RMDIR` |
| create folder | `MKD` | `SSH_FXP_MKDIR` |
| set timestamp | `MFMT` (if supported) | `SSH_FXP_SETSTAT` |

Copy within one server is done client-side (download + upload) because FTP and SFTP have no server-side copy.

Connections are pooled per `ConnectionId` (`MaxConnections`), because FTP allows only one transfer per control
connection.

### A.4 Library candidates (decision open)

| Purpose | Candidate | License | Remark |
|---|---|---|---|
| FTP/FTPS client | FluentFTP | MIT | supports all permutations above, net48/net8/net10 |
| SFTP client | SSH.NET (Renci.SshNet) | MIT | widely used, supports net48 and modern .NET |

The libraries are only referenced by a new connector project (for example `AbstractFileSystem.FtpConnector`, shared
project + net48/net8/net10 like the OneDrive connector). The core project stays free of these dependencies.

---

## Part B: `AFS-Explorer.SshService` (command-line host)

### B.1 Idea

The **primary goal** is that end users reach a server endpoint comfortably with the file transfer client they already
use, without installing an AFS client component. The SshService therefore must behave like an ordinary SFTP/SCP server
from the client's point of view (directory listing, upload, download, rename, delete, create folder, timestamps, resume).

A console application that is deployed **next to** the WebService (same directory, same `appsettings.json`). It reads
the **same configuration** (mount store, secret store, profiles, provider factories, OneDrive/FTP connections). Instead
of HTTP it opens an **SSH server** (default port 22), which provides the **SFTP subsystem** and the **SCP protocol**
(nothing else). The tree that is visible for a profile is published through it.

Client compatibility (target):

| Priority | Client | Protocol used | Remark |
|---|---|---|---|
| A | FileZilla | SFTP | FileZilla has no SCP mode |
| A | WebDrive | SFTP | mounts the endpoint as a Windows drive letter; relies heavily on `SSH_FXP_STAT`/`FSTAT`, `SETSTAT` (timestamps), random-access read/write with offsets, `RENAME` with overwrite and `statvfs@openssh.com` (free space) |
| A | SyncBackPro | SFTP | backup/sync; relies on exact modification timestamps (`SETSTAT` after upload, UTC, second precision), stable file sizes, recursive listings and `RENAME` of temporary files |
| B | WinSCP | SFTP or SCP | both must work (WinSCP's SCP mode uses `scp -t/-f` plus a few shell-like commands; see S1) |
| B | Cyberduck, Total Commander (SFTP plugin), Windows Explorer extensions | SFTP | |
| B | OpenSSH `sftp`, `scp` (OpenSSH ≥ 9 uses SFTP for `scp` by default, `scp -O` uses the legacy protocol) | SFTP / SCP | |
| B | `sshfs` / SSHFS-Win | SFTP | network drive without AFS client |
| B | AFS host with `sftp` provider | SFTP | bridge |

Consequence of the priority A clients: the SFTP subsystem (SFTP v3, the version all three use) must implement **all**
v3 requests (`OPEN` with all `pflags`, `CLOSE`, `READ`, `WRITE`, `LSTAT`, `FSTAT`, `STAT`, `SETSTAT`, `FSETSTAT`,
`OPENDIR`, `READDIR`, `REMOVE`, `MKDIR`, `RMDIR`, `REALPATH`, `RENAME`, `READLINK`/`SYMLINK` answered with
`SSH_FX_OP_UNSUPPORTED`) plus the extensions `posix-rename@openssh.com`, `statvfs@openssh.com` and `fsync@openssh.com`.

```
											 +------------------------------+
 WinSCP / FileZilla /--> | AFS-Explorer.SshService      |  SFTP + SCP only, no shell
 another AFS host      |  same appsettings.json       |
 (provider 'sftp')     |  -> mount tree of the profile|
											 +------------------------------+
																		|
										 local / ujmw / onedrive / ftp / ... mounts
```

The bridge works like this: backend X publishes its tree with the SshService. Host Y mounts it with the `sftp` provider
from part A. Any SFTP-capable tool works as well.

### B.2 Configuration (extension of the existing `AfsExplorer` section)

```json
"AfsExplorer": {
	"MountStoreDirectory": "",
	"SecretStoreDirectory": "",
	"AllowedClients": "10.0.0.0/8;192.168.1.10-192.168.1.50;203.0.113.7;office.example-dyndns.org",
	"SshService": {
		"Enabled": true,
		"ListenAddress": "0.0.0.0",
		"Port": 22,
		"HostKeyFile": "",
		"AllowedClients": "",
		"MaxSessions": 50,
		"MaxSessionsPerIp": 5,
		"MaxAuthAttempts": 3,
		"LoginGraceSeconds": 30,
		"IdleTimeoutSeconds": 600,
		"Banner": "",
		"Users": [
			{
				"UserName": "backup",
				"PasswordHash": "SHA256$<hex>",
				"AuthorizedKeys": [ "ssh-ed25519 AAAA... backup@host" ],
				"Profile": "default",
				"ReadOnly": true
			}
		],
		"AllowBearerLogin": true,
		"BearerRequiredApiPermission": "AfsSftpAccess",
		"TokenValidation": {
			"ValidationMode": "LOCAL_JWT_VALIDATION",
			"JwtValidationKey": "",
			"ValidationEndpointUrl": ""
		}
	}
}
```

- `SshService:AllowedClients` replaces the shared `AfsExplorer:AllowedClients` if it is not empty.
- `HostKeyFile` empty -> `<SecretStoreDirectory>\ssh_host_ecdsa_key` (implemented: ECDSA P-256, see status) is generated on the first start, stored
	protected, and **never** regenerated silently. The console prints the `SHA256:` fingerprint, so it can be passed to
	clients for pinning.
- `Profile` defines which mount tree is visible to the user (default: the user name, as in `AfsHttpProfileContext`).

### B.3 Authentication

| Login | Behavior |
|---|---|
| user from `Users` + password | password is checked against `PasswordHash` (constant-time comparison) |
| user from `Users` + public key | checked against `AuthorizedKeys` (preferred for automation) |
| user name `bearer` + token as password | the token is validated with AuthTokenHandling (`TokenValidation`, same modes as the WebService administration) and must contain the scope `API:<BearerRequiredApiPermission>`. The profile is taken from the token subject (`sub`); `exp` is checked at login, and the session is closed when the token expires. |

**Password hash format.** The hash only protects the password **at rest in the configuration file**, so a reader of
`appsettings.json` does not learn the password. The workflow is: think of a password, create its hash, write the hash
into the configuration, and at login send the password in plain text through SSH. SSH password authentication sends
the plain password inside the already encrypted transport channel. The service hashes the received password and
compares the result with the configured value (constant-time comparison).

Supported formats (self-describing prefix):

| Format | Example | Remark |
|---|---|---|
| `SHA256$<hex>` | `SHA256$5e884898da28047151d0e56f8dc6292773603d0d6aabbdd62a11ef721d1542d8` | default, as requested; easy to create with any tool |
| `PBKDF2-SHA256$<iterations>$<salt-base64>$<hash-base64>` | `PBKDF2-SHA256$310000$...$...` | optional, more robust if the configuration file is leaked |

A helper command creates the line:

```
AFS-Explorer.SshService.exe hash-password [--pbkdf2]
```

The command reads the password from the console without echo and prints the value for `PasswordHash`.

### B.4 Security requirements (internet-facing)

| # | Requirement |
|---|---|
| S1 | Only the **SFTP subsystem** and **SCP** (`exec` requests are accepted only for `scp -t`/`scp -f` with strictly parsed arguments, mapped onto the virtual tree, never executed by an OS shell). No interactive shell, no other `exec` commands, no port/agent/X11 forwarding. If WinSCP's SCP mode needs further commands (e.g. `pwd`, `ls -la`, `echo`, `cd`), they are emulated against the virtual tree (allowlist of commands), never passed to an OS shell. |
| S2 | Only modern algorithms: key exchange `curve25519-sha256`, `ecdh-sha2-nistp256/384`; host key `ssh-ed25519` (optionally `rsa-sha2-256/512` ≥ 3072 bit); ciphers `chacha20-poly1305@openssh.com`, `aes256-gcm@openssh.com`, `aes128-gcm@openssh.com`, `aes*-ctr` with `hmac-sha2-*-etm`. No `ssh-rsa` (SHA-1), no CBC, no `diffie-hellman-group1/14-sha1`. |
| S3 | Strict jail: paths are only resolved inside the virtual mount tree of the profile. `..`, absolute paths, symlinks and drive letters cannot escape it (the existing `AfsMountRouter` path normalization is reused and covered by tests). |
| S4 | IP allowlist (part C) is checked **before** the SSH handshake. Rejected connections are closed immediately without a banner. |
| S5 | Brute-force protection: `MaxAuthAttempts` per connection, exponential back-off per IP and user name, temporary ban of an IP after repeated failures, `LoginGraceSeconds`. |
| S6 | Resource limits: `MaxSessions`, `MaxSessionsPerIp`, `IdleTimeoutSeconds`, maximum number of open handles per session, maximum packet size. |
| S7 | No user enumeration: the same response and timing for unknown users and wrong passwords (dummy hash check). |
| S8 | Secrets (host key, password hashes from the UI, tokens) are never logged. Logging of connect, auth success/failure (without password), file operations and disconnect, with client IP. |
| S9 | `ReadOnly` per user and per mount (`IsReadOnly`) is enforced on the server. |
| S10 | Runs without administrative privileges, as a Windows service or a systemd unit. Default port 22 (so standard clients need no port setting); on Linux the privileged port is granted via `CAP_NET_BIND_SERVICE` (`AmbientCapabilities` in the systemd unit) instead of running as root. If an OS OpenSSH already uses port 22, another port must be configured. |
| S11 | The server library must be actively maintained, and the security advisories must be monitored (for example Terrapin CVE-2023-48795: enable strict key exchange or disable the affected algorithm combinations). |

### B.5 SSH server library (decision open, critical)

A pure .NET SSH **server** with SFTP is rare. Candidates:

| Candidate | License | Assessment |
|---|---|---|
| Rebex File Server | commercial | mature, SFTP/SCP server, modern algorithms, cross-platform; license costs |
| FxSsh (+ an SFTP subsystem of our own) | MIT | small and hackable; the SFTP part must be implemented ourselves; security review needed |
| Microsoft.DevTunnels.Ssh | MIT | modern SSH library by Microsoft (SSH server support); the SFTP subsystem must be implemented ourselves |
| Fronting with OpenSSH (`ForceCommand internal-sftp` + a FUSE/virtual file system) | BSD | most robust SSH stack, but not "the tree hosted by us" and platform-dependent; not the goal |

Recommendation for the evaluation: Microsoft.DevTunnels.Ssh or Rebex. Implementing the SFTP v3 protocol ourselves is
manageable, because it maps to `IAfsRepository` almost 1:1 (see A.3).

### B.6 Target framework

net10.0 (console application, `Microsoft.Extensions.Hosting` for configuration, logging and the Windows service/systemd
integration). It reuses `AbstractFileSystem.Explorer` (mount store, provider factories, connection managers) without
ASP.NET.

---

## Part C: IP allowlist (WebService and SshService)

### C.1 Syntax

One string, entries separated by `;`. Whitespace is ignored. An empty or missing value means **no restriction**, which
keeps the existing behavior.

| Entry | Example | Meaning |
|---|---|---|
| single IPv4/IPv6 | `203.0.113.7`, `2001:db8::1` | exactly this address |
| CIDR | `192.168.1.0/24`, `2001:db8::/48` | network range |
| range with `-` | `192.168.1.10-192.168.1.50` | inclusive range (both sides of the same address family) |
| host name (DynDNS) | `office.example-dyndns.org` | resolved to all A/AAAA records **right before matching** |
| loopback | `localhost` |

Invalid entries stop the startup with a clear error message (fail closed), and the error is not silently ignored.

### C.2 Matching rules

- IPv4-mapped IPv6 addresses (`::ffff:203.0.113.7`) are normalized to IPv4 before matching.
- Host names: resolution happens at check time with a short cache (`AllowedClientsDnsCacheSeconds`, default 60) so that
	a DynDNS change takes effect quickly. Concurrent lookups are deduplicated. A failed lookup means "no match" for this
	entry, so the request is denied unless another entry matches.
- WebService: the check runs as the first middleware, before routing, static UI files and UJMW. Denied requests get
	`403` without details. `X-Forwarded-For` is **only** evaluated if `KnownProxies`/`KnownNetworks` are configured
	(ASP.NET `ForwardedHeadersOptions`); otherwise the TCP remote address is used, so the header cannot be spoofed.
- SshService: the check runs directly after `accept()` and before the SSH version exchange.
- Every rejection is logged with IP and reason (rate-limited to avoid log flooding).

### C.3 Implementation sketch

`AfsClientAllowList` (core Explorer project, C# 7.3 compatible, no external dependency) with
`static AfsClientAllowList Parse(string expression)` and `bool IsAllowed(IPAddress address)`. An `IAfsHostNameResolver`
abstraction makes DNS resolution testable. It is used by an ASP.NET middleware (`UseAfsClientAllowList()`) and by the
SshService.

---

## Requirements (summary)

| ID | Requirement |
|---|---|
| R1 | `ftp` provider: plain FTP (opt-in only), FTPS explicit/implicit, active/passive, PROT P/C, TLS 1.2/1.3, certificate validation/pinning, client certificates |
| R2 | `sftp` provider: password, private key, keyboard-interactive; mandatory host key fingerprint pinning |
| R3 | Credentials only in an encrypted server-side connection store; mounts reference a `ConnectionId` |
| R4 | Administration of FTP/SFTP connections in the Mounts dialog, also remote through `ujmw` (like OneDrive) |
| R5 | `AFS-Explorer.SshService` reads the same configuration as the WebService and publishes the profile's mount tree through SFTP and SCP, so that standard clients (WinSCP, FileZilla, `sftp`, `scp`, `sshfs`) work without an AFS client component |
| R6 | SSH login: configured users (SHA-256 password hash in the configuration, optionally PBKDF2, and/or public keys) or `bearer` + token with scope validation |
| R7 | Security requirements S1-S11 |
| R8 | IP allowlist for WebService and SshService: `;`-separated, single IPs, CIDR, `-` ranges, host names resolved right before matching |
| R9 | Empty allowlist = no restriction (backward compatible); invalid allowlist = startup error |
| R10 | MSTest unit tests: allowlist parser/matcher (IPv4/IPv6/mapped/ranges/DNS mock), path jail, password hash, bearer login, provider settings validation; integration tests against a containerized FTP/SFTP server (optional) |

## Open decisions

1. ~~SSH server library (B.5)~~ - decided: `Microsoft.DevTunnels.Ssh` (MIT) plus our own SFTP/SCP implementation (see status).
2. ~~Password hash format~~ - decided: `SHA256$<hex>` (default) and optionally `PBKDF2-SHA256$...`; the hash only protects the configuration file.
3. ~~SCP support~~ - decided: SCP is supported in addition to SFTP (emulated against the virtual tree, see S1), because standard clients use it.
4. ~~Hosted service in one process~~ - decided: the SshService became the `AFS-ProxyService` (UJMW + SFTP/SCP in one
	 ASP.NET Core process, installable as Windows service), see [ssh-setup-howto.md](../ssh-setup-howto.md).
5. One combined `ftp` provider with `Protocol=Ftp|Sftp`, or two provider types `ftp` and `sftp` (proposed: two).
6. Profile mapping for `bearer` logins: token `sub`, a dedicated claim, or a fixed profile per configuration.

## Proposed work packages

1. `AfsClientAllowList` + tests, plus the WebService middleware.
2. FTP connection store + `ftp` provider (FluentFTP) + administration methods + UI section.
3. `sftp` provider (SSH.NET) + host key pinning.
4. Spike: evaluate the SSH server library (algorithms, Terrapin, maintenance, license).
5. `AFS-Explorer.SshService`: hosting, configuration, host key, authentication (users, keys, bearer), allowlist.
6. SFTP subsystem on `IAfsRepository` + path jail + limits.
7. Documentation: walkthroughs (FTP/SFTP mount, SshService deployment as Windows service/systemd, allowlist).
