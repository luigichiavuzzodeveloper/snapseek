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
