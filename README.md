# Danka.NET

[日本語](README.ja.md) · [Download Alpha 4 for Windows x64](https://github.com/Htkym/danka.net/releases/tag/v0.2.0-alpha.4) · [User guide (日本語)](https://htkym.github.io/danka.net/) · [Trial scope](docs/V0.3-SCOPE.md) · [Walkthrough](docs/V0.3-OPERATION-CHECK.md)

Danka.NET is a Japanese-language Windows application for Buddhist temples. It keeps household records, family trees, a death register, memorial schedules, burial maps and audit history in one encrypted local workspace.

**Alpha 4 (`v0.2.0-alpha.4`) is for trials with fictional records.** Staff still need to check source documents, historical dates, glyphs, site numbering and printouts on the intended PCs. Production use and imports of real records have not been approved.

## Try Alpha 4

- Open **名簿・家系図** to add a [household](site/content/ふだんの操作/01-household.md) and family members. Choose **列の設定…** to show household numbers, annual fees, grave status or the deceased count. Keep the generated household number or use your own.
- Use `Ctrl+K` to search names, Buddhist names (戒名・法名) or phone numbers. [Edits to existing records](site/content/はじめに/04-basics.md) save automatically by default. Confirm new registrations and deletions explicitly.
- Review each suggested relationship before adding it to the [family tree](site/content/ふだんの操作/10-family-tree.md). The family PDF omits household numbers and internal notes. Keep the office copy at the temple.
- In **過去帳・年忌**, choose **故人を追加** and [compare people](site/content/ふだんの操作/03-register.md) by household, date of birth and Buddhist name. Select a row or press Enter. Use **列の設定…** to customize the register independently of the household list. With a Japanese keyboard layout, name and address fields turn on the IME, while phone and year fields start in direct input mode.
- Open **表作成** from the left menu to prepare a [vertical memorial table](site/content/ふだんの操作/11-tables.md) with Japanese era dates. Select people from the list and watch the print preview update as you edit. Choose **表を選び直す** to switch tables.
- Open **墓所・区画図** to [draw a cemetery or tablet hall](site/content/ふだんの操作/06-map.md). Position plots and tablets inside fixed frames. Publishing a visitor guide requires a separate review.
- Administrators can manage users and review changes in **設定**. Use **バックアップ** to create an encrypted backup and test restoration in a separate empty folder.

## Install on Windows x64

The [Alpha 4 release](https://github.com/Htkym/danka.net/releases/tag/v0.2.0-alpha.4) includes the Windows x64 ZIP, a two-page installation guide, an offline user guide in Japanese and SHA-256 checksums. The per-user installer includes .NET 11 and the Windows App SDK.

**Upgrading from Alpha 2?** Save a backup, close Danka.NET and run the installer in the same location. Open your existing workspace. Alpha 4 uses the same schema. If you filter exported CSV files by status, update `算定不能` to `計算できない記録`. Column names and order are unchanged.

**Upgrading from Alpha 1 or a beta?** First save a backup with the old app and check your recovery code. Read the [migration steps](site/content/はじめに/06-upgrade.md) before opening the workspace. An administrator upgrades a copy to schema 5. The new copy drops household readings and audit reasons. It retains individual readings, household numbers and change history. Keep the original and backup separate. Never open the upgraded workspace with an older app.

Use [CSV import](docs/CSV-IMPORT.md) only to build a separate workspace from source tables. CSV omits records such as map revisions and audit history.

1. Obtain `Danka.NET-0.2.0-alpha.4-win-x64.zip`. Check the archive against a trusted checksum before extracting it.
2. Right-click the ZIP, select **Extract All** and open the extracted folder. Read `インストール手順.txt`. Check the setup file against `SHA256SUMS.txt` and verify the setup signer as described below.
3. Double-click `インストール.bat` to start `Danka.NET-0.2.0-alpha.4-win-x64-setup.exe`. Select **インストール**, then **完了**.
4. If **Danka.NET** does not open automatically, start it from the Start menu or desktop shortcut. Check for **v0.2.0-alpha.4** next to **ガイド**.

### Verify the package

Run the first command in PowerShell in the download folder. Compare the ZIP hash with a value from the release page or administrator, obtained separately from the package.

```powershell
(Get-FileHash -LiteralPath './Danka.NET-0.2.0-alpha.4-win-x64.zip' -Algorithm SHA256).Hash
```

After extraction, run these commands in Windows PowerShell in the extracted folder. The first result is the setup file hash. The second is the SHA-256 fingerprint of its signing certificate.

```powershell
$file = './Danka.NET-0.2.0-alpha.4-win-x64-setup.exe'
(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
$cert = (Get-AuthenticodeSignature -LiteralPath $file).SignerCertificate
$sha = [Security.Cryptography.SHA256]::Create()
[BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '')
$sha.Dispose()
```

Check the expected certificate fingerprint with the administrator. The Beta 2 trial used this self-signed certificate fingerprint, `91EB42229547914B62BEBB6AD4A3115884D5DBB0BACAD77FC4D217423F437197`. If a file is missing, a check fails, Windows shows an unknown publisher or execution is blocked, stop and contact the administrator. Leave Windows security settings in place.

### Create or move a trial workspace

- For a new trial, choose **新規作成**, select an empty local folder and enable **試用データとして作成する**. Use at least 12 characters for the administrator password. Store the recovery code separately.
- To [move a trial to another PC](site/content/はじめに/05-install.md), install the app there first. An administrator can restore an encrypted `.dankabackup` file into a separate empty folder with the original recovery code. Keep the code separate from the backup. Never bundle workspace files with the installer. Check the restored records and choose one PC for future edits.
- Leave automatic sign-in off on shared PCs. When an administrator enables it in **設定** → **基本設定**, anyone who can open the workspace on that PC can act as an administrator, even after a lock.
- To remove the app, close it and uninstall **Danka.NET** in Windows Settings. Keep the workspace, backups and recovery code.

## Build and run

Use Windows with PowerShell 7, WinApp CLI and MSIX development registration enabled. Install .NET SDK 11.0.100 or a later stable 11.0 SDK. `global.json` selects the SDK for all projects. The encrypted workspace uses the bundled x64 SQLite3 Multiple Ciphers library. Run these commands from the repository root.

```powershell
dotnet test danka.net.slnx -c Release -m:1
dotnet build src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -p:Platform=x64
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --arch x64 --detach
```

The solution covers Domain, Application, Infrastructure and headless UI logic. Build the WinUI and packaged test projects separately on Windows. The native tests exercise Reactor controls, a virtualized grid, Win2D and image decoding. To build and check the Japanese guide with LithoSharp 6.3.0, run `./site/Build.ps1`.

## Build a tagged installer

Windows installers use [Semantic Versioning](https://semver.org/). Start from a clean checkout of the target tag, such as `v0.2.0-alpha.4`. Install .NET SDK 11.0.101 or later, PowerShell 7.4 or later and [Inno Setup 7](https://jrsoftware.org/isdl.php). Specify the path to the compiler.

```powershell
./scripts/Build-WindowsInstaller.ps1 -Compiler 'C:\path\to\ISCC.exe'
```

The script derives the app and installer versions from the tag and writes the setup file and checksums under `artifacts/fleet-mvp/installer/`. Pass `-SignTool` only with a configured Inno Setup signing command. For a self-signed trial, also specify `-SelfSignedCertificateSha256` and put `osslsigncode` on PATH. The build checks the embedded signatures against that fingerprint without changing system trust. Mark prerelease versions as prereleases on GitHub.

## Check the interface

Use `./scripts/Test-Ui.ps1 -AppPid <pid>` to inspect the current screen without editing records. For an interactive check, turn off automatic sign-in and close Danka.NET. Run the following command on an unlocked Windows desktop with the Japanese IME in romaji mode. Leave the keyboard and file pickers available until the test finishes.

```powershell
./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme
```

Omit `-JapaneseIme` to skip the IME checks. The test creates a fresh trial workspace, exercises the main menu, exports files and restores each archive to a separate empty folder. Test data, screenshots and results stay under `artifacts/fleet-mvp/`.

## Architecture

The UI uses Microsoft.UI.Reactor and Microsoft.UI.Reactor.Advanced `0.1.0-preview.19`. The advanced controls provide typed DataGrid lists and the Win2D map. Reactor Devtools is a Debug dependency. The application uses Zendiator `2.2.0` for request routing, ZenValidation `0.3.0` for validation, ZenMapper `0.2.0` for mapping and ZenPredicator `0.2.0` for query predicates.

See the [integration and verification guide](docs/REACTOR-INTEGRATION.md), [authentication contract](docs/MVP-AUTHENTICATION.md), [acceptance checklist](docs/MVP-ACCEPTANCE.md) and [performance measurements and limitations](docs/PERFORMANCE.md).
