# Decisions

Architecture and tooling decisions, with the reason for each. Newest at the bottom.

## D1 - Repo-local .NET SDK for development
The development machine had only the .NET runtime. The .NET 8 SDK is installed with Microsoft's
`dotnet-install.ps1` into `.dotnet/` (git-ignored), and `build/dev-env.ps1` points `PATH`,
`NUGET_PACKAGES` and `DOTNET_CLI_HOME` inside the repository, so development writes no files
outside the project folder. A normal machine-wide .NET 8 SDK works just as well; `global.json`
pins the 8.0 feature band with `latestFeature` roll-forward.

## D2 - Tray icon: System.Windows.Forms.NotifyIcon
Chosen over H.NotifyIcon.Wpf: it ships with the Windows Desktop runtime, so it adds no NuGet
package, and it is enough for an icon, a context menu and balloon notifications.
`UseWindowsForms` is enabled in Snapseek.App and the `System.Windows.Forms` / `System.Drawing`
implicit usings are removed to avoid type-name clashes with WPF.

## D3 - Core targets net8.0-windows
Snapseek is Windows-only (drives, FileSystemWatcher semantics, background I/O priority via
kernel32). Targeting `net8.0-windows` keeps platform analyzers quiet without `SupportedOSPlatform`
noise. Core still references no UI framework.

## D4 - Live updates: "refresh this path" instead of applying event semantics
FileSystemWatcher events can arrive out of order, be coalesced, or be lost on buffer overflow.
Each event is therefore turned into "compare this path with the disk": idempotent, safe to
replay. Folders are re-scanned as a sub-tree because a folder moved into a watched tree raises a
single event for all its contents. Events seen while a full scan runs are replayed onto the new
index after the swap. `NotifyFilters.LastWrite` is not watched (too noisy); modification times
are refreshed by the periodic re-scan (default every 120 minutes, background priority).

## D5 - USN change journal: deferred
The NTFS USN journal would let Snapseek catch up on changes made while it was not running, and
would make full re-scans unnecessary. Reading it needs a volume handle (`\\.\C:`), which requires
administrator rights (or SeManageVolumePrivilege), and Snapseek runs as a normal user (`asInvoker`).
Options for later: an optional elevated helper service, or reading the journal only when the app
is started elevated. Until then: saved index + background re-scan at start + watchers + periodic re-scan.

## D6 - WPF software rendering by default
Measured in phase 9 (docs/PERF.md): with hardware rendering, WPF loads the Direct3D 9 user-mode
GPU driver into the process. On the test PC that added 26 driver threads and about 60 MB of private
memory to an app that otherwise idles at 83 MB. The launcher is a small window with a few short
(<= 150 ms) animations, so `RenderOptions.ProcessRenderMode = SoftwareOnly` is set at startup. It
looks the same (checked with screenshots). `Snapseek.exe --gpu` restores hardware rendering, for
example if animations stutter on a very large or high-DPI screen.

## D7 - Benchmarks with a Stopwatch harness, not BenchmarkDotNet
`bench/Snapseek.Bench` times `SearchEngine.Search` directly: 3 warm-up runs, 30 timed runs, median /
p95 / max, plus GC counts and allocations. It also reports memory and save/load times of a
2,000,000-entry synthetic index. BenchmarkDotNet would add a package and its dependencies to the
solution for little benefit at millisecond scale. The spec allows either.

## D8 - Installer: Inno Setup (per-user), not MSIX
`installer/Snapseek.iss`, built by `build/release.ps1` when Inno Setup 6 is installed.
- Installs for the current user only (`PrivilegesRequired=lowest`, `%LOCALAPPDATA%\Programs\Snapseek`):
  no administrator prompt, and it matches Snapseek running as a normal user.
- "Start with Windows" stays the plain `HKCU\...\Run` value the app manages from its settings. The
  installer offers the same value as an option and removes it on uninstall.
- Uninstall removes the program, the index and the logs (rebuildable caches). Settings and recent
  items are kept.
- MSIX was not chosen: installing it needs a trusted code-signing certificate (or sideloading
  setup), autostart would need the MSIX `StartupTask` extension instead of the Run key, and
  writes to the registry and AppData are virtualized. That makes the app's simple, documented file
  and registry locations harder to reason about.
- Inno Setup is not installed on the development PC, so the script has not been compiled here.
  The release script reports this and still produces the portable zip.

## D9 - Release layout: single-file exe + WPF native libraries, ReadyToRun, no compression
Measured in phase 10 (docs/PERF.md):
- Bundling WPF's native libraries (`IncludeNativeLibrariesForSelfExtract`) makes every start
  extract them to `%TEMP%\.net\Snapseek\<hash>`. That writes outside Snapseek's own folders (against
  the project rules) and costs time. The five native DLLs (about 8 MB) therefore sit next to
  `Snapseek.exe`, and everything managed is inside the exe.
- Single-file compression shrinks the exe from 148 to 68 MB, but every start decompresses the
  assemblies into memory: private memory 88 -> 200 MB. Rejected. The zip download is compressed anyway.
- ReadyToRun adds 8 MB and lowers the CPU of the first search window show by 4-14%. Kept.
- Trimming is not supported by WPF.
