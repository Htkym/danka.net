# Danka.NET

[日本語](README.ja.md) · [User guide (日本語)](https://htkym.github.io/danka.net/) · [Trial scope](docs/V0.3-SCOPE.md) · [Walkthrough](docs/V0.3-OPERATION-CHECK.md)

Danka.NET is a Windows desktop application for Buddhist temple records. A local workspace holds households, people, historical death records, memorial rules, burial spaces, maps and audit history. The interface is in Japanese.

Beta 2 includes the directory, migration and report features from the v0.2–v0.3 plan. If you use Beta 1, back up the workspace and check its recovery code before upgrading.

- Register a household and its members together. Use `Ctrl+K` to find records across the directory, death register and burial ledger.
- Review [CSV imports](docs/CSV-IMPORT.md) before committing a batch. Track succession, split interment and relocation with links to the original entries.
- Prepare memorial schedules and fixed PDF reports. Keep internal maps and mailing lists separate from visitor guides.
- Check the [measurement procedure](docs/PERFORMANCE.md) for large encrypted workspaces.

**Use fictional records for this trial.** Temple staff still need to check source records, historical dates, glyphs, site numbering and printed guides on the intended PCs. Production use and real data imports have not been approved.

## Install the Windows beta

**[Download Danka.NET v0.1.0-beta.2 for Windows x64](https://github.com/Htkym/danka.net/releases/download/v0.1.0-beta.2/Danka.NET-0.1.0-beta.2-win-x64-setup.exe)** · [Release notes and checksum](https://github.com/Htkym/danka.net/releases/tag/v0.1.0-beta.2) · [All releases](https://github.com/Htkym/danka.net/releases)

Sign in to GitHub with an account that can read this repository. The Japanese installer includes .NET 11 and the Windows App SDK. It installs for the current Windows user. The installer, application and uninstaller use a self-signed certificate dedicated to Beta 2. Windows may show an unknown publisher. Compare the download with `SHA256SUMS.txt` and the signer fingerprint below. If a value differs or Windows blocks the installer, stop and contact your administrator. Leave Windows security settings in place.

Run these commands in PowerShell in the download folder. The first line of output is the file hash. The second is the signing certificate fingerprint.

```powershell
$file = './Danka.NET-0.1.0-beta.2-win-x64-setup.exe'
(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
(Get-AuthenticodeSignature -LiteralPath $file).SignerCertificate.GetCertHashString('SHA256')
```

Beta 2 signer SHA-256 — `91EB42229547914B62BEBB6AD4A3115884D5DBB0BACAD77FC4D217423F437197`

For an upgrade, close Danka.NET and select the existing installation folder. Keep the original workspace and its backup separate. Only approve the storage upgrade after you have verified the recovery code.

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

Before opening an older workspace, make a backup in the previous version and check your recovery code. An administrator must approve the storage upgrade. Do not open an upgraded workspace in Beta 1. Keep the original and the backup separate.

Start with **新規作成**. Choose an empty local folder and mark it as a trial workspace. Store the recovery code separately from the data. The administrator menu in the title bar can enable automatic sign-in on this PC. Anyone who can open the workspace can then act as an administrator, even after a lock. Leave it off on shared PCs and with real records.

## Build a tagged installer

Windows installers use [Semantic Versioning](https://semver.org/). Check out the release tag, for example `v0.1.0-beta.2`, in a clean Git checkout. With .NET SDK 11.0.101 or later, PowerShell 7.4 or later and [Inno Setup 7](https://jrsoftware.org/isdl.php), run `./scripts/Build-WindowsInstaller.ps1 -Compiler 'C:\path\to\ISCC.exe'`. The script derives the application and installer versions from the tag and writes the setup file and `SHA256SUMS.txt` under `artifacts/fleet-mvp/installer/`. Pass `-SignTool` only with a configured Inno Setup signing command. For a self-signed test release, also specify `-SelfSignedCertificateSha256` and put `osslsigncode` on PATH. The build verifies the embedded signatures against that fingerprint without changing system trust. Mark versions with a prerelease suffix as prereleases on GitHub.

## Check the interface

Use `./scripts/Test-Ui.ps1 -AppPid <pid>` to inspect the current Danka.NET screen without editing records. For the full interactive check, close Danka.NET and run the following command on an unlocked Windows desktop with the Japanese IME in romaji mode. The test drives the keyboard and file pickers. Leave the desktop available until it finishes.

```powershell
./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme
```

Omit `-JapaneseIme` to skip the composition check. The test creates a fresh trial workspace, exercises the five areas, exports files and restores each archive to a separate empty folder. Test data, screenshots and results stay under `artifacts/fleet-mvp/`. Keep automatic sign-in off for this test.

## Architecture

The UI is declarative C# using `Microsoft.UI.Reactor` and `Microsoft.UI.Reactor.Advanced` `0.1.0-preview.18`. The advanced controls provide typed DataGrid lists and the Win2D map. Reactor Devtools is a Debug dependency. Application handlers use compile-time routing from `Zendiator` `2.0.0`.

See the [integration and verification guide](docs/REACTOR-INTEGRATION.md), [authentication contract](docs/MVP-AUTHENTICATION.md) and [acceptance checklist](docs/MVP-ACCEPTANCE.md). Historical measurements and their limits are described in [PERFORMANCE.md](docs/PERFORMANCE.md).
