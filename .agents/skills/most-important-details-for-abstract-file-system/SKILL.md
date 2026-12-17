---
name: most-important-details-for-abstract-file-system
description: Project-specific implementation details, constraints and pitfalls for this repository (shared projects, multi-targeting net48/net8/net10, UJMW-exposable contracts, generated versioning artifacts, documentation layout). Use before changing code, project files or docs in this repository.
---

# Most important details for AbstractFileSystem (AFS)

## Documentation layout

- `readme.md` (root): entry point.
- `doc/changelog.md`: maintained by KornSW-VersioningUtil; add new items only under `## Upcoming Changes`.
- `doc/versioninfo.json`: generated versioning artifact - do not edit manually.
- `doc/afs-explorer.md`: documentation of the AFS-Explorer (requirements, architecture, artifacts).
- Future concepts belong to `doc/epics/epic-<title>.md`.
- `doc/backlog.md`: concrete next steps / open design debts (smaller than an epic).

## Code structure

- Core source lives in **shared projects** (`*.shproj` + `*.projitems`): `AbstractFileSystem` (Common),
	`AbstractFileSystem.RepositoryContract`, `DbStore`, `MvcSupport`, `OneDriveConnector`, `WinFormsClient`.
	**Every new `.cs` file there must be added to the matching `.projitems`**, otherwise no target project compiles it.
	Thin target projects: `*.net48`, `*.net8.0`, `*.net10.0`.
- Shared code must stay **C# 7.3** compatible (net48).
- Compiler constants: `NET_FX` (net48, enables `[ServiceContract]`/`[OperationContract]` on contracts), `NET_CORE`, `NET_8_`, `NET_10_`.
- Build output: packaged libraries build into `dotnet\dist\Shared\<tfm>\` (WinForms: `<tfm>-windows`); the `.nuspec`
	files in `dotnet\` collect from there. Runnable artifacts build flat (no TFM folder) into `dist\AfsExplorer-WebService`,
	`dist\AfsExplorer-Desktop`, `dist\AfsProxyService`, `dist\AfsTestApp`, `dist\AfsDemoWebService`; tests into
	`dist\Test\<tfm>\`. No host loads connectors dynamically, so no `CopySharedDist` target is needed. Assembly names (`KornSW.AFS.*`), package ids (`KornSW.AbstractFileSystem.*`)
	and namespaces (`System.IO.Abstraction*`) are published identities - do not rename.
- Logging: `DevLogger` is a SmartStandards.Logging T4 snapshot. The `.tt` lives only in
	`AbstractFileSystem.net10.0\(import from GitHub)\` (`CustomToolNamespace` `AbstractFileSystem` ->
	`Logging.SmartStandards.CopyForAbstractFileSystem`); every other project (Common net8.0/net48, connectors) links the
	generated `.cs`. New projects that need logging link it too - never add a second `.tt`.
- Namespaces: `System.IO.Abstraction` (core/contract), `System.IO.Abstraction.Explorer` (explorer),
	`System.IO.Abstraction.Explorer.Windows`, `...Explorer.WebService`, `...Explorer.Desktop`, `System.IO.Abstraction.ProxyService`.
- AFS-Explorer projects are normal SDK projects (net10.0 / net10.0-windows), solution folder `Explorer`:
	`Explorer.Contract`, `Explorer` (core + ASP.NET integration + embedded UI under `Ui/`), `Explorer.Windows`,
	`Explorer.WebService`, `Explorer.Desktop`, `test/AbstractFileSystem.Explorer.Tests` (MSTest).

## Contract rules

- Contracts must stay **UJMW/WCF-transportable**: synchronous methods, simple DTOs with public properties, no callbacks,
	arrays instead of lists. Binary content is transported via the OTP push/pull API or plain HTTP endpoints.
- `IAfsRepository`: the first attribute of `GetAvailableAttributes()` is the file key. Directories are modeled via the
	value range of the attribute `Directory`.

## Known state and pitfalls

- Offline environment: nuget.org/npm may hang. Build with `-p:RestoreIgnoreFailedSources=true`. NU1900/NU1903 warnings are expected.
- The UI is framework-free JS (no npm build). Embedded resource prefix: `AfsExplorerUi/`.
- Desktop host: `WebViewAspNetCoreAdapter.cs` is a T4 snapshot (`.tt` downloads it from SmartStandards AspNetCoreTemplate);
	the namespace was replaced manually - regenerating requires the namespace hint. ASP.NET in TestServer needs `AddNewtonsoftJson()`.
- Windows shell provider avoids P/Invoke (Vanara unavailable offline): registry verbs instead of the full IContextMenu.
- `AfsLocalRepositoryProviderFactory` with empty allowed roots is unrestricted - always configure `AllowedLocalRoots` for services.
- `AbstractFileSystem.ProxyService` (`AFS-ProxyService.exe`, formerly `AFS-Explorer.SshService`): SmartStandards
	`WindowsServiceWithAspNetCoreTemplate` pattern - `Program.Main.cs` is canonical/immutable (only the `//HACK:` line for
	`hash-password`), app logic in `Program.cs` hooks. T4 snapshots in `(import from GitHub)` (namespace replaced, public ->
	internal; the template branch is not yet published), self-hosting/launch-profile/ProdMode helpers as interim source copy
	(not in `SmartStandards.WebApiDependencies.net10.0` 10.0.20; uses the AFS `InsLogger` copy). UJMW + administration via
	`AddAfsExplorer` (`AllowMountConfiguration` default false), SSH as `AfsSftpHostedService` sharing the DI
	`IAfsMountTreeStore` + `AfsRepositoryProviderRegistry`. Security config only from appsettings.
- SSH (in the ProxyService): transport `Microsoft.DevTunnels.Ssh` (no ed25519/curve25519/chacha20 -> ECDSA P-256 host key). SFTP/SCP/auth/guard live in `AbstractFileSystem.Explorer` (`Sftp/`, `Ssh/`) and are transport independent. The `subsystem` request is not modeled by the library -> `AfsSubsystemRequestMessage` + `ConvertTo<T>()`. `SshClientSession` needs a non-null `TraceSource`. End-to-end tests: `AfsSshServerTests` (real TCP on port 0).
- In this agent environment, IDE edits (replace tool) are sometimes not flushed to disk before `dotnet build` - verify with `Get-Content` if the compiler reports already fixed code.
- OneDrive connector: shared folders in 'My files' are `remoteItem` links (no `folder` facet, not path-addressable) ->
	`_RemoteAnchors` redirects keys to `drives/{driveId}/items/{id}`; delete/rename of the link itself must use `LinkItemUrl`.
- External URLs in the WebView (Desktop) are opened via `IAfsExplorerService.OpenExternalUrl` (the UI intercepts all foreign http(s) links).
- Not yet verified end-to-end: browser UI interaction and WebView2 drag-out/clipboard on a real desktop.

## Related skills

- `include-additional-mandatory-skills` (this repository's `.agents/skills`).
