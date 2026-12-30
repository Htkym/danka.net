[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$BaselineData,
    [Parameter(Mandatory)][string]$CandidateData,
    [ValidateRange(5, 100)][int]$Pairs = 5,
    [switch]$FirstVisit,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot "../artifacts/fleet-mvp/performance/$(Get-Date -Format yyyyMMdd-HHmmss)")
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$variants = [ordered]@{
    A = @((Resolve-Path -LiteralPath $Baseline).Path, (Resolve-Path -LiteralPath $BaselineData).Path)
    B = @((Resolve-Path -LiteralPath $Candidate).Path, (Resolve-Path -LiteralPath $CandidateData).Path)
}
$scenario = if ($FirstVisit) { 'visit' } else { 'measure' }
$limits = @{
    'cold.open' = 300
    'cold.login' = 100
    'burial.list' = 80
    'burial.search' = 80
}
if ($FirstVisit) {
    $limits['first.burial.list'] = 80
    $limits['first.burial.search'] = 80
} else {
    $limits += @{
        open = 300
        login = 100
        'household.list' = 100
        'household.search' = 100
        'people.list' = 100
        'audit.search' = 100
        'deceased.list' = 100
        'memorial.calculate' = 100
        retention = 50
        'pdf.plain' = 120
        'pdf.background' = 120
    }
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
        & dotnet $runner $scenario $data $path
        if ($LASTEXITCODE) { throw "Pair $pair/$role failed ($LASTEXITCODE)." }
        $report = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json
        if ($report.Errors -ne 0 -or $report.Platform -ne 'Release-x64' -or $report.Crypto -ne 'sqlite3mc-2.5.1-chacha20-raw256-v1') {
            throw "Invalid run $pair/$role."
        }
        if ($null -eq $identity) {
            $identity = Get-WorkloadIdentity $report
            $temple = $report.Temple
            $size = $temple.Households
            if ($size -notin 1000, 3000 -or $temple.Deceased -ne 5 * $size -or $temple.Occupied -ne 0.8 * $size -or
                $temple.ImageBytes -lt 12MB -or $temple.ImageHash -notmatch '^[0-9a-f]{64}$' -or
                ($size -eq 3000 -and ($temple.Backups -ne 30 -or $temple.Audits -ne 100000)) -or
                ($size -eq 1000 -and ($temple.Backups -ne 1 -or $temple.Audits -ne 30000))) {
                throw 'Unexpected synthetic workload.'
            }
            foreach ($test in $limits.Keys) {
                if ($test -notin $report.Samples.Name -or
                    (!$FirstVisit -and $test -notin 'open','login','cold.open','cold.login' -and "warmup.$test" -notin $report.Samples.Name)) {
                    throw "Missing scenario or warm-up for $test."
                }
            }
        }
        if ($size -eq 3000 -and $report.Temple.BackupBytes -lt 30L * 300000000) { throw 'Undersized backup set.' }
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
        [Math]::Round(100 * (1 - $after.Median / $before.Median), 4)
    } else { 0 }
    $misses = @($b | Where-Object {
        ($limits.ContainsKey($name) -and $_.Ms -gt $limits[$name]) -or
        ($name -in 'burial.list', 'burial.search', 'first.burial.list', 'first.burial.search' -and ($_.Connections -ne 1 -or $_.Selects -gt 3)) -or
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
$tightest = $rows | Where-Object TargetMs | Sort-Object { $_.BMax / $_.TargetMs } -Descending | Select-Object -First 1
$checklist = @(
    if ($FirstVisit) {
        "結果の検査  保存先のコピーの SHA-256、名簿、施設、階層、区画と使用者を確認。errors = 0。目標超過は summary.csv の Misses 欄を参照。"
        "初回と定常  各プロセスで名簿と設定を読み、初回の墓所一覧と検索を first. に記録。直後の再取得も集計。"
    } else {
        "結果の検査  件数・復号した画像の SHA-256・PDF 構造とサイズを検査。errors = 0。目標超過は summary.csv の Misses 欄を参照。"
        "初回と定常  cold.open と cold.login は各プロセスで1回。warmup. の付く値は集計から除外。"
    }
    "交互測定  同じ端末で A → B を $Pairs 組。各回の JSON を保存。"
    "データ分布  $size 世帯、$($temple.Deceased) 故人、$size 区画、監査 $($temple.Audits) 行、画像 $($temple.ImageBytes) バイト、バックアップ $($temple.Backups) 世代。"
    "ばらつき  最小・中央値・最大を summary.csv に保存。範囲の重なる差は 0% として集計。"
    "実行条件  $($report.Platform)、$($report.Runtime)、$($report.Crypto)。実行前後の DLL ハッシュを照合。"
    "次の調査対象  $($tightest.Scenario) の最大 $($tightest.BMax) ms が、制限 $($tightest.TargetMs) ms に対する比率で最大。"
)
$checklist | Set-Content -LiteralPath (Join-Path $target 'checklist.txt')
$checklist | Write-Host
Write-Host "$Pairs alternating pairs, errors = 0. Reports in $target"
if ($rows | Where-Object { $_.Misses -gt 0 }) { throw 'Candidate missed at least one target. See summary.csv.' }
