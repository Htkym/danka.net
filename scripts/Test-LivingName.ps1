function Test-LivingName {
    if (!$ExerciseDemo -or !$owned -or $owned.Id -ne $script:AppPid -or $owned.HasExited -or $workspace -ne (Join-Path $run 'demo')) {
        throw 'Use Test-Ui.ps1 -ExerciseDemo with its own demo process and workspace.'
    }

    function Test-DharmaVersions([string[]]$Names) {
        Invoke-Control DharmaHistoryToggle
        for ($i = 0; $i -lt $Names.Count; $i++) {
            Invoke-DankaUI wait-for "DharmaVersionName$i" --value $Names[$i] -t 12000 | Out-Null
        }
        Invoke-DankaUI wait-for "DharmaVersionName$($Names.Count)" --gone -t 3000 | Out-Null
    }

    Invoke-Control NavRoster
    Invoke-Control RosterView2
    Invoke-Control NewPerson
    Wait-Enabled PersonName
    Set-Field PersonName '架空授与春子'
    Invoke-Control AddLivingName
    Wait-Enabled LivingName
    Invoke-DankaUI wait-for Save -p IsEnabled --value False -t 3000 | Out-Null
    Select-Option LivingNameKind 1
    Set-Field LivingName '慈光寿院'
    Set-Field LivingNameReading 'じこうじゅいん'
    Set-Field LivingNameGrantedOn '平成二十年春'
    Set-Field LivingNameNote '授与簿の原文'
    Test-UiPage 'living-name' @('LivingName','LivingNameKind','LivingNameReading','LivingNameGrantedOnDetails','LivingNameNote','Save')
    Invoke-Control Save
    Wait-Closed Save
    Wait-Enabled RegisterDeath
    Invoke-Control ClosePane
    Wait-Closed PersonName
    Set-Field RosterSearch 'ｼﾞｺｳｼﾞｭｲﾝ'
    Invoke-DankaUI wait-for PeopleGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control (Find-Control '^PeopleGrid-[0-9a-f]{32}$')
    Wait-Enabled LivingName
    if ((Get-Field PersonName) -cne '架空授与春子' -or (Get-Field LivingName) -cne '慈光寿院' -or
        (Get-Field LivingNameGrantedOn) -cne '平成二十年春' -or (Get-Field LivingNameNote) -cne '授与簿の原文') {
        throw 'The original name, partial date or note did not survive the kana search.'
    }
    Select-Option LivingNameKind 2
    Set-Field LivingName '明心信女'
    Set-Field LivingNameReading 'みょうしんしんにょ'
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    Test-DharmaVersions @('明心信女','慈光寿院')
    Test-UiPage 'living-history' @('LivingName','RegisterDeath','DharmaHistoryToggle')
    Invoke-Control RegisterDeath
    Wait-Enabled DeathDate
    if ((Get-Field DharmaName) -cne '明心信女' -or (Get-Field DharmaReading) -cne 'みょうしんしんにょ') {
        throw 'The death form did not carry forward the living name and reading.'
    }
    Set-Field DeathDate '2026年4月12日'
    Invoke-Control Save
    Wait-Closed Save
    Wait-Control '過去帳を保存しました。'
    Wait-Enabled DharmaHistoryToggle
    Set-Field DharmaName '明心慈照信女'
    Set-Field DharmaReading 'みょうしんじしょうしんにょ'
    Wait-AutoSave
    Invoke-Control ClosePane
    Wait-Closed DharmaName
    Set-Field DeceasedSearch '架空授与春子'
    Invoke-DankaUI wait-for DeceasedGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control (Find-Control '^DeceasedGrid-[0-9a-f]{32}$')
    Wait-Enabled ReviseDharmaName
    Test-DharmaVersions @('明心慈照信女','慈光寿院')
    Invoke-Control DharmaHistoryToggle
    Invoke-Control ReviseDharmaName
    Wait-Enabled DharmaName
    Set-Field DharmaName '明心慈照清信女'
    Set-Field DharmaReading 'みょうしんじしょうせいしんにょ'
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    Test-DharmaVersions @('明心慈照清信女','明心慈照信女','慈光寿院')
    Test-UiPage 'living-register-history' @('DharmaName','DharmaReading','DharmaHistoryToggle') @('AddLivingName','RemoveLivingName')
    Set-Field DeceasedSearch ''
}
