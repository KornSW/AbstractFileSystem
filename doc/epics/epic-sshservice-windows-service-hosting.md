# Epic: Native Windows service (and systemd) hosting for AFS-Explorer.SshService

## Status

Implemented (Windows) in a different shape than planned below: the project was renamed to `AbstractFileSystem.ProxyService`
(`AFS-ProxyService.exe`) and rebuilt on the SmartStandards `WindowsServiceWithAspNetCoreTemplate` (canonical
`Program.Main.cs` + embedded T4 adapters `WindowsServiceAdapter`, `WindowsServiceAspNetCoreAdapter`,
`SelfHostingCertificateGenerator`). It is an ASP.NET Core host (UJMW + backend administration) and runs the SSH server as
`AfsSftpHostedService` within the host lifetime. Service verbs: `InstallService`, `UninstallService`, `StartService`,
`StopService`, `ServiceStatus`, `OpenFirewall`, `CloseFirewall`, `ConfigureService`. See
[ssh-setup-howto.md](../ssh-setup-howto.md). Still open: logging of the SSH operational messages via `ILogger` instead of
`Console` (backlog), virtual service account, systemd integration (`UseSystemd`).

The remainder of this document is the original concept (historical record).

This document is written so that a new session can start without the history of the previous conversation. All facts
under "Current state" were verified in the repository at the time of writing.

## Motivation

`AFS-Explorer.SshService` is meant to run permanently on an internet-facing server. Currently it is a plain console
application. On Windows it can only be run as a service with a third-party wrapper (WinSW, NSSM) or a scheduled task,
see `doc/ssh-setup-howto.md`, section "Running as a service". This is error-prone:

- no clean stop signal (wrappers kill the process or send Ctrl+C emulation),
- the working directory of a service is `C:\Windows\System32`,
- console output is lost unless the wrapper redirects it,
- installation, service account and permissions on the secret directory are manual steps.

Goal: the same executable runs **interactively** (console, as today) and **as a native Windows service** (and as a
systemd `Type=notify` unit on Linux) without a wrapper, and offers commands to install and uninstall itself.

## Base technology: `WindowsServiceAdapter` (SmartStandards.AspNetCoreTemplate)

The Windows service integration must **not** be built individually for this project. It uses the shared base
technology defined in the epic
`C:\GIT-TK\SmartStandards.AspNetCoreTemplate\doc\epics\epic-windows-service-adapter.md`
(repository https://github.com/SmartStandards/AspNetCoreTemplate, branch `10.0`). Read it before implementing; it is the
leading source for mode detection, install/uninstall behavior and embedding. Summary of what matters here:

- A single self-contained file `WindowsServiceAdapter.cs` (namespace `TemplateNamespace`, `#if !UsedByT4` blocks)
	makes an ASP.NET Core EXE **or a console utility without ASP.NET Core** (our case) an installable Windows service.
- Mode decision **before** `ServiceBase.Run`: service mode only when started by the SCM (primary check
	`WindowsServiceHelpers.IsWindowsService()`, i.e. parent process `services.exe`); otherwise the normal console path runs
	unchanged (no "Cannot start service from the command line" complaint, nothing throws on Linux).
- Proposed surface (names are still proposals in that epic): `IsRunningAsWindowsService()`,
	`TryHandleServiceCommandlineArgs(string[] args, out int exitCode)` (switches `--install-service [name] [displayName]`,
	`--uninstall-service [name]`, `--force`), `Install(...)` / `Uninstall(...)` / `GetRegistrationInfo(...)` (robust `sc.exe`
	operations: existing registration by name and image path, stop with timeout, "marked for deletion", admin check, exit
	codes), and for utilities `RunWorkers(Action<CancellationToken>[] workers, ...)` choosing SCM or foreground mode.
- Proposed defaults there: service name = EXE name without extension, account LocalSystem, start type `auto`, no
	systemd integration (later epic), no P/Invoke.

### Embedding into this repository

- **Planned (final):** a T4 downloader `WindowsServiceAdapter.tt` in `AbstractFileSystem.Explorer.SshService`, built
	exactly like the existing `dotnet/src/AbstractFileSystem.Explorer.Desktop/WebViewAspNetCoreAdapter.tt`
	(`repositoryRootUrl = https://raw.githubusercontent.com/SmartStandards/AspNetCoreTemplate/refs/heads/10.0/`). The expected
	source path is `dotnet/src/WindowsServiceTemplate/WindowsServiceAdapter.cs` (artifact table 5.1 of the adapter epic).
	Create the `.tt` already now with this path; it starts to work as soon as the file is published.
- **Interim (now):** the adapter file is **not yet published** on GitHub. Copy the current local file from
	`C:\GIT-TK\SmartStandards.AspNetCoreTemplate\dotnet\src\WindowsServiceTemplate\WindowsServiceAdapter.cs` into the
	project and apply the same transformations the T4 would apply (remove `#if !UsedByT4` blocks, replace
	`namespace TemplateNamespace` with `System.IO.Abstraction.Explorer.SshService`, `public` -> `internal`, classes
	`partial`), so the later T4 output replaces it 1:1. At the time of writing this local file did **not exist yet** (the
	adapter epic is still in status "collecting / open questions"); check its existence first.
- If `ConsoleAdapter` is delivered as a second embeddable file (question Q3 of the adapter epic), it is **not** needed
	here: the SSH service has no interactive command console, only the verb `hash-password`.

### Consequences for this epic

- Part C (install/uninstall) is delegated to the adapter: no own `sc.exe` code in this project. Project-specific
	additions (ACLs on the secret directory, event log source, firewall rule) are done after the adapter's `Install` or are
	documented, see Part C/D.
- Part A uses the adapter's mode detection; for the generic host, `AddWindowsService()` (from
	`Microsoft.Extensions.Hosting.WindowsServices`) is a no-op outside the SCM, matching the adapter epic (Q1 proposal:
	consumers add this call from their own package reference).
- Missing adapter features needed here are fed back into the adapter epic instead of being implemented locally.

## Current state (starting point)

| Artifact | Fact |
|---|---|
| `dotnet/src/AbstractFileSystem.Explorer.SshService/AbstractFileSystem.Explorer.SshService.csproj` | `net10.0`, `OutputType Exe`, `AssemblyName AFS-Explorer.SshService`, `Nullable`/`ImplicitUsings` disabled, `Version 2.2.0`, `FrameworkReference Microsoft.AspNetCore.App`, `PackageReference Microsoft.DevTunnels.Ssh 3.12.42`, project reference to `AbstractFileSystem.Explorer`, copies `appsettings.json` |
| `Program.cs` (same project) | `static int Main(string[] args)`. Verb `hash-password [--pbkdf2] [password]`. Otherwise: builds `IConfiguration` (`SetBasePath(AppContext.BaseDirectory)`, `appsettings.json`, environment variables, command line), binds `AfsExplorer:SshService` to `AfsSshServiceSettings`, resolves `MountStoreDirectory`/`SecretStoreDirectory` (default `<bin>\MountTrees\Secrets`), parses `AfsClientAllowList` (fail closed), creates Data Protection with key ring `<SecretStoreDirectory>\KeyRing` (application name `KornSW.AFS.Explorer.WebService`, DPAPI machine scope on Windows), loads/creates the host key (`AfsSshHostKeyStore.LoadOrCreate`), creates the bearer introspector, `AfsSshAuthenticator`, `AfsSshProfileFileSystemFactory`, then `new AfsSshServer(...)`, `server.Start()` and blocks on a `ManualResetEvent` that is set by `Console.CancelKeyPress` and `AppDomain.ProcessExit`. `server.Dispose()` stops the server. |
| `AfsSshServer.cs` | owns a `TcpListener`, `Start()`, `LocalPort`, `Dispose()`. Uses a `TraceSource("AFS-Explorer.SshService")`. Writes operational messages with `Console.WriteLine` (login failed, ban, login success, rejected exec). |
| `AfsSshHostKeyStore.cs` | prints `a new host key has been generated` with `Console.WriteLine` |
| Logging | there is no `ILogger`/`DevLogger` usage in the SSH service. `DevLogger` (SmartStandards Logging) exists in other projects of the repository (e.g. `AbstractFileSystem.TestApp`). |
| `Microsoft.Extensions.Hosting` | not used by the SSH service. The WebService uses `WebApplication.CreateBuilder`. |
| Tests | `dotnet/test/AbstractFileSystem.Explorer.Tests` (MSTest, net10) references the SSH service. `AfsSshServerTests` start a real server on port 0 via `new AfsSshServer(...)` directly; they must keep working unchanged. |
| Documentation | `doc/ssh-setup-howto.md` (setup guide, section "Running as a service" documents the wrapper workaround), `doc/epics/epic-ftp-connector-and-ssh-bridge.md` (parent epic, requirement S10: runs without administrative privileges as a Windows service or systemd unit, default port 22) |
| Build environment | the Azure DevOps feed can fail with NU1301. Build/test with `-p:RestoreIgnoreFailedSources=true -p:NuGetAudit=false`. Test command: `dotnet test test\AbstractFileSystem.Explorer.Tests\AbstractFileSystem.Explorer.Tests.csproj -nologo -p:RestoreIgnoreFailedSources=true -p:NuGetAudit=false --blame-hang-timeout 120s` (from `dotnet\`). Do not start long-running hosts in the agent terminal; ask the user to test the service manually. |

## Scope

| Part | Deliverable |
|---|---|
| A | Generic host: the startup logic of `Program.cs` moves into a hosted service; the process runs interactively, as a Windows service or as a systemd unit |
| B | Logging: operational messages go to the console when interactive and to the Windows event log / journald when running as a service |
| C | Self-installation through the `WindowsServiceAdapter` switches (`--install-service`, `--uninstall-service`) plus project-specific steps; optional systemd unit file |
| D | Service account and permissions: least-privilege account, ACLs on the secret directory, firewall rule |
| E | Documentation and tests |

Out of scope: hosting the SSH server inside the WebService process (open decision 4 of the parent epic), Ed25519, WinSCP
shell emulation.

## Part A: Generic host

### A.1 Packages

- `Microsoft.Extensions.Hosting.WindowsServices` (provides `UseWindowsService()` / `AddWindowsService()`)
- `Microsoft.Extensions.Hosting.Systemd` (provides `UseSystemd()` / `AddSystemd()`, `Type=notify`, journald formatting)

`Microsoft.Extensions.Hosting` itself is part of the ASP.NET Core shared framework (already referenced). The two
integration packages are expected **not** to be part of it and must then be referenced as NuGet packages in the version
matching .NET 10. **Verify both facts first** and check the availability through the reachable feeds (offline
environment) before implementing.

### A.2 Structure

```
Main(args)
	├─ WindowsServiceAdapter.TryHandleServiceCommandlineArgs(args, out exitCode) -> return exitCode if handled (Part C)
	├─ verb "hash-password"      -> unchanged
	└─ default
			 HostApplicationBuilder builder = Host.CreateApplicationBuilder(settings with ContentRootPath = AppContext.BaseDirectory, Args = args)
			 builder.Services.AddWindowsService(options => options.ServiceName = "AFS-Explorer.SshService")
			 builder.Services.AddSystemd()
			 builder.Services.AddHostedService<AfsSshHostedService>()
			 builder.Build().Run()
```

- `ContentRootPath = AppContext.BaseDirectory` is mandatory: a Windows service starts in `C:\Windows\System32`, so
	relative paths (`appsettings.json`, `MountTrees`) would otherwise resolve wrongly. The existing code already uses
	`AppContext.BaseDirectory`; keep this everywhere.
- Configuration sources must stay identical to today (`appsettings.json` optional, environment variables, command line).
	`Host.CreateApplicationBuilder` additionally loads `appsettings.{Environment}.json` and `DOTNET_` variables; this is
	acceptable but must be documented.
- `AfsSshHostedService : IHostedService` contains the current startup logic of `Program.Main` (allowlist, key ring,
	host key, introspector, authenticator, file-system factory, `AfsSshServer`). `StartAsync` starts the server
	synchronously and returns `Task.CompletedTask`; `StopAsync` disposes the server and returns `Task.CompletedTask`.
	Per coding rules: no `async`/`await` unless explicitly requested.
- Startup failures (invalid allowlist, undecryptable host key, port in use) must stop the host with a non-zero exit
	code and a clear message. For a Windows service this means: log the error to the event log, then stop, so the
	Service Control Manager shows the failure (and recovery actions apply).
- Ctrl+C handling and `ProcessExit` are replaced by the host lifetime (`ConsoleLifetime`, `WindowsServiceLifetime`,
	`SystemdLifetime`). Set `HostOptions.ShutdownTimeout` to e.g. 15 seconds so open sessions can close.
- Consider refactoring the startup logic into a reusable factory method (e.g. `AfsSshServiceBootstrapper.Create(IConfiguration)`
	returning the configured `AfsSshServer`) so that it can be unit-tested without the host.

## Part B: Logging

Today all messages are `Console.WriteLine`. Under a Windows service they are lost.

Options (decision open, see "Open decisions"):

1. `Microsoft.Extensions.Logging` (`ILogger<T>`) with the default providers: console (interactive), EventLog
	(`AddWindowsService` registers it automatically), journald formatting via `AddSystemd`.
2. `DevLogger` (SmartStandards Logging), which the user prefers in general: log calls exclusively through `DevLogger`,
	a `MyLogEventKind` enum with a **user-approved numeric range**, a fresh static Snowflake44 `SourceLineId` per log line,
	and a decision between the NuGet package and the SmartStandards.Logging T4 snapshot. DevLogger must then be routed to
	console / event log.

Requirements independent of the option:

- Never log secrets (passwords, tokens, host key material) - requirement S8 of the parent epic.
- Log: start (listen address, port, host key fingerprint), allowlist definition, login success/failure with client IP,
	bans, rejected exec requests, stop, startup errors.
- Event log source name: `AFS-Explorer.SshService`. Creating an event source needs admin rights - do it at install time (Part C).

## Part C: Self-installation (delegated to WindowsServiceAdapter)

### C.1 Windows

Install/uninstall uses the switches of the adapter (proposal there, Q6):

```
AFS-Explorer.SshService.exe --install-service [name] [displayName] [--force]
AFS-Explorer.SshService.exe --uninstall-service [name]
```

`Main` calls `WindowsServiceAdapter.TryHandleServiceCommandlineArgs(args, out exitCode)` first (before the verb
`hash-password` and before configuration is built) and returns `exitCode` if the switch was handled. All `sc.exe`
handling (existing registration, stop with timeout, "marked for deletion", admin check, exit codes) lives in the adapter.

Project-specific steps that the adapter does not cover (decide whether they run after a successful install or are only
documented; if they are generally useful, propose them to the adapter epic instead):

1. Service account: the adapter default is LocalSystem. For an internet-facing SSH service a **virtual service account**
	(`NT SERVICE\AFS-Explorer.SshService`) is preferred (requirement S10 of the parent epic) - requires an account option
	in the adapter `Install(...)` (it is listed as optional setting in 4.2 of the adapter epic).
2. Event log source `AFS-Explorer.SshService` (needs admin rights, so at install time).
3. Modify rights for the service account on `MountStoreDirectory`/`SecretStoreDirectory` (resolved from the
	configuration exactly like at runtime), read rights on the installation directory (`System.IO.FileSystemAclExtensions`,
	managed, no P/Invoke).
4. Optional firewall rule for the configured port (`netsh advfirewall firewall add rule ...` or documentation only).
5. Print service name, account, port, secret directory and the next steps.

### C.2 Linux

Optional verb `print-systemd-unit` that prints a unit file (`Type=notify`, `User=`, `WorkingDirectory=`,
`AmbientCapabilities=CAP_NET_BIND_SERVICE`, `Restart=on-failure`). Installing is left to the administrator.

## Part D: Service account, DPAPI and the key ring

Critical pitfall: the key ring is protected with **DPAPI machine scope** (`ProtectKeysWithDpapi(true)`). Machine scope
can be decrypted by any account on the same machine, so switching from the interactive user to the virtual service
account keeps the existing host key and OneDrive secrets readable. **Verify this explicitly** (start interactively
once, then as a service; the host key fingerprint must be identical). The NTFS permissions on the key ring files are the
actual protection and must allow the service account (and the WebService account, if the directory is shared).

Port 22 on Windows: a virtual service account may bind to any port (no privileged ports on Windows); the conflict with
the OS `sshd` remains and is only reported.

## Part E: Tests and documentation

Tests (MSTest):

- Bootstrapper: creates a working `AfsSshServer` from an in-memory configuration (port 0, temporary secret directory);
	invalid allowlist -> exception; existing `AfsSshServerTests` stay green.
- Hosted service: `StartAsync`/`StopAsync` with a `Host` built in the test (port 0) - start, connect once (reuse the
	client helper of `AfsSshServerTests`), stop within the timeout.
- Install: covered by the adapter's own tests; here only the project-specific install steps (ACL target directories).

Manual test (to be performed by the user, not by the agent): install as a service, start, connect with FileZilla, verify
the fingerprint is unchanged, stop/restart, check the event log, uninstall.

Documentation: replace the wrapper workaround in `doc/ssh-setup-howto.md` ("Running as a service") with the new verbs,
update the requirement table row "Native Windows service integration", and update the parent epic status. Update the
repository skill `.agents/skills/most-important-details-for-abstract-file-system/SKILL.md` with new pitfalls.

## Requirements (summary)

| # | Requirement |
|---|---|
| W1 | The same executable runs interactively, as a Windows service and as a systemd unit |
| W2 | Working directory independence (`ContentRoot = AppContext.BaseDirectory`) |
| W3 | Graceful stop with a configurable timeout; open sessions are closed cleanly |
| W4 | Startup errors stop the service with a non-zero exit code and a logged reason |
| W5 | Logs reach the Windows event log / journald; no secrets are logged |
| W6 | Install/uninstall via `WindowsServiceAdapter` (no own `sc.exe` code, no P/Invoke); least-privilege account, ACLs, event source, recovery actions |
| W7 | Host key and secrets remain readable after switching to the service account |
| W8 | Existing behavior, configuration and tests unchanged; `hash-password` unchanged |
| W9 | Coding rules of the user: explicit types, no `var`, no `async`/`await`, no ternaries, braces always, K&R, `this.` for members, `_` fields, full properties, XML summaries, MSTest |

## Open decisions

1. Logging: `Microsoft.Extensions.Logging` or `DevLogger` (if `DevLogger`: numeric range for `MyLogEventKind`, NuGet
	package or T4 snapshot).
2. ~~Installation mechanism~~ - decided: `WindowsServiceAdapter` (SmartStandards.AspNetCoreTemplate). Open: which project-specific install steps (account, ACLs, event source) are done by us and which are requested from the adapter.
3. Firewall rule: created at install time or documented only.
4. Should the WebService receive the same Windows service integration in this epic (`builder.Host.UseWindowsService()`
	is a one-liner there), or stay out of scope?
5. Linux: verb `print-systemd-unit` or documentation only.

6. Adapter availability: if `WindowsServiceAdapter.cs` does not exist yet (neither published nor local), either wait, or implement the adapter in SmartStandards.AspNetCoreTemplate first (its own epic), never a local substitute in this repository.

Resolve decisions 1, 2, 4 and 6 with the user before implementing.

## Proposed work packages

1. Read the adapter epic; check whether `WindowsServiceAdapter.cs` exists locally / is published (decision 6).
2. Add `WindowsServiceAdapter.tt` (T4, expected path `dotnet/src/WindowsServiceTemplate/WindowsServiceAdapter.cs` on branch `10.0`) and the interim copy of the local adapter file with the T4 transformations applied.
3. Verify package availability (`Microsoft.Extensions.Hosting.WindowsServices`, optionally `Microsoft.Extensions.Hosting.Systemd`) in the reachable feeds.
4. Extract the startup logic of `Program.cs` into a bootstrapper + `AfsSshHostedService`; switch `Main` to the generic host; call `TryHandleServiceCommandlineArgs` first.
5. Replace `Console.WriteLine` with the chosen logging abstraction.
6. Project-specific install steps (account, ACLs, event source) as decided.
7. Tests (bootstrapper, hosted service); full test run.
8. Documentation (`doc/ssh-setup-howto.md`, parent epic, repository skill); manual service test by the user.
