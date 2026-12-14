# Progress

| Phase | Status |
|---|---|
| 1. Skeleton | done |
| 2. Core - search | done |
| 3. Core - indexing | done |
| 4. App - launcher | done |
| 5. Live updates | done |
| 6. UI polish | done |
| 7. Settings | done |
| 8. Extras | done |
| 9. Performance | done |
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

## Phase 4 - App: launcher
Done:
- Core: `IndexService` (load saved index if rules + drives fingerprint match, background re-scan,
  atomic swap, save, LOH compaction after swap), `RecentStore` (frecency, boosts),
  `AppSettings`/`SettingsStore` (JSON, corrupt file kept aside), `HotkeyGesture` (parse/format, alternatives).
- App: single instance (second launch shows the window), `HotkeyManager` (RegisterHotKey on a
  message-only window, MOD_NOREPEAT, availability probe + suggested alternative), tray icon
  (NotifyIcon), launcher window (search box, results with highlighted names and middle-trimmed
  folders, selection with viewfinder corners and ↵, footer count), keyboard: Up/Down (wrap),
  PageUp/PageDown, Ctrl+Home/End, Enter, Ctrl+Enter, Ctrl+C, Esc; click to open; hides on
  deactivation; 30 ms debounce + cancellation per keystroke; async per-extension shell icons;
  screen-reader announcement of the selected result; all strings in `Strings.resx`.
- Verified by running the Release build: first scan of C:\ = 101,597 entries in 4.2 s; search, selection,
  Esc checked with screenshots.
- 113 tests.

Known issues: working set after the first scan was 263 MB (to be profiled in phase 9).
Tray "Settings" opens the launcher until phase 7.

## Phase 5 - Live updates
Done:
- `LiveUpdater`: one FileSystemWatcher per root (64 KB buffer, file + folder names), events turned
  into idempotent "refresh this path" operations, batched every 300 ms, disk access outside the lock,
  folder sub-trees re-scanned (moved-in folders), burst-created parents resolved, hidden/excluded
  ancestors cached so noisy trees (AppData) cost nothing, overflow -> refresh of recently active
  folders (or full re-scan), broken watcher -> recreate + re-scan, changes during a full scan replayed
  after the swap, automatic compaction (CAS swap) when stale slots exceed 5%.
- `IndexService`: periodic low-priority re-scan (settings, default 120 min), `ScanStarting`, `TryReplace`;
  index saved on exit so live changes survive restarts.
- `--verbose` command-line switch for Debug-level logging.
- 13 live-update tests with real watchers (create, delete, rename, folder move in/out, folder rename,
  nested burst, exclusions, hidden files, manual refresh, changes during scan, compaction, hidden churn).
- Bugs found by running the real app and fixed: (1) churn under the hidden AppData folder caused a
  scan of `AppData\Local`; (2) a second launch could not bring the window to the front
  (`AllowSetForegroundWindow` before signalling); (3) a mouse release without a press on a result row
  opened that item - now a full click on the same row is required.
- Verified with the real app: restart loads the saved index (101,597 entries) in 28 ms; a new file is
  searchable within a second.

Known issues: modification times are refreshed only by re-scans (LastWrite is not watched, see D4).

## Phase 6 - UI polish
Done:
- Inter 4.1 (Regular/Medium/SemiBold, SIL OFL) embedded, Segoe UI Variable / Segoe UI fallback.
- `assets/logo.svg` (tile + four viewfinder corners + dot); `tools/Snapseek.IconGen` renders it
  (small SVG subset renderer on WPF) into `assets/app.ico` (16-256 px, PNG frames) and
  `assets/logo-256.png`; the exe and the tray use that icon.
- Animations <= 150 ms: window fade + 97%->100% scale (130 ms), new rows fade/slide in with 8 ms
  stagger (90 ms each, only rows not already shown, so typing does not flicker). Disabled when
  Windows "Animation effects" is off (`SystemParameters.ClientAreaAnimation`).
- Shell icons at 48 px from the system image list (sharp at 150-200 %), 32 px fallback,
  still cached per extension and loaded on a background STA thread.
- Multi-monitor / DPI: PerMonitorV2 manifest; the window is placed on the monitor under the mouse
  in physical pixels (two-pass move to absorb DPI changes).
- Contrast: automated WCAG test over the theme XAML (text, secondary, highlight, chip on panel,
  hover and selection). The selected row uses a lighter folder color, and the hover tint is 3%
  white, because the specified #8A8A99 would fall below 4.5:1 on the accent fill / 5% hover.
- `bench/Snapseek.Bench` started (`query` command against the saved index).
- 128 tests.

Known issues: multi-monitor placement with mixed DPI could only be tested on a single monitor here.

## Phase 7 - Settings
Done:
- `AppSettings` + `SettingsStore` in `%APPDATA%\Snapseek\settings.json` (camelCase JSON, atomic save;
  a corrupt file is kept as `settings.corrupt.json` and defaults are used).
- Settings window (tray menu, or `Snapseek.exe --settings`, also from a second instance):
  shortcut capture box (the global shortcut is released while the box has focus; unavailable
  combinations are flagged and an alternative is suggested), start with Windows
  (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `Snapseek` = `"exe" --background`,
  re-synced at startup if the exe moved), theme Dark / Light / Same as Windows (live preview,
  Cancel reverts), index stats (refresh while open), excluded folders (paths and any-depth names),
  include hidden / system, rebuild index, restore defaults, clear recent items.
- Changing exclusions triggers a background re-index with the new rules; the index fingerprint
  includes the rules, so a saved index built with other rules is not reused.
- Light Sonar theme (`Themes/Sonar.Light.xaml`), swapped at runtime by `ThemeManager`; the
  contrast test covers both themes.
- If the shortcut cannot be registered at startup, a notification is shown and the settings
  window opens on the shortcut box with a suggested alternative.
- `--verbose` switch for debug logging.
- 134 tests (view model, settings round-trip, startup registration on a test registry key).

Known issues: the Windows "Same as Windows" theme follows the *apps* light/dark setting.

## Phase 8 - Extras
Done:
- Ctrl+Enter opens the containing folder in Explorer with the item selected (`explorer /select,`);
  the item counts as used.
- Ctrl+C copies the full path of the selected result (when no text is selected in the search box);
  the clipboard is retried asynchronously if another process holds it; the footer briefly shows
  "Path copied" and screen readers hear it.
- Recent / frequent: items opened or revealed through Snapseek are listed when the search box is
  empty, and boosted in searches by frecency (count, halving every 14 days). One use today ranks an
  item above equally good matches; frequent use (about 15 uses) lifts it above any match one tier
  better (maximum boost raised from 1 to 1.5 tiers for this). "Clear recent items" in Settings.
- Footer hints: "Ctrl ↵ Open folder", "Ctrl C Copy path", "↵ Open" (extra hints only when there are results).
- Excluded folders and light/dark theme were delivered in phase 7.
- 141 tests.

Known issues: none new.

## Phase 9 - Performance
Done (all numbers in docs/PERF.md are measured):
- `bench/Snapseek.Bench`: `synthetic` (2,000,000-entry index: memory, save/load, search latency
  median/p95), `query`, `stats`, `scan`, `service` (the app's index pipeline without UI).
- 2M entries: 99.6 bytes per entry; `index.bin` 108.9 MB; load 81-109 ms; typing a word costs
  about 3 ms per keystroke; the worst query measured is `a` (1.2M matches) at a 17 ms median.
- App memory: the GPU driver loaded by WPF hardware rendering was the largest cost. Software
  rendering is now the default (D6, `--gpu` to switch back): private 142 -> 83 MB, 51 -> 25 threads.
- Index arrays: single-drive scans are now trimmed (they kept 2x growth slack), re-scans are
  pre-sized from the previous index, and large arrays grow by 25%: real index 18.4 -> 10.7 MB.
- Search: vectorized fuzzy pre-check and finer parallel partitions; real-index queries are
  2-5x faster (fuzzy `sttngs` 11.5 -> 3.4 ms).
- Startup: searchable about 350 ms after process start; background re-scan done by about 800 ms;
  idle CPU at most 0.1% of one core.
- `--verbose` logs a memory snapshot at startup and after each index swap.
- 144 tests.

Known issues: on the hybrid test CPU, parallel search latency varies between runs (some p95 values
double in a single run; no GC involved). The first launcher show costs about 1.4 s of CPU (JIT,
shell icons); ReadyToRun is evaluated in phase 10.
