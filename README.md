# LinkVault

**LinkVault** (formerly *AppRelocator*) is a native desktop application for Windows 10/11 that frees up
space on the system drive `C:` in two ways:

1. **It moves heavy folders out of `AppData`** to another drive (D:, E:, …) and leaves an
   **NTFS directory junction** in their original location, so applications never notice and keep working.
2. **It cleans Electron application caches** (`Code Cache`, `GPUCache`, `DawnCache`, `Cache`, `logs`, …).

Written in Rust (edition 2021) with the `egui`/`eframe` GUI library — no Electron, no web layer,
just one small native window with a dark theme for power users.

```
    C:\Users\...,\AppData\Local\Slack   ──junction──▶   D:\AppDataMoved\Local\Slack
                    (original path)                          (actual data)
```

---

## Table of contents

- [Features](#features)
- [Move safety](#move-safety)
- [Requirements](#requirements)
- [Building and running](#building-and-running)
- [Project structure](#project-structure)
- [Configuration](#configuration)
- [How it works technically](#how-it-works-technically)
- [Limitations and risks](#limitations-and-risks)
- [Troubleshooting](#troubleshooting)
- [Project status](#project-status)
- [License](#license)

---

## Features

The application has three tabs.

### 1. Disk dashboard

- Free and total space on `C:` and on all other fixed drives, including usage bars
  (refreshed every 10 s via `sysinfo`).
- Summary tiles: free space on C:, how much data has already been moved, how much space the
  detected cache takes up.
- Warning banner when the application is not running as administrator, with a **Restart as administrator**
  button (elevation via `ShellExecuteW` + `runas`).
- Target directory setting (`D:\AppDataMoved`), including a *Recommend the largest disk* button.
- Quick actions: global scan of `AppData\Local` + `AppData\Roaming`, cache search.

### 2. AppData & Symlinks (Relocation Engine)

- Scans `%LOCALAPPDATA%`, `%APPDATA%` and the **profile root** `%USERPROFILE%`, measures the size
  of each first-level folder (in parallel via `rayon` + `walkdir`) and sorts them
  **from largest to smallest**.
- Filters: search by name, minimum size (logarithmic slider in MB),
  scope Local / Roaming / Profile, "moved only", sorting by size / name / state.
- Three scopes: `Local`, `Roaming` and `Profile` (folders directly in the profile root such as
  `.gradle`, `.cargo`, `.vscode`, `.android`). They are moved to `<target>/Local`,
  `<target>/Roaming` and `<target>/Profile`.
- **Profile blocklist:** folders whose relocation breaks the profile, Known Folder redirection or
  cloud sync cannot be moved — they appear as `Excluded` with a reason: `AppData`, `Desktop`,
  `Documents`, `Downloads`, `Pictures`, `Music`, `Videos`, `Contacts`, `Links`, `Favorites`,
  `Saved Games`, `Searches`, compatibility junctions (`Application Data`, `Local Settings`,
  `Cookies`, …), `NTUSER.DAT*`, `OneDrive*`, `.ssh` and `.gnupg`.
  The profile root itself can never be moved.
- **State indicator** for each folder:
  - `On drive C:` – the data physically lives on the system drive,
  - `Moved (D:)` – the junction is active and points to the expected target,
  - `Link broken` / `Corrupted` – a reparse point exists, but the target is missing or different,
  - `Folder not found` – a configuration entry without data on disk.
  - `Excluded` – a profile folder on the blocklist (moving is not allowed).
- **Move** with a single button and a confirmation dialog showing source, target, size and free space.
- **Rollback** – the *Restore to C:…* button copies the data back, removes the junction and restores the
  original folder. Optionally the data on the target drive can be deleted as well.
- **Move history** – a list of all entries from `config.toml` with verification of whether the link
  still exists.

### 3. Cache Cleaner

- Finds typical Electron/Chromium application cache folders up to 4 levels deep:
  `Cache`, `Code Cache`, `GPUCache`, `DawnCache`, `DawnGraphiteCache`, `DawnWebGPUCache`,
  `GrShaderCache`, `ShaderCache`, `CachedData`, `CacheStorage`, `Crashpad`, `blob_storage`
  and optionally `logs`.
- Shows the total junk size, file count and a per-application list.
- **Clean cache** deletes the contents of these folders (the folders themselves stay).
  Files locked by a running application are skipped and listed in the error summary — the application
  never crashes on `Access denied` (the equivalent of `try/catch` in PowerShell).
- Junction links are skipped during cleaning so data on another drive is never deleted by accident.
- When done it shows a report (freed / files / folders / errors) and automatically rescans the cache.

---

## Move safety

A move is not a `move` — it is a transaction with verification at every step and a rollback on any error.

1. **Preflight**
   - the source must be located under `AppData` (otherwise rejected),
   - the source and target must be on **different volumes** (otherwise the move would free nothing),
   - the target directory must not exist,
   - there must be enough space on the target drive: folder size + **256 MiB** reserve.
2. **Copy** – recursive copy with progress (updated every 64 MiB or 120 ms).
   Nested reparse points are skipped (no infinite loops). A "disk full" error (WinError 39/112)
   aborts the whole operation immediately and the target is cleaned up.
3. **Copy verification** – file-by-file comparison: same relative paths, same sizes (not just totals).
4. **Rename** of the original folder to `<name>.bak` (with a timestamp suffix if it already exists).
5. **Junction creation** via `DeviceIoControl(FSCTL_SET_REPARSE_POINT)` with the
   `IO_REPARSE_TAG_MOUNT_POINT` tag; if that fails, a `cmd /C mklink /J` fallback is used.
6. **Link verification** – reading the target via `FSCTL_GET_REPARSE_POINT`, comparing the paths
   and writing/reading a `.linkvault_probe` test file through the link.
7. **Cleanup** – deleting the `.bak` (or keeping it when *Keep .bak backup* is enabled).
8. **Writing to `config.toml`** – the application remembers what it moved where.

If an error occurs at any point between steps 4–7, a **rollback** runs: the incomplete copy on the target
is deleted, the `.bak` is restored to its original name and any junction is removed. The user gets an error
message and the system stays in a consistent state.

**Rollback (Restore to C:)** is equally careful: a copy into a temporary folder
`.linkvault-restore-<name>` next to the original → verification → removal of the junction → rename to the
original name. If anything goes wrong, the junction is recreated and the data stays available.

---

## Requirements

| Item | Version / note |
|---|---|
| OS | Windows 10 or Windows 11 (junction = NTFS feature) |
| Rust | 1.75+ (edition 2021) |
| Target drive | **NTFS** (FAT32/exFAT does not support junctions) |
| Permissions | Administrator for creating junctions and writing to some AppData folders |
| Graphics | OpenGL (`glow` backend, part of `eframe`) |

### Toolchain

The repo pins `x86_64-pc-windows-msvc` in `rust-toolchain.toml`; Visual Studio C++ Build Tools
(link.exe + Windows SDK) are enough. Nothing else to install.

If you must build with the GNU host toolchain (`x86_64-pc-windows-gnu`), keep in mind that
`windows-sys` uses `raw-dylib`, so the linker needs `dlltool` **and** the assembler `as` from
MinGW-w64 (WinLibs). Without them the build fails with
`error calling dlltool 'dlltool.exe': program not found` or
`dlltool could not create import library` — LLVM-MinGW alone is not enough, it ships no `libgcc`
(`lld: error: unable to find library -lgcc_eh`).

```powershell
# MinGW-w64 (WinLibs) on PATH - dlltool/as for the raw-dylib crate windows-sys
$env:PATH = "C:\tools\mingw64\bin;$env:PATH"
cargo build
```

For a permanent setup, just add `C:\tools\mingw64\bin` to the system `PATH`. The tools are needed
only at compile time, not when the application runs.

---

## Building and running

```powershell
git clone <repo> linkvault
cd linkvault

# development build
cargo run

# release build (optimized, stripped)
cargo build --release
.\target\release\linkvault.exe
```

Tests:

```powershell
cargo test
```

### Running as administrator

The recommended path is from a terminal started as administrator:

```powershell
Start-Process -Verb RunAs .\target\release\linkvault.exe
```

Or from the UI: if the application is not running elevated, a banner with a
**Restart as administrator** button is shown (it launches a new instance; close the existing window).

Permanent elevation can be enforced by adding a `linkvault.exe.manifest` with
`requestedExecutionLevel level="requireAdministrator"` (see [Project status](#project-status)).

---

## Project structure

| File | Lines | Contents |
|---|---:|---|
| `src/main.rs` | 35 | entry point, `eframe::run_native`, 1120×760 window, icon, Windows-only guard |
| `src/app.rs` | 865 | application state, tabs, message queues from threads, `eframe::App` |
| `src/util.rs` | 198 | size/time formatting, path normalization, `paths_eq`, tests |
| `src/winapi.rs` | 425 | junctions (FSCTL get/set reparse point), `mklink /J` fallback, free space, elevation, Explorer |
| `src/fsutil.rs` | 373 | recursive copy with progress, copy verification, tree deletion, probe file, tests |
| `src/scanner.rs` | 333 | AppData scan (rayon), folder state classification, `FolderEntry`, tests |
| `src/relocator.rs` | 550 | move/rollback as a transaction with phases and events, tests |
| `src/cleaner.rs` | 265 | cache folder discovery, safe deletion, `CleanReport`, tests |
| `src/config.rs` | 213 | `config.toml` (serde), list of moves, fixed drive detection, tests |
| `src/ui/mod.rs` | 446 | root UI: top bar, tabs, status line, log panel, confirmation dialogs |
| `src/ui/theme.rs` | 193 | dark palette, Segoe UI/Consolas fonts, procedural icon |
| `src/ui/widgets.rs` | 187 | cards, chips, stat tiles, progress bars, buttons |
| `src/ui/dashboard.rs` | 338 | Disk dashboard tab |
| `src/ui/relocate.rs` | 398 | AppData & Symlinks tab, move history |
| `src/ui/cleaner.rs` | 232 | Cache Cleaner tab, last cleaning report |

Architecture: the UI runs on the main thread, every long operation (scan, copy, delete) runs in its own
`std::thread` and communicates through an `mpsc` channel with messages (`app::Msg`). The UI repaints on
demand (`Context::request_repaint`) and every operation has an `AtomicBool` for cancellation.

---

## Configuration

Stored in `%APPDATA%\LinkVault\config.toml`:

```toml
version = 1
target_root = "D:\\AppDataMoved"
keep_backup = false      # keep the .bak backup after a move
clean_logs = true        # include logs/crash dumps in the cache search

[[entries]]
scope = "Local"          # Local | Roaming | Profile
name = "Slack"
source = "C:\\Users\\Honza\\AppData\\Local\\Slack"
target = "D:\\AppDataMoved\\Local\\Slack"
bytes = 3221225472
moved_at = 1717171717    # unix timestamp
```

The file is created on the first save (target change, move, rollback). On startup the application verifies
that every entry has a valid junction and shows broken entries as a warning.

---

## How it works technically

- **Junctions without an admin prompt per file:** the reparse point is written directly via
  `CreateFileW` + `DeviceIoControl`. The target path must be in "print name" form (`\??\D:\...`
  internally, `D:\...` readably), which is why paths are converted to the extended form `\\?\` before
  writing.
- **Skipping reparse points while scanning:** `walkdir` with `follow_links(false)` + a filter on
  `FILE_ATTRIBUTE_REPARSE_POINT` (0x400), so junctions are not traversed repeatedly and sizes are
  not counted twice.
- **Free space** via `GetDiskFreeSpaceExW` (`available_space`), not from `total - free`.
- **Deletion** is "contents first": files first, then folders; for locked files the
  `READONLY/HIDDEN/SYSTEM` attributes are cleared via `SetFileAttributesW` and the deletion is retried.
- **Threads and progress:** `copy_tree` reports every 64 MiB or 120 ms, so the progress bar is
  neither stuck nor flooding the UI.

---

## Limitations and risks

- **Close the application you are moving.** A running process holds files open → the copy may be
  incomplete or the rename to `.bak` may fail.
- **Junctions do not work on FAT32/exFAT/SD cards** or on network drives. The target must be local NTFS.
- **OneDrive / Dropbox / Google Drive** folders: moving them may break synchronization. Not recommended.
- **Do not move** `AppData\Local\Packages`, `Microsoft`, `Temp` and folders used by
  services running as SYSTEM — junctions under them may fail due to permissions.
- **Profile folders** excluded by the blocklist cannot be moved at all (see above); other profile
  folders can be moved, but "close the application" applies doubly — many tools
  (`git`, `cargo`, `gradle`) keep files open and a move while they run will fail.
- **Rollback needs free space on C:** (folder size + reserve).
- **Antivirus** software may block writing the reparse point; an exception usually helps.
- The application deliberately **never deletes** data without confirmation and never deletes contents
  located outside `AppData`.

> ⚠️ Moving AppData folders is a system-level change. Before the first use, create a restore point
> (`Checkpoint-Computer -Description "Before LinkVault"`) or a backup.

---

## Troubleshooting

| Symptom | Cause | Solution |
|---|---|---|
| `Access denied` when creating a link | the application is not running as administrator | run it as administrator or use the banner in the Dashboard |
| `Target directory already exists` | the target already holds data from an earlier attempt | delete/rename the target, or use *Restore to C:* and try again |
| `target drive ran out of space` | not enough space (256 MiB reserve) | free up space or choose another drive |
| Folder "disappeared" after a move | the junction was not created, the `.bak` remained | find `<name>.bak` in AppData and rename it back |
| `Folder is locked` while copying | the application is running | close the application (including its tray icon) and try again |
| The cache was not fully cleaned | files are held by a running browser/Electron app | close the application, rescan and clean again |
| `Link broken` in the list | the target was deleted or the drive is disconnected | connect the drive or restore the folder to C: |
| UI frozen | waiting for an operation to finish | use *Cancel*, the operation stops after the current file |
| `error calling dlltool 'dlltool.exe': program not found` | GNU host toolchain without MinGW-w64 | build with the pinned MSVC toolchain, or add `C:\tools\mingw64\bin` (WinLibs) to `PATH` |
| `dlltool could not create import library` | the `as` assembler for `raw-dylib` is missing | same as above — dlltool calls `as`, rustup does not ship it |
| `compile_error!("LinkVault is a Windows-only application…")` | build on Linux/macOS | the project targets Windows 10/11 |

Logs and error messages are in the **Log** panel at the bottom of the window (expandable).

---

## Project status

The application is **complete and compilable**: `cargo build` passes without warnings and `cargo test`
reports 29/29 green tests (`util`, `winapi`, `fsutil`, `scanner`, `relocator`, `cleaner`, `config`,
`ui::widgets`),
including a roundtrip test of a real NTFS junction and copy/tree deletion tests.

- `src/main.rs` — `eframe::run_native` with `ViewportBuilder` (icon, minimum size, dark theme)
- `src/ui/mod.rs` — top bar with tabs, status line with progress, log panel,
  confirmation modal dialogs (move and rollback) including a free-space check
- `src/ui/cleaner.rs` — Cache Cleaner tab (selection, deletion, report)

Startup has been verified by a smoke test (the process runs, the GUI opens). Planned additions: a manifest for
forced elevation, a virtualized folder list (for thousands of items), CSV report export.

---

## License

MIT (or as chosen by the author). The project was created as a tool for personal use — use it at your own
risk and with a backup.
