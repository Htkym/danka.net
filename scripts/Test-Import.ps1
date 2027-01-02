if (!$ExerciseDemo -or !$owned -or $owned.Id -ne $script:AppPid -or $workspace -ne (Join-Path $run 'demo')) {
    throw 'Run this scenario through Test-Ui.ps1 -ExerciseDemo in an isolated demo workspace.'
}

$importDirectory = Join-Path $run 'import'
if (Test-Path -LiteralPath $importDirectory) { throw 'Expected a new import test directory.' }
[void][IO.Directory]::CreateDirectory($importDirectory)
$invalidCsv = Join-Path $importDirectory 'invalid.csv'
$validCsv = Join-Path $importDirectory 'shift-jis.csv'
$errorsCsv = Join-Path $importDirectory 'issues.csv'
$templateCsv = Join-Path $importDirectory 'template.csv'
[IO.File]::WriteAllText($invalidCsv, "世帯番号,世帯名`nＡ01,架空取込甲`nA01,架空取込乙", [Text.Encoding]::UTF8)
[IO.File]::WriteAllText($validCsv, "世帯番号,世帯名,読み,維持費,墓の有無,仏数`nＡ01,架空取込甲,かくう,12000,あり,3`nA02,架空取込乙,,0,なし,",
    [Text.CodePagesEncodingProvider]::Instance.GetEncoding(932))

Invoke-Control OpenCsvImport
Wait-Enabled CsvPick
Test-UiPage 'import' @('CsvKind','CsvTemplate','CsvPick','CsvPage1','CsvBack') @('CsvApprove')
Invoke-Control CsvTemplate
Save-OutputFile $templateCsv
Close-OutputDialog 'import-template' -Document
Wait-Enabled CsvPick
$columns = (Get-Content -LiteralPath $templateCsv -TotalCount 1) -replace '"' -split ','
foreach ($column in '世帯番号','維持費','墓の有無','仏数') {
    if ($column -notin $columns) { throw "Missing template column $column" }
}
if ('読み' -in $columns) { throw 'Obsolete household reading in CSV template.' }
Invoke-Control CsvPick
Save-OutputFile $invalidCsv -Existing
Wait-Enabled CsvErrors
Invoke-DankaUI wait-for CsvApprove -p IsEnabled --value False -t 3000 | Out-Null
Test-UiPage 'import-errors' @('CsvRows-2','CsvErrors','CsvApprove')
Invoke-Control CsvErrors
Save-OutputFile $errorsCsv
Close-OutputDialog 'import-diagnostics' -Document
Wait-Enabled CsvPick
$issues = Get-Content -LiteralPath $errorsCsv -Raw
if ($issues -notmatch '重複' -or $issues -match '架空取込') { throw 'Expected row numbers and validation diagnostics only.' }
Invoke-Control CsvPick
Save-OutputFile $validCsv -Existing
Wait-Enabled CsvApprove
Test-UiPage 'import-preview' @('CsvRows-2','CsvRows-3','CsvApprove') @('CsvErrors')
Invoke-Control CsvRows-2
Wait-Enabled ClosePane
Invoke-Control ClosePane
Wait-Closed ClosePane
Invoke-Control CsvApprove
Invoke-Control CloseButton
Wait-Enabled CsvApprove
Invoke-Control CsvApprove
Invoke-Control PrimaryButton
Wait-Closed CsvApprove
Wait-Control 'CsvBatches-Sort-取込日時'
$batchRow = Find-Control '^CsvBatches-[0-9a-f]{32}$'
Invoke-Control $batchRow
Wait-Enabled CsvUndoNote
Test-UiPage 'import-undo' @('CsvUndoNote','CsvUndo')
Invoke-Control CsvUndo
Invoke-Control PrimaryButton
Wait-Closed CsvUndoNote
Invoke-Control $batchRow
Wait-Enabled ClosePane
Test-UiPage 'import-cancelled' @('CsvBack','ClosePane') @('CsvUndoNote','Save')
Invoke-Control CsvBack
Wait-Enabled RosterSearch
if ((Get-UiControls).automationId -match '^HouseholdsGrid-[0-9a-f]{32}$') { throw 'The cancelled import still lists households.' }
