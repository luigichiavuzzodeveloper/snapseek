# Progress

| Phase | Status |
|---|---|
| 1. Skeleton | done |
| 2. Core - search | done |
| 3. Core - indexing | done |
| 4. App - launcher | todo |
| 5. Live updates | todo |
| 6. UI polish | todo |
| 7. Settings | todo |
| 8. Extras | todo |
| 9. Performance | todo |
| 10. Distribution | todo |

## Phase 1 - Skeleton
Done: `Snapseek.sln` with Snapseek.Core (warnings as errors), Snapseek.App (WPF, PerMonitorV2
manifest), Snapseek.Tests (xUnit); `.gitignore`, `.editorconfig`, `.gitattributes`,
`Directory.Build.props`, `global.json`, GPL-3.0 `LICENSE`, `docs/`.

Known issues: none.

## Phase 2 - Core: search
Done:
- `FileIndex`: struct-of-arrays index (offset, length, parent, flags, mtime, path length per entry),
  one shared name buffer plus a folded copy; contiguous child blocks + side lists for live additions;
  tombstone removal; `Compact()`; `FindPath` / `GetFullPath`.
- `CharFolding`: length-preserving lowercase + accent stripping (Latin/Greek), so match positions map 1:1.
- `SearchEngine`: vectorized scan of the folded buffer for the most selective token, parallel partitions,
  top-K heaps; tiers prefix > word start > substring > fuzzy; fuzzy pass only when needed; all tokens
  must match; bonuses for folders (query ending in `\`), boosted paths, short paths, exact names;
  highlight ranges.
- 64 unit tests (prefix, word starts, camelCase, digits, fuzzy, multi-word, accents, case, long paths,
  Unicode incl. surrogate pairs, ranking, limits, cancellation, parallel = sequential).

Known issues: tokens containing an inner path separator are matched literally against names.

## Phase 3 - Core: indexing
Done:
- `FileScanner`: breadth-first walk with `FileSystemEnumerable` (no string per file: names are copied
  straight from the OS buffer into the index), one background-mode thread per root
  (`THREAD_MODE_BACKGROUND_BEGIN`: low CPU and I/O priority), inaccessible folders skipped and counted,
  junctions/symlinks listed but not entered (cloud placeholders are entered), progress reports.
- `ExclusionRules`: absolute folders (`%SystemRoot%`), relative sequences (`AppData\Local\Temp`),
  folder names (`$Recycle.Bin`, `System Volume Information`, `node_modules`, `.git`, `obj`, `bin`),
  hidden/system attributes; a fingerprint stored with the index.
- `IndexStore`: versioned binary format with header/trailer, atomic temp-file + move, structural
  validation on load (no cycles, ranges consistent), compaction before save.
- `FileLog`: rotating local log written on a background thread.
- Tests on temporary folders: recursion, timestamps, exclusions, hidden files, junction loops,
  access-denied folders, cancellation, multi-root merge, persistence round trip, version/truncation/
  corruption rejection, log rotation (86 tests total).

Known issues: none.
