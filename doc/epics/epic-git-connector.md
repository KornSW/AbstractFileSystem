# Epic: Git-Connector (Git repositories as `IAfsRepository` - without a clone)

## Status

Part A (connector) is implemented: project `AbstractFileSystem.GitConnector` (assembly `KornSW.AFS.GitConnector`, net10.0),
tests in `AbstractFileSystem.GitConnector.Tests`. Part B (AFS-Explorer integration) is implemented as well (see below).

## Motivation

Configuration, documentation and template files often live in Git repositories (GitHub, Azure DevOps, GitLab, ...).
They should be accessible like every other AFS repository - **without** a local clone (no working directory, no
disk space, no `git.exe` on the host) and **without** platform specific code or dependencies.

## Decision: ONE platform neutral connector (no GitHub / Azure DevOps APIs)

Two separate connectors (GitHub REST/GraphQL and Azure DevOps REST) were considered and rejected. All relevant
platforms offer the **Git smart HTTP protocol** (the protocol of the `git` command line client), and that protocol
covers everything we need:

| Requirement | Solution within the Git protocol |
|---|---|
| No clone | `fetch` with `deepen 1` (only the tip commit) and the partial clone filter `blob:none` (only trees) |
| Lazy file contents | `want <blob-id>` for exactly one blob when the content is pulled (cached in a LRU cache) |
| Writing | build the new tree/commit objects in memory, send them as pack via `git-receive-pack` |
| Authentication | plain HTTP `Authorization` header (Basic or Bearer) - exactly what the git client sends |

So there is no platform knowledge in the code and no dependency to platform libraries. Platform APIs would also
have weaker guarantees (e.g. rate limits of REST APIs, size limits of the contents APIs, no atomic multi file commits).

## Part A: Connector

### A.1 Protocol tiers (negotiated at runtime)

| Tier | Server capability | Behavior |
|---|---|---|
| 1 | protocol v2 + `fetch` feature `filter` | `ls-refs` + shallow fetch of trees, blobs on demand (**default for GitHub**) |
| 2 | protocol v0 + `filter` + `allow-(reachable/any)-sha1-in-want` | same as tier 1 via v0 |
| 3 | no filter support | shallow fetch of the complete tip snapshot (guarded by `MaxSnapshotBytes`) |

`PreferProtocolV2=false` forces v0, `PartialFetchFilter=""` forces tier 3. `git-receive-pack` always uses v0
(`report-status`, `side-band-64k`). The SHA-1 object format is required (SHA-256 repositories are rejected).

### A.2 Authentication (generic)

`IAfsGitCredentialSource` provides the complete `Authorization` header value per request:

| Platform | Credential | Credential source |
|---|---|---|
| GitHub | personal access token (classic or fine grained, `contents: read/write`), GitHub App installation token | `AfsGitBasicCredentialSource(null, token)` |
| Azure DevOps | PAT (scope `Code (Read / Read & Write)`) | `AfsGitBasicCredentialSource(null, pat)` |
| Azure DevOps | Entra ID access token (managed identity / service principal, resource `499b84ac-1321-427f-aa17-267ca6975798`) | `AfsGitBearerCredentialSource(() => token)` |
| GitLab / Gitea / Bitbucket | access token or password | `AfsGitBasicCredentialSource(user, token)` |
| public repositories | - | `null` (anonymous) |

- The user name defaults to `git` (some servers reject empty user names; the token is what counts).
- The bearer source asks its delegate for **every request** (token rotation/refresh is the caller's job).
- Credentials are never sent to another origin: redirects are only followed for `info/refs` within the same host
	(moved repository); any other redirect (usually a login page) results in an `UnauthorizedAccessException`.
- Credentials in the URL (`https://user:pat@...`) are rejected by `Validate()`.

### A.3 Mapping to `IAfsRepository`

The connector derives from `AfsRemoteRepositoryBase` (moved from the FTP connector into `AbstractFileSystem.Common`
under `Connectors/Remote`, with the new hooks `RequiresExplicitParentDirectories`, `UseListingCache`, `IsReadOnly`,
`ResolveContentSize`).

| AFS operation | Git |
|---|---|
| list / exists | tree objects of the current snapshot (refreshed after `RefreshIntervalSeconds`) |
| pull content | blob (cache or on-demand fetch); the size is resolved on demand (trees contain no sizes) |
| create / overwrite / append | one commit per operation (`CommitMessageTemplate`, e.g. `Upload 'docs/a.txt'`) |
| rename / move (`UpdateKey`) | one commit (the blob is reused) |
| delete file | one commit |
| create directory | one commit with a placeholder file (`EmptyDirectoryPlaceholderName`, default `.gitkeep`) |
| delete directory | only if empty (except the placeholder) |

- Placeholders are hidden in listings. Directories which become empty keep a placeholder (file system semantics).
- Submodules are hidden; symlinks appear as files containing the link target.
- Writes are serialized per connector. If the branch was changed by someone else in the meantime, the push is
	rejected by the server, the connector reloads the tip and re-applies the operation (`MaxPushRetries`).
	There is no merge on file level: the last writer of a file wins (like on every file system).
- `ReadOnly=true` disables all write operations. `rootPath` restricts the view to a sub directory.
- Timestamps are not provided (would require the history per file).

### A.4 Usage

```csharp
AfsGitConnectionSettings settings = new AfsGitConnectionSettings();
settings.RepositoryUrl = "https://dev.azure.com/org/project/_git/repo"; // or https://github.com/owner/repo.git
settings.Branch = "main"; // empty = default branch (HEAD)
settings.CommitAuthorName = "Config Service";
settings.CommitAuthorEmail = "config-service@example.com";

using (AfsGitConnector repository = new AfsGitConnector(settings, new AfsGitBasicCredentialSource(null, pat), "/config")) {
	Console.WriteLine(repository.TestConnection());
}
```

### A.5 Implementation notes

- Own implementation of pkt-line, pack reading (incl. OFS/REF deltas), pack writing, tree/commit objects and a
	managed inflater (the pack format requires the exact compressed length of each object, which `ZLibStream` does not
	provide). No NuGet dependencies besides the AFS projects.
- `DevLogger` comes from the SmartStandards.Logging T4 snapshot of `AbstractFileSystem.Common` (`.tt` in
	the net10.0 target, generated `.cs` linked into the connector; namespace
	`Logging.SmartStandards.CopyForAbstractFileSystem`) - no package dependency.
- Tests run against the original `git http-backend` (CGI, in-process `HttpMessageHandler`), covering protocol v2
	partial fetch, v0 snapshot mode, all write operations (checked with `git fsck --strict`), concurrent external pushes,
	parallel writes, empty (unborn) repositories, Basic/Bearer authentication and read-only mode.

### A.6 Not verified yet

- Live tests against GitHub and Azure DevOps (with real PATs / Entra tokens). GitHub supports tier 1 (verified via
	capability advertisement). For Azure DevOps the negotiated tier has to be confirmed (fallback tiers exist).

## Part B: AFS-Explorer integration (implemented)

- Provider type `git` via `AfsRemoteRepositoryProviderFactory` (mount settings `ConnectionId` + `RootPath`, like FTP/SFTP).
- Server-side Git connections in `AfsRemoteConnectionManager` (protocol `git`): repository URL, branch, authentication
  `Token` (Basic + PAT) / `Bearer` / `Anonymous`, read-only, commit author; the token is stored protected
  (`IAfsSecretProtector`), HTTP URLs require the opt-in `AllowUnencrypted`. One shared `AfsGitConnector` per connection
  and root path (snapshot cache), disposed and mount trees invalidated when the connection changes.
- UI: mounts dialog, own tab 'Git connections' -> '+ Add Git connection'; the mount editor offers the provider type 'Git repository'.
- Tests: `AfsRemoteConnectionManagerGitTests` (without network access).
- Still open: optional Entra ID token acquisition for Azure DevOps (currently the Bearer token is stored statically).
