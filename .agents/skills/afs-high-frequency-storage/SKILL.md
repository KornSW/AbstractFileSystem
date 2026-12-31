---
name: afs-high-frequency-storage
description: Guide performance analysis and implementation of high-frequency AFS file access, area filtering, glob fast paths and provider optimization without changing the existing contract.
---

# AFS high-frequency storage

Read the [performance epic](../../../doc/epics/epic-high-frequency-storage.md) from the repository root (actual path: doc/epics/epic-high-frequency-storage.md) and the existing repository-specific skill before implementing.

The FUSE-fx JSON filesystem database is a demanding stress-test consumer: https://github.com/SmartStandards/FUSE-fx.DynDB-JSONfs/blob/master/doc/epics/epic-jsonfs-database-engine.md . This is a documentation reference, never a runtime dependency.

- Never extend or change IAfsRepository, its DTOs or public capability contract for performance. Optimize internally, preserving results, permissions, lock/OTP behavior, errors and transport compatibility.
- Exact Directory fast paths already exist in local, remote base and OneDrive; do not duplicate them. Distinguish exact directory (files directly in that area), child area glob (managed value range), and full file path glob. Do not equate these blindly.
- Classify patterns conservatively with the actual Minimatcher grammar. Prune literal-prefix subtrees; use native exact lookups/direct listings and residual matching when required. Never scan unrelated directories when a narrower equivalent route exists.
- Audit local/SMB, FTP/SFTP, OneDrive, Git, embedded, active DbStore, pipes and proxies individually. Reuse existing aggregation prefix logic and caching/session infrastructure, do not introduce competing implementations.
- Measure directory visits, metadata calls, network roundtrips, allocation and latency before/after. Preserve sorting/paging, case and path semantics, mount ownership, root boundaries and cache invalidation; regression-test fallback patterns.
- Optimize small content operations within existing OTP APIs. Never imply durable or atomic replacement guarantees absent from the contract; overwrite begins by truncating. Database write-behind belongs in JSONfs, not AFS.
- Follow shared-project C# 7.3 and net48/net8/net10 constraints. This is planned work, not an implemented performance guarantee.
