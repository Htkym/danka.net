# Danka.NET

[日本語](README.ja.md) · [User guide (日本語)](https://htkym.github.io/danka.net/) · [Trial scope](docs/V0.1-SCOPE.md) · [Walkthrough](docs/V0.1-OPERATION-CHECK.md)

Danka.NET is a Windows desktop application for Buddhist temple records. A local workspace holds households, people, historical death records, memorial rules, burial spaces, maps and audit history. The interface is in Japanese.

**Use fictional records for the v0.1 trial.** Temple staff still need to check source records, historical dates, glyphs, site numbering and printed guides on the intended PCs. Production use and real data imports have not been approved.

## Build and run

Use Windows with PowerShell 7, WinApp CLI and MSIX development registration enabled. Install .NET 11 SDK 11.0.100 or a later 11.0 SDK. `global.json` selects the SDK for all projects. The encrypted workspace uses the bundled x64 SQLite3 Multiple Ciphers library. Run these commands from the repository root.

```powershell
dotnet test danka.net.slnx -m:1
dotnet build src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj -p:Platform=x64
./scripts/Test-NativeAdapters.ps1
winapp run src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj --arch x64 --detach
```

The solution covers Domain, Application, Infrastructure and headless UI logic. Build the WinUI and packaged test projects separately on Windows. The native tests exercise actual Reactor controls, a virtualized grid, Win2D and image decoding.

Start with **新規作成**. Choose an empty local folder and mark it as a trial workspace. Store the recovery code separately from the data. The administrator menu in the title bar can enable automatic sign-in on this PC. Anyone who can open the workspace can then act as an administrator, even after a lock. Leave it off on shared PCs and with real records.

## Check the interface

Use `./scripts/Test-Ui.ps1 -AppPid <pid>` to inspect the current Danka.NET screen without editing records. For the full interactive check, close Danka.NET and run the following command on an unlocked Windows desktop with the Japanese IME in romaji mode. The test drives the keyboard and file pickers. Leave the desktop available until it finishes.

```powershell
./scripts/Test-Ui.ps1 -ExerciseDemo -JapaneseIme
```

Omit `-JapaneseIme` to skip the composition check. The test creates a fresh trial workspace, exercises the five areas, exports files and restores each archive to a separate empty folder. Test data, screenshots and results stay under `artifacts/fleet-mvp/`. Keep automatic sign-in off for this test.

## Architecture

The UI is declarative C# using `Microsoft.UI.Reactor` and `Microsoft.UI.Reactor.Advanced` `0.1.0-preview.18`. The advanced controls provide typed DataGrid lists and the Win2D map. Reactor Devtools is a Debug dependency. Application handlers use compile-time routing from `Zendiator` `2.0.0`.

See the [integration and verification guide](docs/REACTOR-INTEGRATION.md), [authentication contract](docs/MVP-AUTHENTICATION.md) and [acceptance checklist](docs/MVP-ACCEPTANCE.md). Historical measurements and their limits are described in [PERFORMANCE.md](docs/PERFORMANCE.md).
