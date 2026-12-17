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

### Git-Connector: live verification and AFS-Explorer integration

**Context:** `AfsGitConnector` (see [epic-git-connector.md](epics/epic-git-connector.md)) is implemented and tested against `git http-backend`.

**Goal:**
- Live test against GitHub (PAT) and Azure DevOps (PAT via Basic, Entra ID token via Bearer); document the negotiated protocol tier of Azure DevOps.
- Provider factory `git` for the AFS-Explorer mount configuration (secret = token, from the secret store) and mount editor fields (repository URL, branch, root path, read-only, commit author).
