# AFS-Explorer

## Abstract / Motivation

The **AFS-Explorer** is a file explorer UI on top of the `IAfsRepository` abstraction. It lets a user compose a **virtual
directory tree** out of any number of AFS sources ("mounts": local directories, remote UJMW-exposed repositories, or any
custom `IAfsRepository` provider) and work with it like with a classic desktop explorer: tree + list, multi-select,
context menus, keyboard shortcuts, drag-and-drop, upload/download, copy/move across repositories, rename, delete and search.

The same UI is delivered by these hosts:

| Host | Project | Transport |
|------|---------|-----------|
| WebService | `AbstractFileSystem.Explorer.WebService` | real HTTP (Kestrel), multi-user, profiles per authenticated user |
| Desktop (WinForms + WebView2) | `AbstractFileSystem.Explorer.Desktop` (`AFS-Explorer.exe`) | **in-memory ASP.NET Core bridge** (TestServer, `app://local`), no TCP port |
| ProxyService (Windows service) | `AbstractFileSystem.ProxyService` (`AFS-ProxyService.exe`) | real HTTP/HTTPS (Kestrel) **plus** SFTP/SCP, remotely administrable from the Desktop |

Host-specific comfort features (native icons, shell verbs, "open with", reveal in Windows Explorer, file clipboard,
native drag-out) are provided by an optional **shell convenience provider** and are announced to the UI as capabilities.
The UI only enriches its behavior when a capability is present - it never depends on it.

## Positive differentiation

- **One UI, two hosts**: no duplication between web and desktop. The desktop host runs the very same ASP.NET Core pipeline
	in-memory (SmartStandards AspNetCoreTemplate `WebViewAspNetCoreAdapter`).
- **Any repository can be mounted**: everything that implements `IAfsRepository` (also remote via UJMW) becomes a folder.
	Copy/move between different repositories works through the generic OTP content API.
- **User-specific mount trees**: `IAfsMountTreeStore` + `IAfsProfileContext` make the composition per user/profile.
- **Transportable contracts**: `IAfsExplorerService` and `IAfsMountConfigurationService` are synchronous, DTO-based and
	UJMW-exposable, so other clients (e.g. TypeScript via `CreateServiceProxy`) can consume them.
- **No build toolchain for the UI**: framework-free HTML/CSS/JS, embedded as resources into the Explorer assembly.
- **No P/Invoke**: the Windows provider uses only Windows Forms / System.Drawing / ProcessStartInfo.

## Getting started

### WebService

1. Configure `appsettings.json` (section `AfsExplorer`):
	 - `DefaultMountPoints`: initial mounts for profiles without saved configuration.
	 - `AllowedLocalRoots`: if not empty, only directories below these roots can be mounted with the `local` provider
		 (**recommended for any service reachable by others**).
	 - `MountStoreDirectory`: where `mounts.<profile>.json` files are stored (default: `<app>/MountTrees`).
	 - `AllowMountConfiguration`: enables the mount dialog.
2. Start the project `AbstractFileSystem.Explorer.WebService` (profile `AFS-Explorer.WebService`).
3. Browse to `http://localhost:5280/afs-explorer/`.

### Desktop

1. Start `AbstractFileSystem.Explorer.Desktop` (requires the WebView2 runtime).
2. Initial mounts: `/Home` (user profile) and `/Drives/<letter>` for every ready drive.
3. The configuration is stored in `%APPDATA%\AFS-Explorer\mounts.<user>.json`.

### ProxyService (Windows service)

Installable Windows service that serves the explorer UI and the UJMW repository over HTTP/HTTPS and the same mount tree
via SFTP/SCP. Mounts and connections are configured remotely from the Desktop (backend administration), the security
configuration stays in `appsettings.json`.

- Step-by-step setup (administration key, HTTPS CA, connectors): [proxyservice-quickstart.md](proxyservice-quickstart.md)
- Reference (SSH users, host key, limits, architecture): [ssh-setup-howto.md](ssh-setup-howto.md)

### Integrating into an own ASP.NET Core host

```csharp
builder.Services.AddControllers().AddNewtonsoftJson();
builder.Services.AddAfsExplorer((AfsExplorerOptions options) => {
	options.HostKind = "WebService";
	options.MountTreeStore = new AfsJsonFileMountTreeStore(storeDirectory);
});

WebApplication app = builder.Build();
app.MapControllers();
app.MapAfsExplorer();
```

## Advanced usage

### Custom repository providers

Implement `IAfsRepositoryProviderFactory` (descriptor with `ProviderType`, `DisplayName`, `SettingNames` and
`CreateRepository(AfsMountPointDefinition)`) and add it to `AfsExplorerOptions.ProviderFactories`. If the list stays
empty, `local` (unrestricted!) and `ujmw` are registered by default. The mount dialog lists all registered provider types
and their setting names.

Use case: mounting a database-backed `DbStore` repository or the OneDrive connector next to local folders.

#### Provider specific folder icons

The descriptor can deliver an own icon for the root folder of its mounts (`RootFolderIcon`) and for the sub folders
within them (`SubFolderIcon`). An `AfsProviderFolderIcon` consists of an `ImageUrl` (preferably a self-contained data
URL, see `AfsBuiltInFolderIcons.CreateFromSvg`) and `IsOverlay`: overlays are drawn small onto the original folder
symbol (bottom right), otherwise the image replaces the folder symbol completely (also a native icon of the host). The
UI maps the directories via `AfsExplorerEntry.ProviderType`.

| Provider type | Root folder | Sub folders |
|---------------|-------------|-------------|
| `onedrive` | OneDrive cloud (replaces) | generic |
| `ftp`, `sftp` | network drive with globe (replaces) | generic |
| `git` | 'git' lettering (overlay) | 'git' lettering (overlay) |

### Remote connections (FTP/FTPS, SFTP, Git)

If `AfsExplorerOptions.RemoteConnectionManager` is set, the provider types `ftp`, `sftp` and `git` are registered. The
connections (incl. their secrets, stored protected via `IAfsSecretProtector`) are managed server-side in the provider setup
of the mounts dialog (tabs 'FTP / SFTP connections' and 'Git connections') - a mount only references a connection
(`ConnectionId`) and an optional `RootPath`.

Git connections (`AfsGitConnector`) work with every Git server offering HTTPS access (GitHub, Azure DevOps, GitLab, Gitea,
...) via the Git smart HTTP protocol - without a local clone and without platform specific APIs:

| Setting | Meaning |
|---------|---------|
| Repository URL | the HTTPS URL used for `git clone` (no credentials; HTTP only with `Allow HTTP URLs`) |
| Branch | empty = default branch of the repository |
| Authentication | `Token` (HTTP Basic with a personal access token as password - GitHub and Azure DevOps PATs), `Bearer` (e.g. Microsoft Entra access token), `Anonymous` |
| Read-only | no commits; otherwise every change is committed and pushed immediately |
| Commit author | name / e-mail of the generated commits |

The connector instance per connection and root path is shared (it caches the branch snapshot); changing or deleting a
connection disposes it and invalidates the mount trees.

### Caching of mounts

Every mount is accessed in **real time** by default - the connectors themselves do not cache implicitly. The checkbox
'Cache' in the mount editor (`AfsMountPointDefinition.EnableCaching`) explicitly wraps the mounted repository into an
`AfsCachingPipe` (core pipe layer, `AbstractFileSystem.Common`):

| Aspect | Behavior |
|--------|----------|
| Metadata | listings, searches, attributes, capabilities and value ranges are cached in memory for `MetadataTimeToLive` (default 30 s) |
| Contents / thumbnails | cached on disk; valid as long as the stamp `FileSizeBytes` + `TimeOfLastWrite` of the source file is unchanged |
| Sources without `TimeOfLastWrite` (e.g. Git) | contents additionally expire after `UnstampedContentTimeToLive` (default 5 min) |
| Writes through the explorer | invalidate the metadata and the cached contents of the affected files immediately |
| Changes made directly at the source | become visible after the metadata TTL (contents: as soon as the stamp changes / the TTL expired) |
| Size limit | `MaxSizeBytesPerMount` (default 512 MB, LRU eviction); larger files are always read in real time |
| Directory | `MountCache.CacheDirectory`, default `%LOCALAPPDATA%\AFS-Cache\<HostKind>\<hash of the origin identity>` |

The settings are configured via `AfsExplorerOptions.MountCache` in `AddAfsExplorer`.

### Profiles

`AfsExplorerOptions.ProfileContextFactory` resolves the profile per request (registered scoped). The WebService uses the
authenticated user name (`AfsHttpProfileContext`), the desktop host the Windows user name (`AfsFixedProfileContext`).

### Shell convenience

`IAfsShellConvenienceProvider` (default `AfsGenericShellConvenienceProvider` = no native features). The Windows
implementation `AfsWindowsShellConvenienceProvider` needs a control of the UI thread for clipboard/drag-out. If
`RequiresLocalPaths` is true and a file comes from a non-local repository, it is exported to a temp file before a shell
operation (open, verbs, clipboard, drag-out).

## Requirements

| # | Requirement | Realization |
|---|-------------|-------------|
| R1 | Same explorer UI in WebService and WinForms/WebView2 host | Embedded UI in `AbstractFileSystem.Explorer`, served by `MapAfsExplorer` |
| R2 | Desktop host uses an in-memory ASP.NET bridge | T4 snapshot `WebViewAspNetCoreAdapter` (TestServer, `app://local`) |
| R3 | Directory tree composed of arbitrary AFS providers | `AfsMountTree`, `AfsRepositoryProviderRegistry`, `IAfsRepositoryProviderFactory` |
| R4 | User-specific mount tree | `IAfsMountTreeStore`, `IAfsProfileContext`, `AfsExplorerSessionManager` |
| R5 | Application host abstraction | `IAfsExplorerApplicationHost` (`HostKind`, display name, mount configuration permission) |
| R6 | Optional provider/host capabilities | `IAfsShellConvenienceProvider` + capability flags in `AfsExplorerHostInfo` |
| R7 | Power-user UI (context menus, drag-and-drop, move, multi-select, shortcuts) | `Ui/app.js` |
| R8 | Copy/move across repositories | `AfsContentTransfer` via OTP push/pull (1 MiB chunks) |
| R9 | Contracts transportable via UJMW | synchronous methods, DTOs, routes `<prefix>/api/explorer` and `<prefix>/api/mounts` |
| R10 | No Windows interop via P/Invoke | Windows provider based on WinForms/System.Drawing/ProcessStartInfo |

## Most important artifacts (bottom-up)

| Artifact | Project | Purpose |
|----------|---------|---------|
| `AfsMountPointDefinition` | Explorer.Contract | `MountPath`, `ProviderType`, `IsReadOnly`, `EnableCaching`, `Settings` |
| `IAfsRepositoryProviderFactory` | Explorer.Contract | creates repositories for a provider type |
| `IAfsMountTreeStore` / `IAfsProfileContext` | Explorer.Contract | persistence and profile resolution |
| `IAfsExplorerService` | Explorer.Contract | UJMW service consumed by the UI |
| `IAfsMountConfigurationService` | Explorer.Contract | provider types and mount configuration |
| `IAfsShellConvenienceProvider` | Explorer.Contract | optional native comfort features |
| `AfsPathUtil` | Explorer | normalized virtual paths (`/a/b`, no `..`) |
| `AfsMountTree` | Explorer | resolution longest-path-first, virtual intermediate folders |
| `AfsContentTransfer` | Explorer | chunked read/write/copy through the OTP API |
| `AfsExplorerService` | Explorer | listing, search, create/rename/move/copy/delete, upload, shell delegation |
| `AfsExplorerAspNetExtensions` | Explorer | `AddAfsExplorer`, `MapAfsExplorer`, content endpoints (`content/download`, `content/upload`, `content/icon`) |
| `AfsWindowsShellConvenienceProvider` | Explorer.Windows | icons, verbs, open with, terminal, reveal, clipboard, drag-out |

### Semantics of repositories within the explorer

- A repository is treated as **hierarchical** if it offers the attribute `Directory`. Directories are enumerated via
	`GetValueRange("Directory", "<dir>/*")` and created/removed via `TryAddToValueRange` / `TryRemoveFromValueRange`.
- Non-hierarchical repositories show all files flat in the root of the mount.
- The first attribute of `GetAvailableAttributes()` is the file key. If it is `FileFullName`, moves within the same mount
	use `UpdateKey`, otherwise `UpdateAttributes` (`Directory` / `FileName`).
