<p align="center"><a href="README.md">Русский</a> | <strong>English</strong></p>

<h1 align="center"><img src="assets/switcher.png" width="48" alt=""> EXBO Switcher</h1>

<p align="center">Switch between STALZONE accounts in EXBO Launcher from the Windows system tray.</p>

<p align="center">
  <a href="https://github.com/Pikatoise/exbo-switcher/releases/download/v1.1.1/ExboSwitcher_v1.1.1.zip"><img src="https://img.shields.io/badge/Download-v1.1.1-0969DA?style=for-the-badge" alt="Download ExboSwitcher_v1.1.1.zip"></a>
</p>

<!-- virustotal:start -->
<p align="center">🛡️ VirusTotal · <a href="https://www.virustotal.com/gui/file/4fc7f37c2cf7be4675669db0cdeb142bc8a8f4b2b67b5aab43614de9cacba060">ZIP (1/68)</a> · <a href="https://www.virustotal.com/gui/file/b4edce266d8ea00471df29cb8882765e9a8a9b347acfe93a28b68632c07887ee">EXE (1/68)</a></p>
<!-- virustotal:end -->

<p align="center">
  <img src="https://img.shields.io/badge/Windows-x64-0078D4?style=flat-square" alt="Windows x64">
  <img src="https://img.shields.io/badge/.NET-11-512BD4?style=flat-square" alt=".NET 11">
  <img src="https://img.shields.io/badge/WinUI-3-0078D4?style=flat-square" alt="WinUI 3">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-64748B?style=flat-square" alt="MIT license"></a>
</p>

<p align="center"><a href="https://pikatoise.github.io/exbo-switcher/en/">Project website</a> · <a href="#features">Features</a> · <a href="#screenshots">Screenshots</a> · <a href="#getting-started">Getting started</a> · <a href="#faq">FAQ</a></p>

<p align="center"><img src="docs/assets/readme/trailer.webp?v=111" width="900" alt="Automatic game launch is enabled during setup. SilentFox is added to favorites and selected from the tray to start STALZONE."></p>

<p align="center"><em>Version 1.1.1 demo. The final illustration represents the game starting.</em></p>

## Overview

**EXBO Switcher** is a free, open-source account manager for people who play STALZONE (formerly STALCRAFT: X) through EXBO Launcher on Windows.

Sign in to each account through the launcher and save it as a separate profile. When you switch profiles, Switcher restores the session, installation folder and automatic sign-in setting, then starts or restarts EXBO Launcher. As long as the session is valid, you won't need to enter your password again.

## Why use EXBO Switcher?

| Task | How to do it in Switcher |
| --- | --- |
| Switch accounts | Double-click a profile or select it and press Enter. |
| Open the launcher from the system tray | Add the profile to your favorites and select it from the Switcher menu in the Windows system tray. |
| Start STALZONE directly | Enable automatic game launch and select a profile with automatic sign-in. |
| Tell accounts with similar usernames apart | Give profiles descriptive names, assign colors and add notes. |
| Keep playing on your own laptop | Export the profile on your home PC and import the `.exrg` file on your laptop. |

> **Never share your `.exrg` file.** Anyone with the file can import the profile without a password and gain access to your account.

To free up memory while playing, turn off «Сворачивать в трей» (Minimize to tray) under «Лаунчер игры». EXBO Launcher will exit when the game starts. Switcher has its own tray setting under «Приложение».

With both apps minimized to the system tray, Switcher used **75% less RAM** on average than EXBO Launcher.

| App in the system tray | Average memory use |
| --- | ---: |
| EXBO Launcher | 231.7 MiB |
| EXBO Switcher | 57.5 MiB |

<details>
<summary>How we measured memory use</summary>

We sampled the Windows working set (`WorkingSet64`) of both processes on the same PC once a second. The table shows the average of 30 readings per process. The 75% difference applies only to these processes. Results may vary on your PC.

</details>

## Privacy and usage guidelines

**Profile management is entirely local.** Switcher does not send account details, sessions or settings to external servers or collect telemetry. If you agree to install Windows App Runtime, Switcher downloads it from Microsoft. The link in Settings opens GitHub in your browser. EXBO Launcher makes its own network connections.

> **Unofficial project.** EXBO Switcher is not affiliated with EXBO. The developer claims no rights to EXBO’s game, launcher, names or trademarks. All rights to those assets remain with their respective owners.
>
> Use Switcher only for personal purposes and only with your own accounts. Follow the game rules and EXBO’s user agreement. Never share your profiles or session data with others.

## Features

- **Search and sort.** Find profiles by name and pin favorites to the top of the list.
- **Refresh a session.** Click **Авторизоваться и обновить сессию**, sign in to the same account and return to Switcher.
- **Add profiles.** Open **Добавить профиль** and choose **Реестр** for the current launcher account or **Импорт .reg/.exrg** for files. You can also drop files onto the main window, add more or remove individual files before importing.
- **Keep Switcher handy** with a compact list view, optional startup at Windows sign-in and close-to-tray behavior.

## Tech stack

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://skillicons.dev/icons?i=cs,dotnet&amp;theme=dark">
  <source media="(prefers-color-scheme: light)" srcset="https://skillicons.dev/icons?i=cs,dotnet&amp;theme=light">
  <img src="https://skillicons.dev/icons?i=cs,dotnet&amp;theme=light" alt="C#, .NET">
</picture>

## Technical highlights

### Native AOT and WinUI 3

The x64 executable includes the .NET runtime. WinUI 3 uses the shared Windows App Runtime 2 (x64). If it is missing, Switcher offers to download it from Microsoft and checks its size and SHA-256 before installation.

### Local storage

Switcher stores its data in `%LOCALAPPDATA%\ExboSwitcher`. Windows DPAPI protects the profile catalog for the current Windows user. Exported files are portable and have different access rules.

## Screenshots

<details>
<summary>Show two animations and four screenshots</summary>

<p align="center"><img src="docs/assets/readme/compact.webp?v=111" width="760" alt="Narrowing the window hides profile details and keeps the list visible"></p>

<p align="center"><em>Narrow the window to hide profile details. Double-click a name to switch profiles.</em></p>

<p align="center"><img src="docs/assets/readme/tray.webp?v=110" width="396" alt="Favorite profiles in the system tray"></p>

<p align="center"><em>Choose a favorite without opening the main window.</em></p>

<p align="center"><img src="docs/assets/readme/editor.webp?v=110" width="398" alt="Changing the RiftWalker color marker to red and editing the note"></p>

<p align="center"><em>Give each profile a name, a color and a note.</em></p>

<p align="center"><img src="docs/assets/readme/import.webp?v=111" width="580" alt="Import tab with NightStalker.reg selected"></p>

<p align="center"><em>Check the profile name and installation folder before importing.</em></p>

<p align="center"><img src="docs/assets/readme/setup.webp?v=110" width="580" alt="First-run options for Switcher and EXBO Launcher"></p>

<p align="center"><em>Enable automatic game launch during setup to start STALZONE when you select a profile with automatic sign-in.</em></p>

<p align="center"><img src="docs/assets/readme/settings.webp?v=110" width="580" alt="Game launch, tray behavior and the EXBO Launcher path"></p>

<p align="center"><em>Expand «Лаунчер игры» to change the launcher path, automatic game launch or tray behavior.</em></p>

</details>

## Getting started

**Requirements** — Windows 10 (build 19041 or later) or Windows 11, x64, and EXBO Launcher. You do not need to install .NET separately.

<details>
<summary>Install Switcher and save your first profile</summary>

1. Download `ExboSwitcher_v1.1.1.zip` using the button above. Extract all six files into one folder and run `ExboSwitcher.exe`.
2. If prompted, install Windows App Runtime 2 (x64). The download requires an internet connection.
3. Review the startup and tray options. Apply your choices or skip setup. If Switcher cannot find the launcher, open the gear menu and select `ExboLauncher.exe`.
4. Sign in to EXBO Launcher. Return to Switcher and accept the prompt to save the profile, or click **Добавить профиль** (Add profile) and save the profile on the «Реестр» tab.
5. Repeat for your other accounts. Select a saved profile and click **Войти** (Sign in) to open the launcher with that profile.

</details>

> **Keep exports private.** Anyone with your `.exrg` file can import it into Switcher without a password and may gain access to your account. EXBO registry exports can also contain session data.

## FAQ

<details>
<summary><strong>How do I switch between STALZONE accounts quickly?</strong></summary>

Double-click a saved profile in EXBO Switcher. Add frequently used profiles to your favorites to select them directly from the Switcher menu in the Windows system tray.

</details>

<details>
<summary><strong>How do I start STALZONE when I select a profile?</strong></summary>

In Settings, under «Лаунчер игры» (Game launcher), enable «Автоматический запуск игры» (Automatic game launch). Select a profile with automatic sign-in enabled and a valid session. EXBO Launcher starts in the background and opens STALZONE. Close the game before switching accounts.

</details>

<details>
<summary><strong>Can I save multiple EXBO accounts?</strong></summary>

Yes. Sign in to your first account through EXBO Launcher and click **Добавить профиль** (Add profile) in Switcher. Repeat for each of your accounts. Give each profile a distinct name so you can tell them apart.

</details>

<details>
<summary><strong>Do I need to enter my password every time?</strong></summary>

You can reuse a saved session as long as the launcher accepts it. If EXBO Launcher prompts you to sign in again, sign in to the same account there, return to Switcher and confirm the profile update.

</details>

<details>
<summary><strong>Can I switch Steam accounts?</strong></summary>

No. Switcher manages EXBO Launcher profiles and requires `ExboLauncher.exe`. It does not switch Steam accounts.

</details>

<details>
<summary><strong>Where are my profiles stored?</strong></summary>

Switcher stores profiles on your PC in `%LOCALAPPDATA%\ExboSwitcher`. Windows protects them with DPAPI for your current Windows account. Keep exported `.exrg` files private because anyone can import them on another computer without a password.

</details>

<details>
<summary><strong>Does the developer receive my account data?</strong></summary>

No. Switcher does not send account or session data to the developer or collect telemetry. You sign in through EXBO Launcher itself.

</details>

<details>
<summary><strong>Is this an official EXBO app?</strong></summary>

No. EXBO Switcher is an independent open-source project. Use it only with your own accounts and follow the game rules.

</details>

<details>
<summary><strong>How do I verify the downloaded ZIP file?</strong></summary>

Open PowerShell in the download folder and run the command below using your file name. Compare the `Hash` value with the SHA-256 checksum for the ZIP file on the [v1.1.1 release page](https://github.com/Pikatoise/exbo-switcher/releases/tag/v1.1.1). If they differ, do not run the app.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\ExboSwitcher_v1.1.1.zip
```

</details>

## License

The project source code is available under the [MIT License](LICENSE).

<p align="center"><a href="https://github.com/Pikatoise"><img src="https://avatars.githubusercontent.com/u/89105378?v=4" width="48" alt="Pikatoise"></a></p>
<p align="center"><strong>Pikatoise</strong> · <a href="https://github.com/Pikatoise">GitHub</a></p>
