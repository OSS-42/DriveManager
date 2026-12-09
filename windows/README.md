# DriveManager for Windows

The Windows version of DriveManager: see what is using space on your drive and clear junk safely. Same screens and rules of safety as the Mac app, with Windows junk locations.

What it does:

- Scans a drive or folder and shows it as a folder tree next to a sunburst chart, kept in sync.
- Gives the drive a health score from 0 to 100 with a one-line note. Each suggestion shows the points it adds.
- Suggests what to clean, each labelled Safe, Review or Careful, with a "?" button that explains what it is, why it is there and how to clear it:
  - Safe: temporary files, browser caches (Chrome, Edge, Brave, Firefox), app caches (Teams, Slack, Discord, VS Code and other apps), graphics shader caches, crash dumps and error reports, the thumbnail cache, developer package caches (npm, pip, NuGet, Gradle…).
  - Review: old downloads, installers left in Downloads, old APK/AAB/IPA builds.
  - Careful: Android emulators, iPhone and iPad backups.
- "Clean all Safe items" moves every Safe item to the Recycle Bin after you confirm. Never on a schedule.
- "Check Windows files" looks at Windows' own junk, only when you ask: Windows temporary files, Windows Update downloads, Windows logs and system crash dumps (moved to the Recycle Bin as administrator), plus things only Windows' tools should remove, shown with the command to copy: a previous Windows installation (Windows.old), upgrade leftovers, old components in WinSxS, the hibernation file, Delivery Optimization files and restore points. None of these count toward the health score.
- Everything goes to the Recycle Bin, with one-click Undo (Ctrl+Z). DriveManager never deletes anything itself.

## Install

You need Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download) to build it. In PowerShell, from this `windows` folder:

```powershell
.\scripts\make-app.ps1 -Install
```

This builds DriveManager, copies it to `%LOCALAPPDATA%\Programs\DriveManager` and adds it to the Start menu. After a `git pull`, run the same command again (close DriveManager first).

If PowerShell refuses to run the script, allow local scripts once with `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`.

DriveManager starts with normal rights. Some system folders can only be read by an administrator; when the scan finds such folders, a "Restart as administrator" button scans again with full rights (Windows asks first).

## Share with a friend

```powershell
.\scripts\make-app.ps1 -Zip
```

This makes `dist\DriveManager-<version>-win-x64.zip`. It needs nothing else installed. It is not signed, so the first time they open it Windows SmartScreen may say "Windows protected your PC": they click "More info", then "Run anyway". For Snapdragon PCs, add `-Runtime win-arm64`.

## Command line

```powershell
dotnet run -c Release --project src\DriveScan                 # the whole C: drive
dotnet run -c Release --project src\DriveScan -- $env:USERPROFILE --depth 3
```

The packaged app also has `drive-scan.exe` next to `DriveManager.exe`. Run it from a Terminal opened as administrator to include system folders.

## Settings and your own rules

Settings, rules and the undo log live in `%LOCALAPPDATA%\DriveManager`:

- `settings.json`: `healthWeights` (`freeSpace`, `suggestions`, `trend`, `housekeeping`) and `disabledRules`. The Settings window (gear button, Ctrl+,) edits both.
- `rules.json`: your own rules, or a built-in rule replaced by its id. Same format as the Mac version. Paths may start with `~` (your user folder) or use `%LOCALAPPDATA%`, `%APPDATA%`, `%SystemRoot%` and similar, take `*`, `?` and `**` (any depth), and compare without case. `exceptPaths` skips folders, `keepNewest` keeps the latest file of each type per folder, and `explain` holds the what/why/how text of the "?" button.
- `trash-log.json`: every move to the Recycle Bin, so it can be undone.

## Safety rules

- Everything goes to the Recycle Bin, the way File Explorer's Delete key does it. If an item is too big for the Recycle Bin, Windows itself asks before deleting it for good.
- Never touched: the Windows folder (except its Temp, Logs, Minidump, LiveKernelReports, MEMORY.DMP and SoftwareDistribution\Download), Program Files (uninstall programs in Settings > Apps instead), the page, swap and hibernation files, System Volume Information, the Recycle Bin itself, Windows.old and upgrade folders (Disk Cleanup removes those), and OneDrive files that are only in the cloud.
- Documents, Desktop, Pictures, Videos, Music, OneDrive and Outlook data can be browsed but never get suggestions.
- Sizes are the space on disk, as File Explorer's "Size on disk", rounded to whole clusters. Compressed and OneDrive files count what they really take, and files with several hard links in the Windows folder count once. Junctions and folder links are not followed.

## Working on it

- `dotnet build DriveManager.sln` builds everything; `dotnet test` runs the tests. `DriveCore` (scanner, rules, Recycle Bin, health score) has no UI and its tests run on any OS; the app (`src/DriveManager`, WPF) builds anywhere but runs only on Windows.
- Each cleanup rule has a test against a fake folder tree in `tests/DriveCore.Tests/RuleTests.cs`, and every rule must carry an `explain` text.
- CI (`.github/workflows/windows.yml`) builds and tests on Windows, moves a file through the real Recycle Bin and back, packages the zip, and starts the app with `--smoke-test`, which scans the runner's user folder, goes through every screen and saves screenshots (download them from the run's artifacts). Nothing is moved by the smoke test.
