# Backlog

## Next Steps

### AFS-Explorer: DOM virtualization of the file list

**Context:** Directory listings are already loaded in two stages: `ListDirectoryQuick` returns the names, and `LoadEntryDetails` then loads size, timestamps and icons in bulk for the visible rows and a prefetch zone around the viewport. However, `renderList()` in `Ui/app.js` still creates one DOM row per entry. For very large folders (roughly 50,000+ entries), building and laying out those rows becomes the bottleneck.

**Goal:** Render only the rows in or near the viewport, using spacer elements above and below so the scroll height stays correct. This applies to both the details view and the thumbnails view.

**Considerations:**
- Selection, focus, the anchor for range selection, rubber-band selection, keyboard navigation (`visibleRowCount`, `thumbColumnCount`), type-ahead, inline rename and drag & drop currently rely on `listBody.children[index]` being the same as `state.view[index]`. These must move to index-based or path-based logic.
- `scrollToFocus()` must work for rows that are not rendered.
- The thumbnails view needs a fixed grid geometry (columns per row based on the pane width and `--thumb-size`).
- Detail loading (`visibleDetailCandidates`) can then use the rendered window directly instead of measuring row positions.
- Optional: style rows with pending details (CSS class `pending`), for example with dimmed detail columns.

### AFS-ProxyService: logging and published template dependencies

**Context:** The ProxyService (see [ssh-setup-howto.md](ssh-setup-howto.md)) runs as Windows service, but `AfsSshServer` and parts of the startup (`Program.cs`) still write operational messages (login failures, bans, rejected exec) via `Console.WriteLine`, which is lost in service mode. The self-hosting / launch profile / ProdMode helpers are an interim source copy, because the published `SmartStandards.WebApiDependencies.net10.0` (10.0.20) does not contain them yet, and the T4 adapters are snapshots of the not yet published template branch.

**Goal:**
- Route the SSH operational messages to `ILogger` / `DevLogger` (Windows event log in service mode), incl. a security audit category.
- Replace the folder `(interim copy of SmartStandards.WebApiDependencies)` by a `PackageReference`, as soon as a package version with `SmartStandardsSelfHosting` is published; regenerate the `(import from GitHub)` snapshots via "Run Custom Tool" once the template branch `10.0` is published.
- Optional: dedicated virtual service account (`NT SERVICE\AFS-ProxyService`) instead of `LocalSystem`.

### Git-Connector: live verification and AFS-Explorer integration

**Context:** `AfsGitConnector` (see [epic-git-connector.md](epics/epic-git-connector.md)) is implemented and tested against `git http-backend`.

**Goal:**
- Live test against GitHub (PAT) and Azure DevOps (PAT via Basic, Entra ID token via Bearer); document the negotiated protocol tier of Azure DevOps.
- Provider factory `git` for the AFS-Explorer mount configuration (secret = token, from the secret store) and mount editor fields (repository URL, branch, root path, read-only, commit author).
