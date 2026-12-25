param([string]$ResultsDirectory = (Join-Path $PSScriptRoot '../artifacts/fleet-mvp/winui-tests'))
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($ResultsDirectory)
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskReport = 'native-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.trx'
Push-Location $taskRoot
try {
    & winapp run tests/Danka.NET.WinUI.Tests/Danka.NET.WinUI.Tests.csproj --devtools off --arch x64 -- --report-trx --results-directory $taskOutput --report-trx-filename $taskReport
    $taskExit = $LASTEXITCODE
    if ($taskExit -ne 0) { throw "Native adapter tests exited with $taskExit" }
    [xml]$taskResults = Get-Content -LiteralPath (Join-Path $taskOutput $taskReport) -Raw
    $taskCounters = $taskResults.TestRun.ResultSummary.Counters
    if ([int]$taskCounters.total -lt 6 -or [int]$taskCounters.passed -ne [int]$taskCounters.total) {
        throw "Expected all native tests to pass: $($taskCounters.OuterXml)"
    }
    Write-Host "Passed $($taskCounters.passed) native adapter tests: $(Join-Path $taskOutput $taskReport)"
} finally { Pop-Location }
