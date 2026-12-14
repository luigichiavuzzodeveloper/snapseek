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
