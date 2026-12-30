# Danka.NET

[日本語](README.ja.md) · [User guide (日本語)](https://htkym.github.io/danka.net/) · [Trial scope](docs/V0.3-SCOPE.md) · [Walkthrough](docs/V0.3-OPERATION-CHECK.md)

Danka.NET is a Japanese-language Windows application for Buddhist temples. It keeps household records, family trees, a death register, memorial schedules, burial maps and audit history in one encrypted local workspace.

**Alpha 1 (`v0.2.0-alpha.1`) is for trials with fictional records.** Staff still need to check source documents, historical dates, glyphs, site numbering and printouts on the intended PCs. Production use and imports of real records have not been approved.

## Try Alpha 1

- Open **名簿・家系図** to register a household and its members together. In the [family tree](site/content/ふだんの操作/10-family-tree.md), select a person and connect a parent, spouse or child. Review suggested links against the source records before saving them.
- Compare a person's name with their Buddhist name (戒名・法名) side by side. Use `Ctrl+K` to search the directory, death register and burial ledger. [CSV import](docs/CSV-IMPORT.md) accepts the previous name headers as well as the new ones.
- Export the family tree as a landscape A4 PDF. **檀家お渡し用** omits household numbers and internal notes. **寺務控え** includes both. Review every page before sharing it.
- Prepare memorial schedules and mailing lists. Track burial rights, succession, split interment and relocation. Use the visitor guide for directions and keep internal maps at the temple.

## Install on Windows x64

These instructions apply to the Alpha 1 trial package. Check [Releases](https://github.com/Htkym/danka.net/releases) or ask the trial administrator for the exact version and its SHA-256 checksums. The installer includes .NET 11 and the Windows App SDK. It installs for the current Windows user.

**Upgrading from Beta 1 or Beta 2?** Save your changes, back up the workspace in the old version, verify the recovery code and close the app. Keep the original and the backup separate. Select the existing installation folder. An administrator must approve the workspace upgrade to schema 4. Do not open an upgraded workspace in an older version.

1. Obtain `Danka.NET-0.2.0-alpha.1-win-x64.zip`. Check the archive against a trusted checksum before extracting it.
2. Right-click the ZIP, select **Extract All** and open the extracted folder. Read `インストール手順.txt`. Check the extracted files against `SHA256SUMS.txt` and verify the setup signer as described below.
3. Double-click `インストール.bat` to start `Danka.NET-0.2.0-alpha.1-win-x64-setup.exe`. Select **インストール**, then **完了**.
4. If **Danka.NET** does not open automatically, start it from the Start menu or desktop shortcut. Check for **v0.2.0-alpha.1** next to **ガイド**.

### Verify the package

Run the first command in PowerShell in the download folder. Compare the ZIP hash with a value from the release page or administrator, obtained separately from the package.

```powershell
(Get-FileHash -LiteralPath './Danka.NET-0.2.0-alpha.1-win-x64.zip' -Algorithm SHA256).Hash
```

After extraction, run these commands in Windows PowerShell in the extracted folder. The first result is the setup file hash. The second is the SHA-256 fingerprint of its signing certificate.

```powershell
$file = './Danka.NET-0.2.0-alpha.1-win-x64-setup.exe'
(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
$cert = (Get-AuthenticodeSignature -LiteralPath $file).SignerCertificate
$sha = [Security.Cryptography.SHA256]::Create()
[BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '')
$sha.Dispose()
```

The expected trial signer is the self-signed certificate used for Beta 2, with fingerprint `91EB42229547914B62BEBB6AD4A3115884D5DBB0BACAD77FC4D217423F437197`. If a file is missing, a check fails, Windows shows an unknown publisher or execution is blocked, stop and contact the administrator. Leave Windows security settings in place.

### Create or move a trial workspace

- For a new trial, choose **新規作成**, select an empty local folder and enable **試用データとして作成する**. Use at least 12 characters for the administrator password. Store the recovery code separately.
- To [move a trial to another PC](site/content/はじめに/05-install.md), install the app there first. An administrator can restore an encrypted `.dankabackup` file into a separate empty folder with the original recovery code. Keep the code separate from the backup. Never bundle workspace files with the installer. Check the restored records and choose one PC for future edits.
- Leave automatic sign-in off on shared PCs. When an administrator enables it from the title bar, anyone who can open the workspace on that PC can act as an administrator, even after a lock.
- To remove the app, close it and uninstall **Danka.NET** in Windows Settings. Keep the workspace, backups and recovery code.

## Build and run

Use Windows with PowerShell 7, WinApp CLI and MSIX development registration enabled. Install .NET SDK 11.0.100 or a later 11.0 SDK. `global.json` selects the SDK for all projects. The encrypted workspace uses the bundled x64 SQLite3 Multiple Ciphers library. Run these commands from the repository root.

```powershell
dotnet test danka.net.slnx -m:1
dotnet build src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -p:Platform=x64
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --arch x64 --detach
```

The solution covers Domain, Application, Infrastructure and headless UI logic. Build the WinUI and packaged test projects separately on Windows. The native tests exercise Reactor controls, a virtualized grid, Win2D and image decoding. To build and check the Japanese guide with LithoSharp 6.2.0, run `./site/Build.ps1`.

## Build a tagged installer

Windows installers use [Semantic Versioning](https://semver.org/). Start from a clean checkout of the target tag, such as `v0.2.0-alpha.1`. Install .NET SDK 11.0.101 or later, PowerShell 7.4 or later and [Inno Setup 7](https://jrsoftware.org/isdl.php). Specify the path to the compiler.

```powershell
./scripts/Build-WindowsInstaller.ps1 -Compiler 'C:\path\to\ISCC.exe'
```

The script derives the app and installer versions from the tag and writes the setup file and checksums under `artifacts/fleet-mvp/installer/`. Pass `-SignTool` only with a configured Inno Setup signing command. For a self-signed trial, also specify `-SelfSignedCertificateSha256` and put `osslsigncode` on PATH. The build checks the embedded signatures against that fingerprint without changing system trust. Mark prerelease versions as prereleases on GitHub.

## Check the interface

Use `./scripts/Test-Ui.ps1 -AppPid <pid>` to inspect the current screen without editing records. For an interactive check, turn off automatic sign-in and close Danka.NET. Run the following command on an unlocked Windows desktop with the Japanese IME in romaji mode. Leave the keyboard and file pickers available until the test finishes.

```powershell
./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme
```

Omit `-JapaneseIme` to skip the composition check. The test creates a fresh trial workspace, exercises the five areas, exports files and restores each archive to a separate empty folder. Test data, screenshots and results stay under `artifacts/fleet-mvp/`.

### Create the demo video

On Windows, use PowerShell 7.4 or later with `ffmpeg` and `ffprobe` on PATH. Close Danka.NET and run `./scripts/New-DemoVideo.ps1`. The script operates a fictional workspace and writes the captioned video to `artifacts/fleet-mvp/video/0.2.0-alpha.1/`. Leave the desktop free and run one UI test at a time.

To use an existing capture, pass the folder under `artifacts/fleet-mvp/ui/` printed by a successful run of the interactive test to `-CaptureDirectory`. Review the screens and captions in all seven chapters before sharing the video.

## Architecture

The UI uses Microsoft.UI.Reactor and Microsoft.UI.Reactor.Advanced `0.1.0-preview.19`. The advanced controls provide typed DataGrid lists and the Win2D map. Reactor Devtools is a Debug dependency. The application uses Zendiator `2.2.0` for request routing, ZenValidation `0.3.0` for validation, ZenMapper `0.2.0` for mapping and ZenPredicator `0.2.0` for query predicates.

See the [integration and verification guide](docs/REACTOR-INTEGRATION.md), [authentication contract](docs/MVP-AUTHENTICATION.md), [acceptance checklist](docs/MVP-ACCEPTANCE.md) and [performance measurements and limitations](docs/PERFORMANCE.md).
