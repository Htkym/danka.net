param([Parameter(Mandatory)][int]$AppPid)
$ErrorActionPreference = 'Stop'
$taskResults = [System.Collections.Generic.List[object]]::new()
$taskOutput = Join-Path $PSScriptRoot '../artifacts/ui'
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null

function Invoke-UiCheck {
    param([string]$Name, [string[]]$Arguments)
    $output = & winapp ui @Arguments 2>&1 | Out-String
    $code = $LASTEXITCODE
    $taskResults.Add([pscustomobject]@{ Name=$Name; ExitCode=$code; Output=$output.Trim() })
    Write-Host "$Name : $code"
}

Invoke-UiCheck 'Initial status' @('wait-for','WorkspaceStatus','-a',"$AppPid",'-t','10000')
Invoke-UiCheck 'Refresh enabled' @('wait-for','RefreshStatus','-a',"$AppPid",'-p','IsEnabled','--value','True','-t','3000')
Invoke-UiCheck 'Refresh command' @('invoke','RefreshStatus','-a',"$AppPid")
Invoke-UiCheck 'Refresh completed' @('wait-for','RefreshStatus','-a',"$AppPid",'-p','IsEnabled','--value','True','-t','3000')
Invoke-UiCheck 'Screenshot' @('screenshot','-a',"$AppPid",'-o',(Join-Path $taskOutput 'initial.png'))
$taskResults | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskOutput 'results.json') -Encoding utf8
if (@($taskResults | Where-Object ExitCode -ne 0).Count) { exit 1 }
