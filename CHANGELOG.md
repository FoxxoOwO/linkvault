# Changelog

All notable changes to LinkVault. Format based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
versions follow [Semantic Versioning](https://semver.org/).

## [0.3.1] - 2026-12-12

Hotfix for 0.3.0, whose published zip exited instantly on startup. Do not use the 0.3.0 zip.

### Fixed
- The self-contained publish was missing the app's `LinkVault.pri` and compiled XAML files
  (`App.xbf`, `MainWindow.xbf`), so the unpackaged app crashed before any window appeared.
  The project now sets `WindowsAppSDKSelfContained` and adds those files to the publish output
  explicitly (`IncludeCompiledXamlInPublish` target).

## [0.3.0] - 2026-12-12

First WinUI 3 build of LinkVault (the C# port in `winui/`), shipped as a self-contained unpackaged
zip. Same move/rollback pipeline and the same `config.toml` schema as the Rust build, so an existing
config is picked up as-is.

### Added
- WinUI 3 shell (NavigationView, Mica, system light/dark theme and accent colour) with Dashboard,
  Relocate and Cache Cleaner pages.
- `dotnet test winui/LinkVault.Tests`: 29/29 green.

## [0.2.1] - 2026-12-07

Audit-driven safety release: nothing new, but the failure paths now tell the truth.

### Fixed
- The "keep `.bak` backup" checkbox in the move dialog was bound to the config instead of the
  pending job, so a confirmed move always deleted the backup. It now applies to the move and is
  persisted.
- `config.toml` is written via a temp file and renamed into place; a crash mid-write can no longer
  truncate the record of every moved folder. A config that fails to parse is kept as
  `config.<ts>.corrupt.toml` and reported with a toast instead of being silently replaced by defaults.
- A failed move no longer claims "originál obnoven" when the rename back to the original name failed;
  the error message names the remaining `.bak` path. A cancelled backup deletion is reported too.
- Copy verification now compares every file (relative path + size), not just the total byte and file
  count.
- The "keep backup" toggle on the dashboard is persisted (it used to revert on restart).
- Restore pre-flight uses the current size of the data on the target drive instead of the size
  recorded at move time.
- The folder list is no longer silently truncated at 400 rows.
- The junction probe file is `.linkvault_probe` again (it had kept its old `.pathmover_probe` name).

### Changed
- `rust-toolchain.toml` pins `x86_64-pc-windows-msvc`; a plain `cargo build` works without MinGW.
- `card`/`card_hover`/`list_row` share one frame implementation.
- README: English, current toolchain instructions, 29 tests.

## [0.2.0] - 2026-11-08

- UI refresh: semantic color tokens, consistent radii, Segoe UI + Consolas, larger controls.
- Dashboard: admin banner, larger disk cards. Relocate: improved toolbar and table.
  Cleaner: card-based report, collapsible error details.

## [0.1.1] - 2026-11-08

- Renamed back to LinkVault; config at `%APPDATA%\LinkVault\config.toml`, probe file `.linkvault_probe`.
- Auto-rescan after clean/move/restore, local log timestamps, wider profile blocklist,
  `%USERPROFILE%` scope (`.gradle`, `.cargo`, `.vscode`, …).

## [0.1.0] - 2026-11-08

- First release: AppData relocation via NTFS junctions, rollback, cache cleaner.
