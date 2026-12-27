# Danka.NET

[日本語](README.ja.md) · [User guide (日本語)](https://htkym.github.io/danka.net/) · [Trial scope](docs/V0.3-SCOPE.md) · [Walkthrough](docs/V0.3-OPERATION-CHECK.md)

Danka.NET is a Windows desktop application for Buddhist temple records. A local workspace holds households, people, historical death records, memorial rules, burial spaces, maps and audit history. The interface is in Japanese.

This branch contains the v0.2–v0.3 changes. Use the [build instructions](#build-and-run) to try them. The installer below is the earlier beta.

- Register a household and its members together. Use `Ctrl+K` to find records across the directory, death register and burial ledger.
- Review [CSV imports](docs/CSV-IMPORT.md) before committing a batch. Track succession, split interment and relocation with links to the original entries.
- Prepare memorial schedules and fixed PDF reports. Keep internal maps and mailing lists separate from visitor guides.
- Check the [measurement procedure](docs/PERFORMANCE.md) for large encrypted workspaces.

**Use fictional records for this trial.** Temple staff still need to check source records, historical dates, glyphs, site numbering and printed guides on the intended PCs. Production use and real data imports have not been approved.

## Install the Windows beta

**[Download Danka.NET v0.1.0-beta.1 for Windows x64](https://github.com/Htkym/danka.net/releases/download/v0.1.0-beta.1/Danka.NET-0.1.0-beta.1-win-x64-setup.exe)** · [Release notes and checksum](https://github.com/Htkym/danka.net/releases/tag/v0.1.0-beta.1) · [All releases](https://github.com/Htkym/danka.net/releases)

Sign in to GitHub with an account that can read this repository. The Japanese installer includes .NET 11 and the Windows App SDK. It installs for the current Windows user. This beta is unsigned. If Windows blocks the file, leave the security settings in place and contact your administrator.

1. Open the downloaded `.exe`, select **インストール** and then **完了**.
2. Open **Danka.NET** from Start. Follow the [first-time setup guide](https://htkym.github.io/danka.net/prepare/) to create a trial workspace in a separate empty folder.
3. To remove the app, close it and uninstall **Danka.NET** in Windows Settings. Keep your workspace, backups and recovery code separately.

## Build and run

Use Windows with PowerShell 7, WinApp CLI and MSIX development registration enabled. Install .NET 11 SDK 11.0.100 or a later 11.0 SDK. `global.json` selects the SDK for all projects. The encrypted workspace uses the bundled x64 SQLite3 Multiple Ciphers library. Run these commands from the repository root.

```powershell
dotnet test danka.net.slnx -m:1
dotnet build src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -p:Platform=x64
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --arch x64 --detach
```

The solution covers Domain, Application, Infrastructure and headless UI logic. Build the WinUI and packaged test projects separately on Windows. The native tests exercise actual Reactor controls, a virtualized grid, Win2D and image decoding.

Before opening an older workspace, make a backup in the previous version and check your recovery code. Opening a copy upgrades its storage format. Keep the original and the backup separate.

Start with **新規作成**. Choose an empty local folder and mark it as a trial workspace. Store the recovery code separately from the data. The administrator menu in the title bar can enable automatic sign-in on this PC. Anyone who can open the workspace can then act as an administrator, even after a lock. Leave it off on shared PCs and with real records.

## Build a tagged installer

Windows installers use [Semantic Versioning](https://semver.org/). Check out the release tag, for example `v0.1.0-beta.1`, in a clean Git checkout. With .NET SDK 11.0.101 or later, PowerShell 7.4 or later and [Inno Setup 7](https://jrsoftware.org/isdl.php), run `./scripts/Build-WindowsInstaller.ps1 -Compiler 'C:\path\to\ISCC.exe'`. The script derives the application and installer versions from the tag and writes the setup file and `SHA256SUMS.txt` under `artifacts/fleet-mvp/installer/`. Pass `-SignTool` only with a configured Inno Setup signing command. Mark versions with a prerelease suffix as prereleases on GitHub.

## Check the interface

Use `./scripts/Test-Ui.ps1 -AppPid <pid>` to inspect the current Danka.NET screen without editing records. For the full interactive check, close Danka.NET and run the following command on an unlocked Windows desktop with the Japanese IME in romaji mode. The test drives the keyboard and file pickers. Leave the desktop available until it finishes.

```powershell
./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme
```

Omit `-JapaneseIme` to skip the composition check. The test creates a fresh trial workspace, exercises the five areas, exports files and restores each archive to a separate empty folder. Test data, screenshots and results stay under `artifacts/fleet-mvp/`. Keep automatic sign-in off for this test.

## Architecture

The UI is declarative C# using `Microsoft.UI.Reactor` and `Microsoft.UI.Reactor.Advanced` `0.1.0-preview.18`. The advanced controls provide typed DataGrid lists and the Win2D map. Reactor Devtools is a Debug dependency. Application handlers use compile-time routing from `Zendiator` `2.0.0`.

See the [integration and verification guide](docs/REACTOR-INTEGRATION.md), [authentication contract](docs/MVP-AUTHENTICATION.md) and [acceptance checklist](docs/MVP-ACCEPTANCE.md). Historical measurements and their limits are described in [PERFORMANCE.md](docs/PERFORMANCE.md).
