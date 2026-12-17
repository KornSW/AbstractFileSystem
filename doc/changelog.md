# Change log
This files contains a version history including all changes relevant for semantic Versioning...

*(it is automatically maintained using the ['KornSW-VersioningUtil'](https://github.com/KornSW/VersioningUtil))*


## Upcoming Changes

* **new Feature**: now offering a Target for .NET 10

* **new Feature**: AFS-Explorer (configurable mount tree of arbitrary AFS providers) with a WebService host and a WinForms/WebView2 desktop host (see `doc/afs-explorer.md`)

* **new Feature**: OneDrive connector can browse into folders shared by others (`remoteItem` shortcuts in 'My files')

* **new Feature**: AFS-Explorer opens external links (like the Microsoft login) in the default browser when hosted in a WebView (`IAfsShellConvenienceProvider.TryOpenExternalUrl`, `IAfsExplorerService.OpenExternalUrl`); simplified OneDrive connection setup (generated connection id, combobox in the mount editor)

* **new Feature**: Git-Connector (`KornSW.AFS.GitConnector`): any Git repository (GitHub, Azure DevOps, GitLab, ...) as `IAfsRepository` via the Git smart HTTP protocol - without clone, platform neutral Basic/Bearer authentication, one commit per write operation (see `doc/epics/epic-git-connector.md`)

* **new Feature**: AFS-Explorer supports Git repositories as mount provider type `git` (server-side Git connections in the provider setup: repository URL, branch, authentication `Token`/`Bearer`/`Anonymous`, read-only, commit author; tokens are stored protected, HTTP URLs only with explicit opt-in); changed FTP/SFTP/Git connections now invalidate the cached mount trees

* **build**: all `.nuspec` files contain the KVU pre-processor configuration (`versioningTwins` + `dependencySync` with SEM-SAFE constraints from the net8.0/net10.0 source projects)

* **refactoring**: `AfsRemoteRepositoryBase`, `AfsRemoteSessionPool` and `IAfsRemoteFileSession` moved from the FTP connector into `AbstractFileSystem.Common` (namespace `System.IO.Abstraction`)

* **refactoring**: `DevLogger` (SmartStandards.Logging T4 snapshot, namespace `Logging.SmartStandards.CopyForAbstractFileSystem`) is now embedded into `AbstractFileSystem.Common` (`.tt` in the net10.0 target) and linked as generated `.cs` into the net8.0/net48 targets and all connector projects (FTP, Git, OneDrive)

* **refactoring**: project files normalized to the SDK-style standard (sections, canonical BUILD, `NET_CORE;NET_8_[;NET_10_]` symbols instead of `NET5`); build output moved from `dist\bin-<tfm>` to `dist\Shared\<tfm>` (all `.nuspec` files adapted, new `.nuspec` files for the FTP and Git connectors); runnable artifacts build flat into their own folders (`dist\AfsExplorer-WebService`, `dist\AfsExplorer-Desktop`, `dist\AfsExplorer-SshService`, `dist\AfsTestApp`, `dist\AfsDemoWebService`), tests into `dist\Test\<tfm>`

- (.NET 6 was removed)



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



