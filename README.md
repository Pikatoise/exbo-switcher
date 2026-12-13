<img src="assets/switcher.png" width="96" height="96" alt="EXBO Switcher icon">

# EXBO Switcher

Unofficial Windows desktop project for STALZONE players. This preview manages local profile cards, checks the structure of selected registry exports and guides you through a manual account change in EXBO Launcher. It does not capture, store, import or apply launcher credentials.

Save and refresh record a manually confirmed login label and timestamp. The sign-in workflow can restart the official launcher with your consent. It does not read or write authentication values in the registry. A local profile or a recorded last-used time is not proof of a current session.

## Build and run

Use x64 Windows 10 build 19041 or later, .NET SDK 11, Visual Studio Build Tools with the MSVC x64 linker, and Windows SDK 26100. Run these commands from the repository root in PowerShell.

```powershell
dotnet build ExboSwitcher.slnx
dotnet test ExboSwitcher.slnx
dotnet publish src/ExboSwitcher.App -c Release -r win-x64 --self-contained true -p:PublishAot=true -o artifacts/publish/win-x64
& .\artifacts\publish\win-x64\ExboSwitcher.App.exe
```

Keep the published folder together. The native executable needs the WinUI runtime, the application PRI and compiled XAML resources. A local publish is a development output and has not passed release checks.

Run `powershell.exe -NoProfile -File build-preview.ps1` from the repository root to publish into a new directory and package the files listed in `runtime-files.txt`. The script rejects private Git history under examples, unexpected inventory entries and local user paths. Extract the entire ZIP to a stable folder before enabling startup. This is a preview, not the v1.0 release.

Run `powershell.exe -NoProfile -File tests/DesktopSmoke.ps1` on a clean interactive Windows test account after publication. The script checks dialog cancellation, closing to the tray, activation by a second process and clean exit. It skips launcher actions and refuses to run against existing profiles, settings or a pending restart journal. Pass `-Executable` with the full path to test an extracted preview.

## Use

Choose the add button at the bottom left. Enter a display name (up to 80 characters), choose a color and optionally add a note (up to 1000 characters) and a unique login label (up to 254 characters). Keep passwords and session values out of these fields. Login labels are masked by default in the profile view and visible during editing. Search filters display names. Starred profiles appear first. Right-click a profile for actions. Deletion requires confirmation by default and affects local data only.

### Save or confirm a login

Use Save Login in the main window or tray and type only the login label. Never enter a password or session value. For a new login, review the suggested display name, color and note before saving. For a matching label, choose whether to update the existing confirmation date or skip it. Comparison ignores case and surrounding whitespace.

Confirm Login on a selected card requires the matching label. Add a missing label through the profile editor first. Changing the label clears the previous confirmation. Confirmation preserves the card details, favorites and last-used history. It records your statement locally and cannot verify the current account or enable automatic sign-in.

### Import profile cards

Open the ellipsis menu beside the launcher button and choose import. Select one or more local .reg files. Each file must be at most 1 MiB and use Windows Registry Editor 5.00 format with a UTF-8 or UTF-16 LE byte order mark. The preview checks sections, parameter names, types, continued lines and byte syntax. Files are never executed or modified. A valid structure tells you nothing about server authorization.

Review the per-file results, uncheck unwanted files and enter unique aliases for the selected cards. The preview reads the login label from EXBO_LOGIN and checks it against stored labels and other files without displaying the login. Existing matches are skipped. For repeated logins the first file is selected by default. Uncheck it to choose a different copy. Both names and logins are compared case-insensitively.

Confirmation saves the selected aliases and login labels together in one encrypted catalog update. File names, session values, automatic authorization settings and installation paths are discarded.

### Manual account change

The primary sign-in button, double-click, Enter and the tray profile menu ask to start the official launcher or restart it if running. Cancel at this prompt to leave the launcher untouched. A restart keeps the current account configuration. If reopening fails, retry or defer recovery. Resolving a previous restart never records a profile change.

Use the manual sign-in button to open or focus the launcher without restarting it. Both paths share a lock. Sign in through the official launcher and return to the app to confirm. Only this final confirmation updates the profile's last-used time. The optional recent-first sort uses this local history. The app cannot verify which account is active. Cancelling leaves the recorded time unchanged and does not undo actions you took in the launcher.

## Desktop integration

Left-click the tray icon to toggle the main window. Right-click to open the app, open the launcher, add a profile, start a manual account change, change preferences or exit. The profile menu shows display names and favorite markers. Closing the window hides it by default. Use Exit in Settings or the tray menu to quit. A second launch in the same Windows user session activates the existing window.

The gear button controls startup, close behavior, start minimized, sorting, deletion confirmation, masking, tray notifications and selection animation. Startup is opt-in and registers the quoted executable path for the current Windows user. Disable it before moving the app. Settings are stored in plain JSON under `%LOCALAPPDATA%\ExboSwitcher\settings.json` and can include the selected executable path.

The ellipsis menu also offers an explicit launcher restart. After ten seconds, a separate prompt asks whether to force close the identified process. Cancel is the default. A forced close can interrupt updates or lose settings. The encrypted `recovery.dat` records the expected executable path for an interrupted restart. On startup, reopen only if the configured path still matches, forget the pending request or cancel to defer. The journal contains no account state and cannot roll back a sign-in.

The launcher command checks the manually selected file first. Otherwise it reads only the installation directory from `HKCU\Software\EXBO\root` and looks for `java\bin\ExboLauncher.exe`. Choose a trusted installation. File name and existence checks do not verify the publisher. The app starts the executable directly without arguments or attempts to focus a running copy from the same path.

## Storage and recovery

The application stores a versioned catalog in `%LOCALAPPDATA%\ExboSwitcher\profiles.dat`. Windows DPAPI protects the full payload in the current Windows user context. Software running as the same user can potentially read this data. Copying files to another computer or Windows account may make them unreadable.

Version 1 catalogs load without login labels. Versions 1 and 2 load without manual confirmation dates. The next successful write upgrades them to version 3. Earlier preview builds cannot open version 3 catalogs. Writes use an encrypted temporary file and atomic replacement. The previous encrypted version is kept in `profiles.dat.bak` after subsequent writes. Deletion updates the backup to exclude the removed profile. A lock file coordinates local disk access and revision checks reject stale writes.

If the catalog is unreadable, restore the backup through the prompt or cancel to leave the files untouched. Recovery can lose recent edits. A damaged primary is preserved under a unique backup filename when restoration succeeds. If both copies are unreadable, preserve them and check the Windows account and file permissions before retrying.

## Development privacy

Use synthetic fixtures only. Never stage or share `examples/`, local application data, diagnostics, or internal Git history. Tests use temporary directories and do not need the game or launcher.
