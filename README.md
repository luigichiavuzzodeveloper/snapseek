<p align="center">
  <img src="assets/logo-256.png" width="96" height="96" alt="Snapseek logo">
</p>

<h1 align="center">Snapseek</h1>

<p align="center">
  Find any file or folder on your PC as you type.<br>
  Press <b>Alt + Space</b>, type a few letters, press <b>Enter</b>.
</p>

<!-- Screenshot placeholder: add docs/screenshots/launcher.png (see docs/screenshots/README.md). -->
<p align="center">
  <img src="docs/screenshots/launcher.png" width="600" alt="Snapseek search window showing results for 'report'">
</p>

## Features

- **Opens from anywhere** with a global shortcut, Alt + Space by default (configurable).
- **Instant results while you type**, from every fixed drive: icon, name with the matched letters
  highlighted, and the folder it is in.
- **Smart matching**: name prefix first, then word starts (`_ - .` space and camelCase), then
  anywhere in the name, then letters in order (`qrtly` finds `quarterly`). Several words must all
  match. Accents and case are ignored (`resume` finds `Résumé`).
- **Recent and frequent items first**: with an empty search box you see what you opened recently,
  and items you use often rank higher.
- **Keyboard first**: Enter opens with the default app, Ctrl + Enter opens the containing folder,
  Ctrl + C copies the path.
- **Drag and drop**: drag a result into an Explorer folder, an email, a chat or a browser upload to
  copy it there (the original file stays where it is).
- **Stays open until you close it**: opening a file or switching to another app leaves the search
  window open behind it. Alt + Space brings it back; Esc, the ✕ button or Alt + Space closes it.
- **Light on your PC**: lives in the system tray, keeps the index up to date as files change, and
  re-scans at low priority. On the test PC (about 100,000 files) the release build is searchable
  about 1 s after starting, uses about 88 MB of private memory and almost no CPU when idle
  (see [docs/PERF.md](docs/PERF.md)).
- **Settings**: shortcut, start with Windows, dark / light / system theme, excluded folders,
  hidden and system files.
- **Private**: no network connections, no telemetry, no account. The index contains only file and
  folder names and stays on your PC.

## Requirements

Windows 10 or 11, 64-bit. The release builds include the .NET runtime, so nothing else is needed.

## Install

Download from the project's Releases page:

- **Installer**: `Snapseek-<version>-win-x64-setup.exe`. Installs for the current user only
  (no administrator rights) to `%LOCALAPPDATA%\Programs\Snapseek`, with an optional "start when I
  sign in" option. Uninstall it from Windows Settings > Apps.
- **Portable**: `Snapseek-<version>-win-x64-portable.zip`. Unzip anywhere and run `Snapseek.exe`.
  To remove it, turn off "Start with Windows" in the settings, exit Snapseek from the tray, and
  delete the folder.

`SHA256SUMS.txt` lists the checksums of both files.

On the first start Snapseek indexes your drives in the background (4 seconds for about 100,000
files on the test PC; more files take longer) and shows a notification with the shortcut. After
that, the saved index loads in milliseconds and is refreshed in the background.

## Keyboard shortcuts

| Keys | Action |
|---|---|
| **Alt + Space** | Show Snapseek, bring it back to the front, or close it when it is in front (change it in Settings) |
| *type* | Search; several words must all match |
| *text ending in* `\` | Prefer folders (`projects\`) |
| **↑ / ↓** | Previous / next result (wraps around) |
| **Page Up / Page Down** | Move by one page |
| **Ctrl + Home / Ctrl + End** | First / last result |
| **Enter** | Open with the default program |
| **Ctrl + Enter** | Open the containing folder with the item selected |
| **Ctrl + C** | Copy the full path (when no text is selected in the search box) |
| **Esc** | Close (the ✕ button in the window does the same) |

Clicking a result opens it; dragging it copies it into another app or folder. Drag the top bar
(logo and name) to move the window. The tray icon menu has Open, Settings, Rebuild index, Open log folder
and Exit.

If the shortcut is already used by another program, Snapseek tells you and opens the settings
with a free alternative (for example Ctrl + Alt + Space).

## Settings and data

Open **Settings** from the tray icon menu.

| What | Where |
|---|---|
| Settings | `%APPDATA%\Snapseek\settings.json` |
| Index (names and paths only) | `%LOCALAPPDATA%\Snapseek\index.bin` |
| Recent items | `%LOCALAPPDATA%\Snapseek\recent.json` |
| Logs (rotated, local only) | `%LOCALAPPDATA%\Snapseek\logs` |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `Snapseek` |

By default Snapseek skips `C:\Windows`, `AppData\Local\Temp`, `$Recycle.Bin`,
`System Volume Information`, `node_modules`, `.git`, `obj`, `bin`, and hidden and system files.
The **Hide program and app data folders** option (on by default) also skips installed programs and
app data: `Program Files`, `Program Files (x86)`, `ProgramData`, every `AppData` folder, Windows
recovery folders, Python package caches (`site-packages`, `__pycache__`) and tool folders whose
name starts with a dot (`.vscode`, `.nuget`, `.cache`…). You can change all of these in the settings.

### Command-line options

| Option | Meaning |
|---|---|
| `--background` | Start in the tray without showing the window (used for start with Windows) |
| `--settings` | Open the settings window (also works when Snapseek is already running) |
| `--verbose` | Detailed log, including memory snapshots |
| `--gpu` | Use hardware (Direct3D) rendering instead of software rendering |

## Building from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build -c Release
dotnet test -c Release
dotnet run -c Release --project src/Snapseek.App
```

To build a release (self-contained single-file `Snapseek.exe`, portable zip, installer, checksums):

```powershell
.\build\release.ps1               # results in artifacts\release
.\build\release.ps1 -NoInstaller  # without Inno Setup
```

The installer is built only if [Inno Setup 6](https://jrsoftware.org/isinfo.php) is installed
(`installer/Snapseek.iss`). Benchmarks: `bench/Snapseek.Bench` (see [docs/PERF.md](docs/PERF.md)).

| Folder | Contents |
|---|---|
| `src/Snapseek.Core` | Index, scanner, search and ranking, persistence, live updates, settings (no UI) |
| `src/Snapseek.App` | WPF app: search window, tray icon, global shortcut, settings window |
| `tests/Snapseek.Tests` | xUnit tests |
| `bench/Snapseek.Bench` | Benchmarks and profiling commands |
| `tools/Snapseek.IconGen` | Renders `assets/logo.svg` into `app.ico` |
| `docs` | Progress, design decisions, performance measurements |

## License

Snapseek is free software, licensed under the [GNU General Public License v3.0 or later](LICENSE).
Copyright © 2026 Luigi Chiavuzzo.

The Inter font is included under the SIL Open Font License 1.1
(`src/Snapseek.App/Assets/Fonts/Inter-OFL.txt`).

---

Created by Luigi Chiavuzzo, Developer.
