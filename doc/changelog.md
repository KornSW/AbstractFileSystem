# Change log
This files contains a version history including all changes relevant for semantic Versioning...

*(it is automatically maintained using the ['KornSW-VersioningUtil'](https://github.com/KornSW/VersioningUtil))*


## Upcoming Changes

*(none)*



## v 2.5.0
released **2026-12-18**, including:
 - **new Feature**: now offering a Target for .NET 10
 - **new Feature**: AFS-Explorer (configurable mount tree of arbitrary AFS providers) with a WebService host and a WinForms/WebView2 desktop host (see `doc/afs-explorer.md`)
 - **new Feature**: OneDrive connector can browse into folders shared by others (`remoteItem` shortcuts in 'My files')
 - **new Feature**: AFS-Explorer opens external links (like the Microsoft login) in the default browser when hosted in a WebView (`IAfsShellConvenienceProvider.TryOpenExternalUrl`, `IAfsExplorerService.OpenExternalUrl`); simplified OneDrive connection setup (generated connection id, combobox in the mount editor)
 - **new Feature**: Git-Connector (`KornSW.AFS.GitConnector`): any Git repository (GitHub, Azure DevOps, GitLab, ...) as `IAfsRepository` via the Git smart HTTP protocol - without clone, platform neutral Basic/Bearer authentication, one commit per write operation (see `doc/epics/epic-git-connector.md`)
 - **new Feature**: AFS-Explorer supports Git repositories as mount provider type `git` (server-side Git connections in the provider setup: repository URL, branch, authentication `Token`/`Bearer`/`Anonymous`, read-only, commit author; tokens are stored protected, HTTP URLs only with explicit opt-in); changed FTP/SFTP/Git connections now invalidate the cached mount trees
 - **new Feature**: `AfsCachingPipe` implemented (was a pass-through stub): metadata cache in memory (TTL, default 30 s), contents and thumbnails on disk (LRU size limit, validated via `FileSizeBytes` + `TimeOfLastWrite`, sources without time stamp like Git additionally expire after 5 min), invalidation on every write through the pipe; `BuildIdentityRelatedCacheDir` is now public and SHA256 based (no sub directories caused by Base64 '/')
 - **new Feature**: AFS-Explorer mounts can enable caching per mount (`AfsMountPointDefinition.EnableCaching`, checkbox 'Cache' in the mount editor, settings via `AfsExplorerOptions.MountCache`) - without the checkbox a mount stays a pure real-time access
 - **new Feature**: provider types can deliver own folder icons for the mount root and the sub folders (`AfsProviderTypeDescriptor.RootFolderIcon` / `SubFolderIcon`, `AfsProviderFolderIcon` with `ImageUrl` + `IsOverlay`, `AfsExplorerEntry.ProviderType`); built-in: OneDrive cloud, network drive with globe for FTP/SFTP, 'git' overlay for Git (root and sub folders)
 - **new Feature**: `AFS-Explorer.SshService` became **`AFS-ProxyService`** (project `AbstractFileSystem.ProxyService`, built on the SmartStandards `WindowsServiceWithAspNetCoreTemplate`): installable as Windows service (`InstallService ... LaunchProfile=SelfHost --start`, `OpenFirewall`, self-hosting HTTPS certificate) and serving UJMW over HTTP/HTTPS **and** SFTP/SCP in one process (shared mount store, secret store and connections); mounts and connections are configured remotely from the AFS-Explorer Desktop via the token protected backend administration, the security configuration stays in `appsettings.json` (see `doc/ssh-setup-howto.md`; step-by-step guide incl. administration key and HTTPS CA: `doc/proxyservice-quickstart.md`)
 - **build**: all `.nuspec` files contain the KVU pre-processor configuration (`versioningTwins` + `dependencySync` with SEM-SAFE constraints from the net8.0/net10.0 source projects)
 - **refactoring**: `AfsRemoteRepositoryBase`, `AfsRemoteSessionPool` and `IAfsRemoteFileSession` moved from the FTP connector into `AbstractFileSystem.Common` (namespace `System.IO.Abstraction`)
 - **refactoring**: `DevLogger` (SmartStandards.Logging T4 snapshot, namespace `Logging.SmartStandards.CopyForAbstractFileSystem`) is now embedded into `AbstractFileSystem.Common` (`.tt` in the net10.0 target) and linked as generated `.cs` into the net8.0/net48 targets and all connector projects (FTP, Git, OneDrive)
 - **refactoring**: project files normalized to the SDK-style standard (sections, canonical BUILD, `NET_CORE;NET_8_[;NET_10_]` symbols instead of `NET5`); build output moved from `dist\bin-<tfm>` to `dist\Shared\<tfm>` (all `.nuspec` files adapted, new `.nuspec` files for the FTP and Git connectors); runnable artifacts build flat into their own folders (`dist\AfsExplorer-WebService`, `dist\AfsExplorer-Desktop`, `dist\AfsProxyService`, `dist\AfsTestApp`, `dist\AfsDemoWebService`), tests into `dist\Test\<tfm>`
 - (.NET 6 was removed)
 - -



## v 2.4.0
fail

## v 2.3.0
fail

## v 2.2.0
released **2025-06-03**, including:
 - **new Feature**: Removed .NET 46 and enabled .NET 8



## v 2.1.3
released **2025-05-07**, including:
 - new revision without significant changes



## v 2.1.2
released **2025-02-26**, including:
 - Added Targets for .NET 4.8 and 8.0



## v 2.1.1
released **2025-01-16**, including:
 - removed upper-bound major version constraints for peer dependencies
 - Updated UJMW to 4.0.1



## v 2.1.0
released **2024-03-15**, including:
 - **new Feature**: Added 'AfsAttributeType.ObjectGraph' and 'AfsAttributeDescriptor.SchemaDefinition'


## v 2.0.0
released **2024-02-25**, including:
 - Adjusted some contract signatures to support block wise up/downloads  (**breaking Change**)



## v 1.0.1
released **2024-02-09**, including:
 - Added new Solution Structure - Now ready to RESTART in 2024



## v 1.0.0
released **2019-07-24**, including:
 - initial Version (migrated from private repository)



