# Epic: High-frequency storage and path-aware query fast paths

Status: planned / analysis, not implemented. 2026-12-31.
Stress-test consumer: [FUSE-fx JSON filesystem database engine](https://github.com/SmartStandards/FUSE-fx.DynDB-JSONfs/blob/master/doc/epics/epic-jsonfs-database-engine.md).

## 1. Motivation and binding constraints

AFS must serve both abstract DMS-style areas and real hierarchical filesystem workloads. A JSON database can generate thousands of small keyed reads, writes, metadata requests and directory searches. A broad traversal or remote metadata roundtrip per record is unacceptable for a hot path. Optimize existing provider implementations and pipes, not the public abstraction. **IAfsRepository, its signatures, transport DTOs and capability contract must not be extended or changed for this epic.** No new required provider interface, no special JSONfs protocol, no dependency on FUSE. Preserve existing MINIMATCH/GLOB semantics, area abstractions, authorization, paging, OTP locking and return/error behavior. Internal helpers and provider-native implementation optimizations are allowed. JSONfs is a demanding benchmark, not an architectural dependency.

## 2. Source inspection and findings

Current master source inspected at concept stage:

| Artifact | Observed behavior / opportunity |
|---|---|
| AbstractFileSystem.RepositoryContract/IAfsRepository.cs | SearchFilesByAttribute ANDs attribute filters; AreaPath supports MINIMATCH/GLOB and direct-child pattern. GetValueRange lists managed area values. Exact file-key methods and batched LoadFileAttributes already exist. |
| AbstractFileSystem/AfsLocalRepository.cs | Exact Directory without '*' already lists immediate files using SafeGetFiles. Wildcard directory branch appends '/*', enumerates from root then matches full file keys. Name-only LoadFileAttributes already avoids per-file filesystem metadata. Improve classification, prefix pruning, allocation and metadata reuse, not a second exact-directory implementation. |
| AbstractFileSystem/Connectors/Remote/AfsRemoteRepositoryBase.cs | Exact Directory already calls ListEntries once; wildcard branch CollectFilesRecursive("/") before filtering. Session pool and listing invalidation exist. Optimize subtree selection, direct key lookup, metadata reuse and write-heavy cache invalidation centrally. |
| AbstractFileSystem.OneDriveConnector/AfsOneDriveConnector.cs | Exact Directory already uses ListChildren; other filters enumerate recursively from root. LoadFileAttributes may issue one metadata lookup per key. Graph paging, selected attributes and shared-folder remote anchors require careful handling. |
| AbstractFileSystem/Pipes/AfsAggregationPipe.cs | Already has literal prefix extraction, mount pruning, filter translation, postfilters and per-source limit. Reuse these concepts; inspect residual filter and shadowed-mount paging correctness and unnecessary global sort/metadata reads. |
| AbstractFileSystem/Pipes/AfsCachingPipe.cs | Existing TTL metadata cache, disk content cache and mutation invalidation (documented in changelog). Audit correctness and cost for frequent small writes; avoid adding another general cache. |
| Other providers | Git, FTP/SFTP concrete sessions, embedded resources, proxy/bridges, legacy DbStore and duplicate local implementation in OneDrive tree require full inventory and review. No claims yet about their complete execution paths. |

Paths are relative to dotnet/src unless otherwise noted. Important discovery: exact Directory fast paths already exist in three providers; optimize remaining cases and ensure consistent semantics. Detection via Contains("*") alone does not classify all potential glob syntax. Determine supported grammar from Minimatcher and existing tests before changing behavior. Do not equate exact Directory with Directory ending in /*: the latter may select child areas rather than files directly in the parent. Check FileFullName separately.

## 3. Top-down existing API usage

Illustrative calls, no API addition:

```csharp
Dictionary<string, string> filter = new Dictionary<string, string>();
filter[AfsWellknownAttributeNames.Directory] = "/records/trades";
string[] keys = repository.SearchFilesByAttribute(
  filter, AfsWellknownAttributeNames.FileFullName, 100, 0
);
```

This is the existing direct-file listing path. For a managed directory value range, use GetValueRange with the existing AreaPath pattern to enumerate direct child areas. For a path-key provider, use CheckFileExists, keyed content operations, or a FileFullName literal filter where appropriate; do not assume all AFS keys are paths. JSONfs must not need an interface extension.

## 4. Internal query planning

Design a single internal pattern classification/planning concern reusable by providers/pipes where practical, reusing existing helpers rather than parallel implementations. Classify conservatively, based on actual attribute descriptor and glob grammar: exact key, exact area, direct-child pattern, simple leaf pattern, recursive literal-prefix subtree, general glob, non-path/DMS attribute. Retain residual matcher when a native operation is only a superset.

| Shape | Candidate optimization |
|---|---|
| Exact path key | Direct keyed lookup/stat or native equivalent; no root traversal. |
| Exact Directory | Native direct listing; no full glob evaluation; existing fast paths reused. |
| Direct-child area glob | Enumerate only relevant parent/child area level via native directory operation; distinguish area values from files. |
| Literal prefix + recursive suffix | Start at deepest safe literal ancestor, not repository root; traverse only needed descendants. |
| Simple leaf wildcard | Native mask only when equivalent; otherwise narrow enumeration and residual glob. |
| Complex glob/negation/braces/classes/escaping | Correct fallback; safe prefix only if proven. Compile/reuse matcher per request where supported. |
| Additional attribute filters | Push down safe predicates and acquire only filter/sort/result metadata; preserve AND semantics. |
| Abstract DMS areas | Preserve provider semantics; use backend indexed equality/prefix queries where supported, never reinterpret tags as directories. |

Normalize carefully without changing case, escaping, slash/root or Unicode semantics. Preserve mount boundaries, path traversal protection, symlink/reparse restrictions, authorization and shared remote anchors. Compare results with reference matcher and provider baseline; document and explicitly test any existing semantic bug fixes rather than hiding them as optimizations.

## 5. Provider-specific implementation investigation

- Local/SMB: native directory enumeration, reuse returned FileInfo/stat data where available, no redundant existence probes, minimal allocation for name-only listings. Compare bounded top-k with full sorting using original comparator and tie behavior; do not stop enumeration early unless order is guaranteed. SMB is a key benchmark even when accessed via local filesystem provider.
- Remote base / FTP / SFTP: count LIST/stat/open/close calls; narrow subtree, reuse listings and metadata within valid freshness windows, avoid unnecessary preflight, use existing session pool safely under concurrency. Inspect directory creation/rename/delete invalidation and OTP cleanup. Do not skip required authorization or lock checks.
- OneDrive: narrow native children listing with paging and selected metadata where equivalent, avoid N+1 parent/item resolution, preserve remoteItem anchor semantics and throttling behavior. Do not assume Graph search equals glob.
- Git: inspect tree lookup, subtree traversal, blob reads, connection/session cost and commit-per-write limitations. Not automatically suitable as a high-frequency mutable database.
- Embedded: precompute immutable path index where beneficial; no mutation support invented.
- DbStore/DMS: audit active vs legacy/commented implementations; native indexed equality/prefix only where semantic parity holds.
- Aggregation: route to only relevant mounts, preserve translated filters, ownership and shadowing; global sorting/paging correctness even with postfilters. Avoid opening unrelated providers.
- Caching pipe: reuse existing cache; targeted invalidation of relevant keys and directory listings after mutations; TTL and external mutation semantics explicit, never stale reads silently violate established behavior.
- Explorer/proxy/UJMW: preserve existing protocol, avoid repeated descriptor retrieval and unnecessary calls through existing operations; measure network call count. No new transport endpoints required by this epic.

## 6. High-frequency read/write paths

Audit exact-key existence and content retrieval, batched attribute reads and OTP begin/push/pull/complete lifecycle. For small JSON documents use existing single-chunk content operations, reduce redundant opens/stat calls, reuse buffers safely where measured, minimize repeated path normalization and dictionary construction. Optimize provider-native session and handle use without weakening locking, permission checks or failure signaling. Review parallel independent key access and bounded resource usage; prevent leaked OTPs on failure. No generic write-behind in AFS: JSONfs owns database-level queue, journal and consistency. Existing AFS overwrite contract truncates at begin; do not claim atomic replacement or fsync guarantees. Document actual provider durability/rename behavior and safe limitations; JSONfs must choose recoverable storage protocol accordingly. Do not silently change overwrite behavior or contract.

## 7. Requirements and tests

| ID | Requirement |
|---|---|
| A01 | No IAfsRepository/DTO/signature changes, no new required public interface. |
| A02 | Exact file and area fast paths without unrelated subtree enumeration where provider semantics permit. |
| A03 | Safe literal-prefix pruning and direct-child semantics for path glob queries. |
| A04 | Preserve all filter/sort/page semantics and result keys; reference parity tests including complex patterns. |
| A05 | Avoid metadata I/O for name-only operations; reuse listing metadata and batch native access when supported. |
| A06 | Provider-specific profiling, including local/SMB, FTP/SFTP, OneDrive, Git and active additional providers. |
| A07 | Correct authorization, root/mount boundaries, OTP lifecycle, errors, cache invalidation and external-change behavior. |
| A08 | No cross-cutting duplicate planner/cache or JSONfs runtime dependency. |
| A09 | Measure real and instrumented workloads, document provider limitations. |

Test exact paths, missing paths, root, nested and empty areas, direct vs recursive globs, brackets/question marks/escaping supported by baseline grammar, case/Unicode, dot files, mixed filters, sort ties, ascending/descending, limit/skip, mount shadowing, permissions, disappearing files, parallel reads/writes, network interruption, OTP expiration/cleanup and cache invalidation. Assert call counts: direct listing does not enumerate unrelated directories; keyed operation does not scan root; name-only listing avoids individual stat calls where possible. Test against fake/instrumented providers and real local/SMB plus remote integration environments when available. Do not assume equivalence from timing alone.

## 8. Milestones

1. Inventory all current providers, common helpers/pipes and tests; read provider-specific skills and establish measured baselines.
2. Define conservative internal pattern classification and reference semantic fixtures; consolidate existing prefix helpers where applicable.
3. Optimize local/SMB paths and metadata projection; regression tests.
4. Optimize remote base and concrete FTP/SFTP, then OneDrive, Git and remaining active providers according to measurements.
5. Optimize aggregation/caching and high-frequency OTP content operations without contract changes.
6. Cross-provider benchmark and publish workload/provider matrix; update skills and docs.

Benchmark 1k/10k/100k files, flat and partitioned, 0.5–16 KB JSON, keyed read/write, direct listing, subtree query, batch attributes, mixed workloads, cold/warm cache, local and SMB plus remote latency. Record p50/p95/p99, throughput, allocations, directories visited, metadata/network calls and bytes. Establish targets from baseline; do not invent speedup figures. Maintain net48/C# 7.3 shared-source compatibility and net8/net10 builds. Follow existing SmartStandards rules.

## 9. Open decisions

Exact classifier implementation, reuse of existing helper(s), provider-specific native semantics, comparator/tie preservation, benchmark thresholds, actual AFS durability behavior. Full provider audit and benchmarks are future implementation work; this epic records initial source findings, not completed optimization.

## Database-safe local enumeration
AfsLocalRepository(rootDir, strictEnumeration: true) propagates access and I/O failures instead of treating inaccessible directories as empty. A missing child directory is normal only after probing the repository root. Existing explorer behavior remains the default. Content push releases the consumed handle even on failure and flushes completed writes to disk. No IAfsRepository change. Remote provider qualification remains required.
