# Burial history

[BurialLifecycle.spock](BurialLifecycle.spock) checks H02 and H03. The model starts with one current right and one interment in the original plot. It allows one succession, one correction, one split into another plot, a move to a third plot and a return. The return ends this plot's history. There is no fairness assumption.

| Action | Application method | Observable result |
|---|---|---|
| succeed | `BurialService.SucceedRightAsync` | Retain the predecessor as historical and install the new holder. |
| split | `BurialService.TransferIntermentAsync` with `Split` | Leave the source current. |
| rebury | `BurialService.TransferIntermentAsync` with `Reburial` | End the source and start the destination together. |
| correct | `BurialService.RecordIntermentAsync` with `CorrectsRecordId` | Only an administrator can replace a mistaken record. |
| relinquish | `BurialService.RelinquishRightAsync` | Reject return until no current interment remains in the plot. |

Each step represents a committed operation. A cancelled request before commit, an obsolete revision or a retry with an existing receipt leaves this state unchanged. `BurialServiceTests` exercises stale revisions, retry, dates, role checks and the duplicate-destination rollback in encrypted SQLite. The model excludes calendar arithmetic, concurrent database connections and further transactions on the destination plots.

The fixed model reaches 20 states. The four `bug_*` models remove one rule each. Spock must find the named violation in each variant. The shortest trace for `bug_return_occupied` demonstrates why a surviving interment blocks a return.

```mermaid
flowchart TD
  used["Plot in use with a current interment"]
  invalid["Plot marked vacant with a current interment"]
  used -->|"Return before reburial"| invalid
```

Run the suite from the repository root with a new results directory.

```powershell
& "$HOME\.agents\skills\property-verification\scripts\Invoke-ModelSuite.ps1" -PropertiesDirectory (Resolve-Path tests/properties) -Model BurialLifecycle -OutputDirectory (Join-Path $PWD "artifacts/fleet-mvp/burial-$(New-Guid)")
```
