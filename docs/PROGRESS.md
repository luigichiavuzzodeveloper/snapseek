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
| 10. Distribution | done |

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

## Phase 10 - Distribution
Done:
- `src/Snapseek.App/Properties/PublishProfiles/win-x64.pubxml`: self-contained, single-file,
  ReadyToRun, win-x64. WPF's five native DLLs stay next to the exe, so nothing is extracted to
  %TEMP% (D9).
- `build/release.ps1`: build, test, publish, portable zip (exe + native DLLs + LICENSE, README,
  CHANGELOG, Inter licence), installer when Inno Setup 6 is present, `SHA256SUMS.txt`. Output in
  `artifacts\release`. Nothing is uploaded.
- `installer/Snapseek.iss`: per-user Inno Setup installer with an optional "start when I sign in"
  task; it closes a running Snapseek and removes the Run value, index and logs on uninstall (D8).
- README ready for GitHub (features, install, shortcuts, settings and data locations, command-line
  options, building, license, credits), `CHANGELOG.md` (1.0.0), screenshot placeholders
  (`docs/screenshots/README.md`).
- Release build measured (docs/PERF.md): searchable about 1.0-1.1 s after start, 87-89 MB private.
  The portable zip is 62.8 MB.
- The portable zip was checked: extracted to a temporary folder, it starts, loads the index and
  writes nothing to %TEMP%.

Known issues: Inno Setup is not installed on the development PC, so the installer script has not
been compiled or run here. The exe is not code-signed (see "Next steps").

## Changes requested after phase 10
1. The search window has a top bar with the logo, "Snapseek" and "by Luigi Chiavuzzo", a ✕ close
   button, and can be moved by dragging that bar.
2. The window no longer closes when it loses focus or after opening a file. When another app comes to
   the front it stays open behind it (no longer topmost until it is used again). The shortcut brings
   it back to the front, or closes it when it is already in front; the tray "Open" brings it back.
3. Results can be dragged out (file drop, copy or link only, so a drop never moves the original).
4. New setting "Hide program and app data folders" (on by default, also for existing settings files):
   Program Files, ProgramData, AppData, Windows recovery folders, site-packages / __pycache__ and
   folders whose name starts with a dot. Changing it rebuilds the index.
5. The search window is about 12% smaller: 600 px wide instead of 680, search text 20 px, result rows
   48 px with 24 px icons, at most 8 rows visible.

---

# Final summary

## How to start Snapseek

- **From a release**: run `.\build\release.ps1` (add `-NoInstaller` without Inno Setup), then unzip
  `artifacts\release\Snapseek-1.0.0-win-x64-portable.zip` anywhere and run `Snapseek.exe`, or run
  the setup exe if it was built. No .NET installation is needed on the target PC.
- **From source**: `. .\build\dev-env.ps1` (repo-local SDK, optional), then
  `dotnet run -c Release --project src/Snapseek.App`.
- The first start indexes all fixed drives in the background and shows a notification. Press
  **Alt + Space** to open the search window. The tray icon menu has Settings and Exit.
- Options: `--background` (tray only), `--settings`, `--verbose` (debug log with memory snapshots),
  `--gpu` (hardware rendering). The log is in `%LOCALAPPDATA%\Snapseek\logs`.

## What to test by hand

1. Alt + Space from different apps (browser, Explorer, an elevated window, a full-screen app).
   The window should appear on the monitor with the mouse, focused, with the caret in the search box.
2. Type: results update on every key; matched letters are highlighted; long paths are shortened in
   the middle; `projects\` prefers folders; `qrtly`-style letters find `quarterly`; accents ignored.
3. Up/Down (wraps), Page Up/Down, Ctrl + Home/End, mouse click, Enter (opens with the default
   app), Ctrl + Enter (Explorer with the item selected), Ctrl + C (footer shows "Path copied";
   paste somewhere), Esc and the ✕ button (close). Click outside the window: it stays open behind
   the other app; Alt + Space brings it back. Drag a result to the desktop, a mail or a chat.
4. Empty search box shows recent items; an item opened several times rises in searches.
5. Create, rename and delete files and folders in Explorer: Snapseek should follow within a second.
   Copy a large folder in: its contents should appear.
6. Settings: change the shortcut (try one in use, e.g. a shortcut of another app), switch the
   theme (live preview; Cancel reverts), add and remove an excluded folder (the index is rebuilt),
   include hidden files, "Start with Windows" then sign out and in again.
7. Windows "Animation effects" off: no animations. Narrator: results and selection are announced.
   Dark and light theme readability.
8. **Multi-monitor and mixed DPI** (100% + 150/200%): position and sharpness on each monitor. This
   could only be tested on one monitor here.
9. The installer (once built with Inno Setup): install without admin rights, start-at-sign-in
   option, update over a running instance, uninstall (Run value, index and logs removed).
10. The portable zip on a clean PC without .NET; SmartScreen behavior for an unsigned exe.

## Known limits

- Only fixed drives are indexed (no USB sticks, network shares or cloud-only roots).
- Changes made while Snapseek is not running are found by the re-scan at start (about 0.5-4 s for
  100K files), not by the NTFS USN journal (needs administrator rights, D5).
- Modification times are refreshed by re-scans only (every 120 minutes by default, D4).
- Memory is about 100 bytes per indexed entry (2 million files take about 190 MB).
- The self-contained exe spends about 0.8 s before `Main` at start (cause not identified, PERF.md).
- Search latency on the hybrid test CPU varies between runs (p95 occasionally doubles).
- Software rendering is the default (D6). `--gpu` exists if animations stutter on a very large
  screen.
- Not tested here: multi-monitor with mixed DPI, the Inno Setup installer, Windows 10.
- The exe and the installer are not code-signed, so Windows SmartScreen may warn on first run.
- Alt + Space replaces Windows' "window menu" shortcut while Snapseek runs (by design, as specified;
  another shortcut can be chosen).

## Recommended next steps

1. Add real screenshots (`docs/screenshots/`) and build and test the installer with Inno Setup 6.
2. Sign the exe and installer with a code-signing certificate (avoids SmartScreen warnings).
3. Optional NTFS USN journal support when running elevated or through a small helper service (D5).
4. Store original names only when they differ from the folded copy (about 17% less index memory,
   PERF.md).
5. Investigate the 0.8 s single-file startup delay with an ETW trace.
6. Translations: all UI text is in `Strings.resx`.
7. Optional: a winget manifest once releases are published.
