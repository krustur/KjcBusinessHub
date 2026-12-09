# Development Guide

This document provides setup, build, run, and release instructions for KjcBusinessHub.

---

## Prerequisites

| Tool | Minimum Version |
|---|---|
| .NET SDK | 10.0 |
| Git | 2.x |

---

## Build and test

```bash
dotnet restore
dotnet build KjcBusinessHub.slnx
dotnet test KjcBusinessHub.slnx
```

---

## Runtime modes

The desktop app supports two explicit runtime modes.

### Production mode (default)

Storage root:

- `%APPDATA%/KjcBusinessHub`

Files:

- `kjcbusinesshub.db`
- `settings.json`
- `logs/kjcbusinesshub-*.log`

### Development mode

Storage root:

- `%APPDATA%/KjcBusinessHub.Dev`

Files:

- `kjcbusinesshub.dev.db`
- `settings.dev.json`
- `logs/kjcbusinesshub-*.log`

### Why `%APPDATA%` and not `%LOCALAPPDATA%`

Velopack installs the app to `%LOCALAPPDATA%\KjcBusinessHub` (`%LOCALAPPDATA%\<packId>`), and it
treats that directory as its own: `Setup.exe` kills the app, **renames the whole directory** for
rollback and **deletes it** once the new version is installed; uninstalling removes it too. Versions
up to 1.1.0 stored the database, settings and logs right there, which is why running the installer
over an existing installation failed with *"Failed to remove existing application directory"*
(anything holding a file in there blocks the rename) and would otherwise have wiped the user's data.

Rules:

- The storage root must never be inside `%LOCALAPPDATA%\KjcBusinessHub` (`LegacyStorageRelocationTests` guards this).
- `LegacyStorageRelocation` runs first thing in `Program.Main` and moves `kjcbusinesshub.db`
  (with any `-wal`/`-shm`/`-journal` sidecars), `settings.json`, `pending-update.json` and `logs/`
  from the old root to the new one. It never overwrites files already in the new root and leaves
  Velopack's own files alone. If the database cannot be moved (e.g. open in another program) the app
  keeps running from the old root for that session, logs a warning and retries on the next start.
- The in-app updater (`Update.exe apply`) only swaps `current/`, so in-app updates and channel
  switches keep data in either location; only `Setup.exe` and uninstall wipe the old root.

Enable development mode with either:

```bash
dotnet run --project src/KjcBusinessHub.UI -- --mode=development
```

or:

```bash
KJCBH_RUNTIME_MODE=development dotnet run --project src/KjcBusinessHub.UI
```

---

## Tray + close behavior

- Tray icon is created on startup and removed on app shutdown.
- Tray menu includes:
  - `Close to system tray` (persisted checkbox)
  - `Check for Updates` (installed channel)
  - `Switch to stable channel...` / `Switch to pre-release channel...` (whichever is not installed)
  - `About`
  - `Quit`
- Window close behavior:
  - If `Close to system tray` is enabled, close hides the app to tray.
  - If disabled, close triggers quit confirmation.
- Quit actions always prompt: **"Are you sure you want to quit KJC Business Hub?"**

---

## Auto-updates (Velopack)

Code lives in `src/KjcBusinessHub.UI/Updates/`:

- `UpdateService` – orchestration and user-facing messages (unit tested with a fake `IAppUpdater`).
- `VelopackAppUpdater` – the only class that talks to Velopack.
- `PagedGithubSource` – GitHub release source that pages through all releases (Velopack's built-in source only looks at the newest ten, so the stable channel would eventually "disappear" behind pre-releases) and only reads the channel index from the newest few releases.

Behavior:

- `Program.Main` runs `VelopackApp.Build().SetAutoApplyOnStartup(false).Run()`. Keep auto-apply **off**: after a channel switch the installer leaves a newer package in `packages/`, and auto-apply would silently reinstall it on the next start, which is what caused the old update/restart loop.
- Checks default to the **installed channel** (read from the installed package) and never downgrade on it.
- **Switch to stable/pre-release channel…** (tray menu and About dialog) checks the other channel with downgrades allowed; the confirmation dialog explains the switch and, when applicable, the downgrade.
- A few seconds after startup, installed builds check the installed channel once. If something is available the user is **asked**; nothing is ever applied without confirmation, and startup checks stay silent when there is no update or the feed is unreachable.
- Before handing over to Velopack a `pending-update.json` marker is written in the storage root. On the next start the app compares the installed version with the marker; if the update did not take effect a message is shown pointing at the Velopack logs (`%LocalAppData%\velopack`).
- Development mode (`--mode=dev`) and non-installed builds report updates as unavailable.

---

## Release process

A release workflow is provided in `.github/workflows/release.yml`.

Supported triggers:

- Push tags: `v*.*.*` (`stable`; a pre-release suffix such as `v1.0.7-beta` selects the `prerelease` channel)
- Manual workflow dispatch with version + channel

Workflow behavior:

- Build publish output (`win-x64`)
- Package with Velopack (`vpk pack`)
- Upload artifacts
- Create GitHub release and attach Velopack packages

Use `stable` or `prerelease` channels to control release visibility.
