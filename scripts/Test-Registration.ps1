function Test-Report([string]$Id,[string]$Name) {
    Invoke-Control $Id
    $path = Join-Path $run "$Name.pdf"
    Save-OutputFile $path
    Invoke-Control PrimaryButton
    Close-OutputDialog $Name -Document
    if (!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -lt 1000) { throw "Missing $Name report." }
}

function Test-Registration {
    if (!$ExerciseDemo -or !$owned -or $owned.Id -ne $script:AppPid -or $owned.HasExited -or $workspace -ne (Join-Path $run 'demo')) {
        throw 'Use the isolated Test-Ui.ps1 demo.'
    }
    Invoke-Control NavMemorial
    Invoke-Control MemorialSections2
    Invoke-Control EditDayRule
    Wait-Enabled ObonMonth
    Set-Field ObonMonth '８'
    Set-Field ObonDay '１３'
    Set-Field DayRuleConfirmation '試用寺院の予定表で確認'
    Test-UiPage 'day-rule' @('DayCountStart','ObonThreshold','ObonMonth','ObonDay','Save')
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed DayRuleConfirmation

    Invoke-Control NavRoster
    Invoke-Control RosterView0
    Invoke-Control NewHousehold
    Wait-Enabled HouseholdName
    Set-Field HouseholdName '架空髙橋家'
    Set-Field HouseholdCode 'Ｔ－０１'
    Set-Field HouseholdReading 'かくうたかはしけ'
    Set-Field InitialMember0Name '架空髙橋一郎'
    Set-Field InitialMember0Reading 'かくうたかはしいちろう'
    Set-Field InitialMember0Relation '本人'
    Invoke-Control AddInitialMember
    Wait-Enabled InitialMember1Name
    Set-Field InitialMember1Name '架空髙橋次郎'
    Set-Field InitialMember1Relation '子'
    Test-UiPage 'bundle' @('InitialMember0Name','InitialMember1Name','HouseholdCode','Save') @('ChangeReason')
    Set-Field HouseholdPhone '０３－００００－１１１１'
    Set-Field HouseholdPostal '１００－０００１'
    Invoke-DankaUI wait-for HouseholdAddress -p Value --value '東京都千代田区千代田' -t 12000 | Out-Null
    Set-Field HouseholdAddress '東京都千代田区千代田　架空の町１'
    Invoke-Control Save
    Wait-Enabled Representative
    Invoke-Control ClosePane
    Wait-Closed HouseholdName
    Send-Keys 'ctrl+k'
    Invoke-DankaUI wait-for TextBox --root GlobalSearch -p HasKeyboardFocus --value True -t 5000 | Out-Null
    Select-Relation GlobalSearch '03 00001111' -ExpectedName '世帯　架空髙橋家'
    Wait-Enabled Representative
    if ((Get-Field HouseholdName) -cne '架空髙橋家') { throw 'Global telephone search lost the original glyph.' }
    Invoke-Control ClosePane
    Wait-Closed HouseholdName
    Invoke-Control RosterView2
    Set-Field RosterSearch '高 橋一郎'
    Invoke-DankaUI wait-for PeopleGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control (Find-Control '^PeopleGrid-[0-9a-f]{32}$')
    Wait-Enabled PersonName
    if ((Get-Field PersonName) -cne '架空髙橋一郎') { throw 'Variant search selected a different person.' }
    Invoke-Control (Find-Control '^Membership.*CopyContact$')
    Invoke-DankaUI wait-for PersonAddress -p Value --value '東京都千代田区千代田　架空の町１' -t 12000 | Out-Null
    Wait-Enabled ChangeReason
    Set-Field ChangeReason '世帯と同じ連絡先を確認'
    Invoke-Control Save
    Wait-Closed Save
    Invoke-Control RegisterDeath
    Wait-Enabled DeathDate
    $successor = Find-Control '^DeathSuccessor[0-9a-f]{32}$'
    Set-Field DeathDate '寛政十二年十二月'
    Wait-Control '参考西暦年　1800年（旧暦11〜12月は翌年の可能性あり）'
    Wait-Closed DeathDateConfirmConversion
    Set-Field DeathDate '令和七年四月十二日'
    Wait-Enabled DeathDateConfirmConversion
    Invoke-DankaUI invoke DeathDateEvidence位牌照合 --action toggle-on | Out-Null
    Test-UiPage 'era-conversion' @('DeathDateConfirmConversion','DeathDateEvidence位牌照合',$successor)
    Invoke-Control DeathDateConfirmConversion
    Wait-Closed DeathDateConfirmConversion
    Set-Field DharmaName '架空院明光'
    Select-Relation $successor '架空髙橋次郎'
    Select-Relation DeathBurialSpace 'A-01'
    Wait-Enabled DeathIntermentDate
    Set-Field DeathIntermentDate '2025年5月30日'
    Test-UiPage 'death-registration' @('DeathIntermentDate','DeathIntermentNote','Save')
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    if ((Get-Field DeathDate) -cne '令和七年四月十二日') { throw 'Death date was overwritten by its conversion.' }
    Wait-Enabled DaySchedulePdf
    Invoke-DankaUI scroll-into-view DaySchedulePdf | Out-Null
    Test-UiPage 'day-schedule' @('DaySchedulePdf','DeathDate')
    Test-Report DaySchedulePdf 'schedule'
    Test-UiPage 'vertical-export' @('ExportVerticalRegister','ExportRegister')
    Test-Report ExportVerticalRegister 'vertical'
    Test-Report ExportRegister 'horizontal'
    Invoke-Control MemorialSections1
    Wait-Enabled CalculateCandidates
    Set-Field CandidateYear '２０２６'
    Invoke-Control CalculateCandidates
    Wait-Enabled ExportMailMergeCsv
    Test-UiPage 'mail-merge' @('ExportMemorialPdf','ExportAddressLabels','ExportMailMergeCsv')
    Test-Report ExportMemorialPdf 'memorial'
    Test-Report ExportAddressLabels 'postcard'
    Invoke-Control ExportMailMergeCsv
    Invoke-Control PrimaryButton
    $mail = Join-Path $run 'mail.csv'
    Save-OutputFile $mail
    Close-OutputDialog 'mail' -Document
    $csv = Get-Content -LiteralPath $mail -Raw
    if ($csv -cnotmatch '架空髙橋次郎' -or $csv -match '架空山田太郎') { throw 'Mailing CSV did not honor the confirmed recipient.' }
}

function Test-OwnPassword([string]$Login, [string]$RoleControl) {
    $updated = [guid]::NewGuid().ToString('N')
    Invoke-Control Account
    Wait-Enabled ChangeOwnPassword
    Wait-Enabled UserGuide
    Wait-Closed SkipSignIn
    $guide = Get-UiControls | Where-Object automationId -eq 'UserGuide'
    if ($guide.name -notmatch '^利用者ガイド　バージョン [0-9]+[.][0-9]+') { throw 'Missing application version.' }
    Invoke-Control ChangeOwnPassword
    Wait-Enabled CurrentPassword
    Set-Field CurrentPassword $password
    Set-Field NewPassword $updated
    Set-Field ConfirmNewPassword $updated
    Invoke-Control PrimaryButton
    Wait-Closed CurrentPassword
    Invoke-Control CloseButton
    Wait-Closed CloseButton
    Wait-Enabled $RoleControl
    Invoke-Control Lock
    Wait-Enabled Password
    Set-Field LoginName $Login
    Set-Field Password $updated
    Invoke-Control HubPrimary
    Wait-Enabled RosterSearch
    Wait-Enabled $RoleControl
}

function Test-RecoveryAndLock {
    Invoke-Control CheckRecovery
    Wait-Enabled CheckRecoveryCode
    Set-Field CheckRecoveryCode $recovery
    Invoke-Control ConfirmRecoveryCode
    Wait-Closed CheckRecoveryCode
    Wait-Control '回復コードがこの台帳の鍵と一致しました。'
    Invoke-Control InspectIntegrity
    Wait-Control '台帳と地図素材、現在の保存先の自動バックアップ 0 件を点検しました。異常はありません。'
    $originalMinutes = $null
    foreach ($round in 'warning','restore') {
        Invoke-Control AutomaticBackupSettings
        Wait-Enabled AutoLockMinutes
        if ($round -eq 'warning') {
            $originalMinutes = Get-Field AutoLockMinutes
            Test-UiPage 'automatic' @('ChooseAutomaticBackupDirectory','AutomaticBackupIntervalMinutes','AutomaticBackupRetainedCount','AutoLockMinutes')
            Set-Field AutoLockMinutes '１'
        } else {
            Set-Field AutoLockMinutes $originalMinutes
        }
        Wait-Enabled ChangeReason
        Set-Field ChangeReason '試用台帳のロック予告を確認'
        Invoke-Control Save
        Wait-Closed AutoLockMinutes
        if ($round -eq 'warning') {
            Wait-Enabled LockWarning
            $warning = (Get-UiControls | Where-Object automationId -eq 'LockWarning').name
            if ($warning -notmatch '^あと (\d+) 秒' -or [int]$Matches[1] -notin 1..60) { throw 'Missing lock countdown.' }
            Invoke-Control LockWarning
        }
    }
    Wait-Closed LockWarning
}
