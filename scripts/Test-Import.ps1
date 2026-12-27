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
[IO.File]::WriteAllText($validCsv, "世帯番号,世帯名`nＡ01,架空取込甲`nA02,架空取込乙",
    [Text.CodePagesEncodingProvider]::Instance.GetEncoding(932))

Invoke-Control OpenCsvImport
Wait-Enabled CsvPick
Test-UiPage 'import' @('CsvKind','CsvTemplate','CsvPick','CsvPage1','CsvBack') @('CsvApprove')
Invoke-Control CsvTemplate
Save-OutputFile $templateCsv
Close-OutputDialog 'import-template' -Document
Wait-Enabled CsvPick
if ((Get-Content -LiteralPath $templateCsv -Raw) -notmatch '世帯番号') { throw 'Missing template header.' }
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
Wait-Enabled CsvUndoReason
Set-Field CsvUndoReason '架空の取込を取消'
Test-UiPage 'import-undo' @('CsvUndoReason','Save','CancelEdit')
Invoke-Control Save
Invoke-Control PrimaryButton
Wait-Closed CsvUndoReason
Invoke-Control $batchRow
Wait-Enabled ClosePane
Test-UiPage 'import-cancelled' @('CsvBack','ClosePane') @('CsvUndoReason','Save')
Invoke-Control CsvBack
Wait-Enabled RosterSearch
if ((Get-UiControls).automationId -match '^HouseholdsGrid-[0-9a-f]{32}$') { throw 'The cancelled import still lists households.' }
