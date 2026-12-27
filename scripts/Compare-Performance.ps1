[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$BaselineData,
    [Parameter(Mandatory)][string]$CandidateData,
    [ValidateRange(5, 100)][int]$Pairs = 5,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot "../artifacts/fleet-mvp/performance/$(Get-Date -Format yyyyMMdd-HHmmss)")
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$variants = [ordered]@{
    A = @((Resolve-Path -LiteralPath $Baseline).Path, (Resolve-Path -LiteralPath $BaselineData).Path)
    B = @((Resolve-Path -LiteralPath $Candidate).Path, (Resolve-Path -LiteralPath $CandidateData).Path)
}
$limits = @{
    'cold.open' = 300
    'cold.login' = 100
    open = 300
    login = 100
    'burial.list' = 80
    'burial.search' = 80
    'deceased.list' = 100
    'memorial.calculate' = 100
    retention = 50
    'pdf.plain' = 120
    'pdf.background' = 120
}

function Get-BenchmarkStatistics([double[]]$Times) {
    $sorted = @($Times | Sort-Object)
    $middle = [Math]::Floor($sorted.Count / 2)
    $median = if ($sorted.Count % 2) { $sorted[$middle] } else { ($sorted[$middle - 1] + $sorted[$middle]) / 2 }
    [pscustomobject]@{ Min = $sorted[0]; Median = $median; Max = $sorted[-1] }
}

function Get-WorkloadIdentity($Report) {
    @($Report.Machine, $Report.Platform, $Report.Runtime, $Report.Crypto, $Report.Temple.Households, $Report.Temple.Audits,
        $Report.Temple.Deceased, $Report.Temple.Occupied, $Report.Temple.Backups, $Report.Temple.ImageHash,
        $Report.Temple.ImageBytes, ($Report.Samples.Name -join ','), ($Report.Samples.Rows -join ',')) -join '|'
}

$target = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
if (Get-ChildItem -Force -LiteralPath $target) { throw 'Use a new, empty output directory.' }
$reports = @{ A = @(); B = @() }
$identity = $null
$hashes = @{}
foreach ($role in $variants.Keys) {
    $runner = $variants[$role][0]
    $hashes[$role] = @(Get-ChildItem -LiteralPath (Split-Path $runner) -Filter '*.dll' | Get-FileHash)
}
$hashes | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $target 'binaries.json')
for ($pair = 1; $pair -le $Pairs; $pair++) {
    foreach ($role in $variants.Keys) {
        $runner, $data = $variants[$role]
        $path = Join-Path $target "$pair-$role.json"
        Write-Host "Pair $pair/$Pairs, $role"
        & dotnet $runner measure $data $path
        if ($LASTEXITCODE) { throw "Pair $pair/$role failed ($LASTEXITCODE)." }
        $report = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json
        if ($report.Errors -ne 0 -or $report.Platform -ne 'Release-x64' -or $report.Crypto -ne 'sqlite3mc-2.5.1-chacha20-raw256-v1') {
            throw "Invalid run $pair/$role."
        }
        if ($null -eq $identity) { $identity = Get-WorkloadIdentity $report }
        if ($identity -ne (Get-WorkloadIdentity $report)) { throw "Workload mismatch at $pair/$role." }
        $reports[$role] += $report
    }
}
foreach ($binary in ($hashes.A + $hashes.B)) {
    if ((Get-FileHash -LiteralPath $binary.Path).Hash -ne $binary.Hash) { throw "Binary changed during measurement: $($binary.Path)" }
}

$rows = foreach ($name in $reports.A[0].Samples.Name) {
    if ($name.StartsWith('warmup.')) { continue }
    $a = @($reports.A.Samples | Where-Object Name -EQ $name)
    $b = @($reports.B.Samples | Where-Object Name -EQ $name)
    if ($a.Count -ne $Pairs -or $b.Count -ne $Pairs) { throw "Missing samples for $name." }
    $before = Get-BenchmarkStatistics $a.Ms
    $after = Get-BenchmarkStatistics $b.Ms
    $change = if ($before.Max -lt $after.Min -or $after.Max -lt $before.Min) {
        [Math]::Round(100 * (1 - $after.Median / $before.Median), 2)
    } else { 0 }
    $misses = @($b | Where-Object {
        ($limits.ContainsKey($name) -and $_.Ms -gt $limits[$name]) -or
        ($name -in 'burial.list', 'burial.search' -and ($_.Connections -ne 1 -or $_.Selects -gt 3)) -or
        ($name -eq 'pdf.plain' -and $_.Bytes -gt 150000)
    })
    [pscustomobject]@{
        Scenario = $name
        AMin = $before.Min; AMedian = $before.Median; AMax = $before.Max
        BMin = $after.Min; BMedian = $after.Median; BMax = $after.Max
        ReductionPercent = $change
        TargetMs = $limits[$name]
        Misses = if ($limits.ContainsKey($name)) { $misses.Count }
        Rows = $b[0].Rows
        BytesMax = ($b.Bytes | Measure-Object -Maximum).Maximum
        ConnectionsMax = ($b.Connections | Measure-Object -Maximum).Maximum
        SelectsMax = ($b.Selects | Measure-Object -Maximum).Maximum
    }
}
$rows | Export-Csv -Path (Join-Path $target 'summary.csv')
$rows | Format-Table Scenario, AMedian, BMedian, ReductionPercent, TargetMs, Misses, BytesMax, ConnectionsMax, SelectsMax
Write-Host "$Pairs alternating pairs, errors = 0. Reports in $target"
if ($rows | Where-Object { $_.Misses -gt 0 }) { throw 'Candidate missed at least one target. See summary.csv.' }
