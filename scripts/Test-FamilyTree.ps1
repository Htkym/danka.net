function Find-FamilyCard([string]$Name) {
    $cards = @(Get-UiControls | Where-Object { $_.automationId -like 'FamilyMember_*' -and $_.name.Contains($Name) })
    if ($cards.Count -ne 1) { throw "Expected one family card for $Name, found $($cards.Count)." }
    $cards[0].automationId
}

function Test-SavedTree([string]$Name) {
    Invoke-Control OpenFamilyTree
    Wait-Enabled TreePdf
    $child = Find-FamilyCard '架空山田花子'
    $father = Find-FamilyCard '架空山田太郎　｜　架空院釋明信'
    Invoke-Control $child
    $parent = $father.Replace('FamilyMember_', 'TreeGo_')
    Wait-Enabled $parent
    Test-UiPage "reopen-$Name" @($child,$father,$parent,'TreeOpenPerson')
    if ((Get-UiControls | Where-Object automationId -eq $parent).name -notlike '親　*') { throw 'Missing parent link.' }
}

function Test-FamilyTree {
    if (!$ExerciseDemo -or !$owned -or $owned.Id -ne $script:AppPid -or $owned.HasExited -or $workspace -ne (Join-Path $run 'demo')) {
        throw 'Use the isolated Test-Ui.ps1 demo.'
    }
    Invoke-Control NavRoster
    Invoke-Control RosterView0
    Invoke-Control NewHousehold
    Wait-Enabled HouseholdName
    Set-Field HouseholdName '架空鈴木家'
    Set-Field HouseholdCode 'S-001'
    Set-Field HouseholdReading 'かくうすずきけ'
    Test-UiPage 'suzuki-household' @('AddInitialMember','HouseholdName')
    Set-Field InitialMember0Name '鈴木 和子'
    Set-Field InitialMember0Reading 'すずき かずこ'
    Set-Field InitialMember0Relation '本人'
    Set-Field InitialMember0LivingName '釋妙華'
    Set-Field InitialMember0LivingNameReading 'しゃくみょうけ'
    Invoke-DankaUI scroll-into-view InitialMember0Relation | Out-Null
    Test-UiPage 'suzuki-head' @('InitialMember0Name','InitialMember0LivingName')
    Invoke-Control AddInitialMember
    Wait-Enabled InitialMember1Name
    Set-Field InitialMember1Name '鈴木 正夫'
    Set-Field InitialMember1Reading 'すずき まさお'
    Set-Field InitialMember1Relation '夫'
    Invoke-DankaUI scroll-into-view InitialMember1Relation | Out-Null
    if ((Get-Field InitialMember1Relation) -cne '夫' -or (Get-Field HouseholdCode) -cne 'S-001') {
        throw 'Family inputs changed before saving.'
    }
    Test-UiPage 'suzuki-member' @('InitialMember1Name','InitialMember1Relation','Save')
    Invoke-Control Save
    Wait-Enabled OpenFamilyTree
    if ((Get-Field HouseholdName) -cne '架空鈴木家' -or (Get-Field HouseholdCode) -cne 'S-001') { throw 'Wrong household after save.' }
    Test-UiPage 'suzuki-saved' @('OpenFamilyTree','AddFamily')
    Invoke-Control OpenFamilyTree
    Wait-Enabled TreeSuggest
    Invoke-Control TreeSuggest
    Wait-Control TreeApplySuggestions
    $checks = @(Get-UiControls | Where-Object automationId -like 'TreeConfirm_*')
    if ($checks.Count -ne 1 -or (Get-UiControls | Where-Object automationId -eq 'TreeApplySuggestions').isEnabled) {
        throw 'Connections must require confirmation.'
    }
    Invoke-DankaUI invoke $checks[0].automationId --action toggle-on | Out-Null
    Test-UiPage 'family-suggest' @($checks[0].automationId,'TreeApplySuggestions')
    Invoke-Control TreeApplySuggestions
    Wait-Enabled TreeAddParent
    $wife = Find-FamilyCard '鈴木 和子　｜　釋妙華'
    $husband = Find-FamilyCard '鈴木 正夫'
    Wait-Enabled ($husband.Replace('FamilyMember_', 'TreeGo_'))
    Invoke-Control TreeAddParent
    Invoke-Control TreeNewDeceased
    Wait-Enabled RelativeName
    Set-Field RelativeName '鈴木 清'
    Set-Field RelativeReading 'すずき きよし'
    Set-Field RelativeDharma '架空院釋清光'
    Set-Field RelativeRole '父'
    Set-Field RelativeDeath '令和七年四月十二日'
    Test-UiPage 'family-deceased' @('RelativeDeath','RelativeDharma','RelativeName')
    Invoke-Control PrimaryButton
    Wait-Closed RelativeName
    Wait-Enabled TreeAddChild
    $ancestor = Find-FamilyCard '鈴木 清　｜　架空院釋清光'
    Invoke-Control $wife
    Invoke-Control TreeAddChild
    Wait-Enabled TreeCommonChild
    Invoke-Control TreeNewPerson
    Wait-Enabled RelativeName
    Set-Field RelativeName '鈴木 葵'
    Set-Field RelativeRole '長女'
    Invoke-Control PrimaryButton
    Wait-Closed RelativeName
    Wait-Enabled TreeAddParent
    Test-UiPage 'family-common' @($wife,$husband,$ancestor,$wife.Replace('FamilyMember_', 'TreeGo_'),$husband.Replace('FamilyMember_', 'TreeGo_'))
    Invoke-Control TreeZoomIn
    Invoke-Control TreeActual
    Invoke-Control TreeZoomOut
    Invoke-Control TreeFit
    Invoke-Control RosterView0
    Wait-Enabled RosterSearch
    Set-Field RosterSearch '架空山田家'
    Invoke-DankaUI wait-for HouseholdsGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control (Find-Control '^HouseholdsGrid-[0-9a-f]{32}$')
    Wait-Enabled OpenFamilyTree
    Test-UiPage 'yamada-household' @('OpenFamilyTree','HouseholdName')
    Invoke-Control OpenFamilyTree
    Wait-Enabled TreePdf
    $daughter = Find-FamilyCard '架空山田花子'
    $father = Find-FamilyCard '架空山田太郎　｜　架空院釋明信'
    Invoke-Control $daughter
    Wait-Enabled TreeAddParent
    Test-UiPage 'family-tree' @($daughter,$father,'TreeAddChild','TreeAddSpouse','TreeAddParent')
    Invoke-Control TreeAddParent
    $candidate = $father.Replace('FamilyMember_', 'TreeCandidate_')
    Wait-Enabled $candidate
    Test-UiPage 'family-connect' @($candidate,'TreeSearch','TreeNewDeceased','TreeNewPerson')
    Invoke-Control $candidate
    Wait-Enabled TreeOpenPerson
    Invoke-Control (Find-Control '^TreeEdit_')
    Wait-Enabled EditTreeLabel
    Set-Field EditTreeLabel '実父'
    Set-Field EditTreeNote '架空の書庫で原本を確認'
    Set-Field EditTreeReason '原本の続柄に合わせて訂正'
    Test-UiPage 'family-correction' @('EditTreeLabel','EditTreeNote','EditTreeReason','EditTreeLineage')
    Invoke-Control PrimaryButton
    Wait-Closed EditTreeReason
    Wait-Enabled TreeOpenPerson
    if ((Get-UiControls | Where-Object automationId -eq $father).name -cnotlike '*実父*') { throw 'Corrected relationship missing from card.' }
    Invoke-Control $daughter
    Invoke-Control TreeAddSpouse
    Invoke-Control TreeNewPerson
    Wait-Enabled RelativeName
    Set-Field RelativeName '山田 光'
    Set-Field RelativeReading 'やまだ ひかる'
    Set-Field RelativeDharma '釋光明'
    Set-Field RelativeRole '夫'
    Invoke-Control PrimaryButton
    Wait-Closed RelativeName
    Wait-Enabled TreeAddChild
    foreach ($child in '山田 葵','山田 直樹') {
        Invoke-Control $daughter
        Invoke-Control TreeAddChild
        Wait-Enabled TreeCommonChild
        if ($child -eq '山田 葵') { Invoke-DankaUI invoke TreeCommonChild --action toggle-off | Out-Null }
        Invoke-Control TreeNewPerson
        Wait-Enabled RelativeName
        Set-Field RelativeName $child
        Set-Field RelativeRole $(if ($child -eq '山田 葵') { '長女' } else { '長男' })
        Invoke-Control PrimaryButton
        Wait-Closed RelativeName
        Wait-Enabled TreeAddChild
        if ($child -eq '山田 葵') {
            $firstChild = Find-FamilyCard $child
            Invoke-Control (Find-FamilyCard '山田 光')
            Invoke-Control TreeAddChild
            Wait-Enabled TreeCommonChild
            Invoke-Control ($firstChild.Replace('FamilyMember_', 'TreeCandidate_'))
            Wait-Enabled TreeAddChild
            Wait-Enabled ($daughter.Replace('FamilyMember_', 'TreeGo_'))
        }
    }
    $left = Find-FamilyCard '山田 葵'
    $right = Find-FamilyCard '山田 直樹'
    Invoke-Control $right
    Invoke-Control TreeLeft
    Wait-Enabled TreeRight
    Invoke-DankaUI focus $right | Out-Null
    Send-Keys 'right'
    Invoke-DankaUI wait-for $left -p HasKeyboardFocus --value True -t 5000 | Out-Null
    Invoke-Control ClosePane
    Wait-Closed TreeAddChild
    Test-UiPage 'family-linked' @($daughter,$father,$left,$right,'TreeFit')
    Invoke-Control TreePdf
    Wait-Enabled TreeHandout
    Test-UiPage 'family-print' @('TreeHandout','TreeOffice')
    Test-Report TreeHandout 'family-handout'
    Test-Report TreeOffice 'family-office'
    Invoke-Control ClosePane
    Wait-Closed TreeOffice
    Invoke-Control $daughter
    Invoke-Control TreeAddParent
    Wait-Enabled TreeSearch
    Select-Relation TreeSearch '架空院釋清光' -ExpectedName '鈴木 清'
    Wait-Enabled $ancestor
    Test-UiPage 'family-relatives' @($ancestor,$daughter,'TreeRelatives')
    Invoke-DankaUI invoke TreeRelatives --action toggle-off | Out-Null
    Wait-Closed $ancestor
    Wait-Enabled $daughter
}
