# Change log
This files contains a version history including all changes relevant for semantic Versioning...

*(it is automatically maintained using the ['KornSW-VersioningUtil'](https://github.com/KornSW/VersioningUtil))*


## Upcoming Changes

* **new Feature**: now offering a Target for .NET 10

* **new Feature**: AFS-Explorer (configurable mount tree of arbitrary AFS providers) with a WebService host and a WinForms/WebView2 desktop host (see `doc/afs-explorer.md`)

* **new Feature**: OneDrive connector can browse into folders shared by others (`remoteItem` shortcuts in 'My files')

* **new Feature**: AFS-Explorer opens external links (like the Microsoft login) in the default browser when hosted in a WebView (`IAfsShellConvenienceProvider.TryOpenExternalUrl`, `IAfsExplorerService.OpenExternalUrl`); simplified OneDrive connection setup (generated connection id, combobox in the mount editor)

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



