# Changelog

All notable changes to Snapseek are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-12-14

First release.

### Added
- Search window that opens from anywhere with a global shortcut (Alt + Space by default,
  configurable), centered near the top of the monitor that has the mouse, always on top of other windows.
  Its top bar shows the logo, the app name and the author; drag it to move the window.
- The window stays open until the user closes it (Esc, the shortcut, or the ✕ button), also after
  opening a file or switching to another app.
- Drag a result into another app or folder to copy it there.
- Results from every fixed drive while you type: icon, name with the matched letters highlighted,
  and the folder (long paths shortened in the middle). Up to 50 results.
- Matching by priority: name prefix, word start (separators and camelCase), substring, then
  letters in order. Several words must all match. Case and accents are ignored. A query ending in
  `\` prefers folders.
- Enter opens with the default program, Ctrl + Enter opens the containing folder, Ctrl + C copies
  the path, arrows / Page Up / Page Down / Ctrl + Home / Ctrl + End move the selection, Esc closes.
- Recent items when the search box is empty; items opened often rank higher.
- System tray icon with Open, Settings, Rebuild index, Open log folder and Exit.
- Settings: shortcut (with a suggested alternative when it is taken), start with Windows, dark /
  light / system theme, excluded folder paths and names, hidden and system files, and "Hide program
  and app data folders" (on by default: Program Files, ProgramData, AppData, package caches and
  dot-named tool folders).
- Index saved to disk for instant start, kept current with file system watchers, a background
  re-scan at start and a periodic low-priority re-scan.
- "Sonar" look: Inter font, accent gradients, viewfinder-corner selection, short animations that
  follow the Windows "animation effects" setting.
- Accessibility: full keyboard use, screen reader names and announcements, WCAG AA contrast.
- Self-contained single-file build for Windows 10/11 x64, portable zip and per-user installer.

### Privacy
- No network connections, telemetry or accounts. The index holds only names and paths and stays
  on the PC.
