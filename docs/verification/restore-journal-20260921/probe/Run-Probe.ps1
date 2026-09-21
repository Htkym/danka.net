$ErrorActionPreference = 'Stop'
$env:TEMP = 'D:/gitroot/danka.net/artifacts/fleet-mvp/temp'
$env:TMP = $env:TEMP
$env:PATH = 'C:/Users/h_tky/AppData/Local/dotnet;' + $env:PATH
$probeAssembly = Join-Path $PSScriptRoot 'bin/Release/net10.0/RestoreCrashProbe.dll'
$runRoot = Join-Path $PSScriptRoot ('runs/' + [Guid]::NewGuid().ToString('N'))
$results = @()
foreach ($stage in @('Preparing', 'Verified', 'Published')) {
    foreach ($existing in @($false, $true)) {
        $scenario = Join-Path $runRoot ($stage + '-' + $existing)
        & dotnet $probeAssembly crash $stage $existing $scenario
        $crashExit = $LASTEXITCODE
        if ($crashExit -eq 0 -or !(Test-Path -LiteralPath (Join-Path $scenario 'checkpoint.txt'))) {
            throw "The child did not terminate at the expected checkpoint: $stage $existing, exit $crashExit"
        }
        & dotnet $probeAssembly verify $stage $existing $scenario
        $verifyExit = $LASTEXITCODE
        if ($verifyExit -ne 0) { throw "Reopen failed: $stage $existing, exit $verifyExit" }
        $results += [pscustomobject]@{stage=$stage;replacement=$existing;crashExit=$crashExit;verifyExit=$verifyExit;directory=$scenario}
    }
}
$results | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runRoot 'results.json')
Write-Output "Evidence: $runRoot/results.json"
