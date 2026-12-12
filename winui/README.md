# LinkVault — WinUI 3 build

Native WinUI 3 (C#) rewrite of the original Rust/egui LinkVault. Same behaviour and the same
`config.toml` schema, with a standard Fluent shell (NavigationView, Mica, system light/dark
theme and accent colour) running on Windows App SDK instead of `eframe`.

```
C:\Users\<you>\AppData\Local\Slack   ──junction──▶   D:\AppDataMoved\Local\Slack
              (original path)                          (real data)
```

## What it does

1. **Relocate** — scans `AppData\Local`, `AppData\Roaming` and your user profile, measures
   folder sizes, and moves heavy folders to another fixed drive, leaving an NTFS directory
   junction behind so applications keep working.
2. **Clean cache** — finds Electron-style cache folders (`Cache`, `Code Cache`, `GPUCache`,
   `DawnCache`, `CacheStorage`, `crashpad`, …) and empties their contents.
3. **Dashboard** — free space per volume, usage bars, target folder settings.

Every move is copy → verify (size + file count) → rename original to `.bak` → create junction →
verify junction (target + write probe). Any failure rolls everything back.

## Requirements

- Windows 10 1809 (17763) or newer, x64/arm64
- .NET SDK 10
- Elevated permissions are recommended: creating junctions usually needs administrator rights.
  The app detects this and offers "Restartovat jako správce".

## Build and run

```powershell
cd winui/LinkVault
dotnet build
dotnet run
```

The produced executable is unpackaged (`WindowsPackageType=None`), so it can be copied and
started anywhere; no MSIX installation is required.

## Tests

```powershell
cd winui/LinkVault.Tests
dotnet test
```

The suite links the app's `Core/*.cs` sources (no UI dependency) and covers:

- size/age formatting, path normalisation, Czech pluralisation
- `config.toml` round-trip through Tomlyn (same schema as the Rust version)
- cache folder detection and the protected-profile-folder blocklist
- real-filesystem copy/verify/remove/cancel in a temp folder
- an end-to-end move + restore across two volumes (junction creation, verification, rollback)

The end-to-end test is skipped automatically when no second fixed drive is present.

## Configuration

`%APPDATA%\LinkVault\config.toml` — identical to the Rust build, so an existing file is picked
up as-is:

```toml
version = 1
target_root = "D:\\AppDataMoved"
keep_backup = false
clean_logs = true

[[entries]]
scope = "Local"
name = "Slack"
source = "C:\\Users\\me\\AppData\\Local\\Slack"
target = "D:\\AppDataMoved\\Local\\Slack"
bytes = 1234
moved_at = 1700000000
```

## Project layout

```
winui/
├─ LinkVault/
│  ├─ Core/            Win32 + filesystem logic, no UI dependencies
│  │  ├─ Win32.cs      P/Invoke, reparse points, junctions, shell helpers
│  │  ├─ FsUtil.cs     copy/verify/remove trees, sizes, cancel + progress
│  │  ├─ Scanner.cs    AppData/profile scanning, folder state classification
│  │  ├─ Relocator.cs  move/restore pipelines with rollback
│  │  ├─ Cleaner.cs    cache discovery and cleaning
│  │  ├─ Config.cs     TOML config + move history
│  │  └─ Util.cs       formatting and path helpers
│  ├─ Theme.cs         theme resources, brushes, shared controls (imperative UI)
│  ├─ State.cs         AppState singleton: tasks, progress, logging, events
│  ├─ MainWindow.*     shell: NavigationView, status bar, log drawer
│  └─ Views/           Dashboard, Relocate, Cleaner pages
└─ LinkVault.Tests/    xunit tests over Core/
```

The UI is built in C# rather than XAML templates: each page exposes `Rebuild()`, which clears its
root panel and re-creates rows from `AppState`. That mirrors the immediate-mode structure of the
egui version and keeps the port small.

## Differences from the Rust build

- Cache scan adds a cache folder as a candidate and stops descending into it. The Rust version
  used `WalkDir::filter_entry`, which skipped cache folders entirely and would report nothing.
- Disks come from `System.IO.DriveInfo` + `GetDiskFreeSpaceExW` instead of the `sysinfo` crate.
- The log drawer starts collapsed; `Průběh (n)` in the status bar expands it. It uses its own
  layout row, so opening it shrinks the page instead of covering it.
- The dashboard refreshes disks on demand with the `Aktualizovat` button; there is no timer.

## Licence

MIT, same as the original project.
