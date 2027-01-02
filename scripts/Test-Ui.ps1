[CmdletBinding(DefaultParameterSetName='Inspect')]
param(
    [Parameter(Mandatory, ParameterSetName='Inspect')][int]$AppPid,
    [Parameter(Mandatory, ParameterSetName='Demo')][switch]$ExerciseDemo,
    [Parameter(ParameterSetName='Demo')][switch]$JapaneseIme
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src/Danka.NET.UI.WinUI/Danka.NET.UI.WinUI.csproj'
$results = [Collections.Generic.List[object]]::new()

Add-Type -Namespace DankaDesktop -Name Input -MemberDefinition @"
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr handle,out uint id);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForSystem();
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr hwnd,System.IntPtr after,int x,int y,int width,int height,uint flags);
[System.Runtime.InteropServices.DllImport("imm32.dll")] private static extern nint ImmGetDefaultIMEWnd(nint hwnd);
[System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint SendMessageW(nint hwnd,int msg,nint wParam,nint lParam);
public static bool ImeOpen(nint window) {
    if(GetForegroundWindow()!=window) throw new System.InvalidOperationException("The demo must be in the foreground.");
    var ime=ImmGetDefaultIMEWnd(window);
    if(ime==0) throw new System.InvalidOperationException("Japanese IME is required.");
    return SendMessageW(ime,0x283,5,0)!=0;
}
"@

function Invoke-DankaUI {
    if ($ExerciseDemo -and $owned.HasExited) { throw "The demo exited with code $($owned.ExitCode) before $($args[0])." }
    if ($ExerciseDemo -and $args[0] -in 'focus','click','send-keys','drag') {
        $foreground = [Diagnostics.Stopwatch]::StartNew()
        $foregroundReported = $false
        do {
            [uint32]$receiver = 0
            [void][DankaDesktop.Input]::GetWindowThreadProcessId([DankaDesktop.Input]::GetForegroundWindow(), [ref]$receiver)
            if ($receiver -eq $script:AppPid) { break }
            if (!$foregroundReported) {
                Write-Warning "Waiting for Danka.NET to return to the foreground (PID $AppPid)."
                $foregroundReported = $true
            }
            if ($owned.WaitForExit(250) -or $foreground.Elapsed.TotalMinutes -ge 8) { throw 'The demo lost foreground focus. Stopping desktop input.' }
        } while ($true)
    }
    $output = & winapp ui @args -a $script:AppPid
    if ($LASTEXITCODE) { throw "winapp ui $($args[0]) failed on $($args[1])" }
    $output
}

function Get-UiElements($nodes) {
    foreach ($node in $nodes) {
        $node
        if ($node.children) { Get-UiElements $node.children }
    }
}

function Get-UiControls {
    $snapshot = Invoke-DankaUI inspect --interactive -d 64 --json | ConvertFrom-Json -Depth 128
    foreach ($window in $snapshot.windows) {
        Get-UiElements $window.elements | Where-Object { $_.type -ne 'MenuItem' -or 'MenuBar' -notin $_.ancestorPath }
    }
}

function Test-UiPage([string]$Name, [string[]]$Required, [string[]]$Absent = @(), [switch]$NoScreenshot) {
    $controls = @(Get-UiControls)
    if (!$controls.Count) { throw "No controls in $Name" }
    $anonymous = @($controls | Where-Object { [string]::IsNullOrWhiteSpace($_.automationId) })
    if ($anonymous.Count) { throw "Missing AutomationId in $Name for $($anonymous.type -join ', ')" }
    $ids = $controls.automationId
    if ($ids -match '^(ChangeReason|RestoreReason|CsvUndoReason|EditTreeReason|RemoveTreeReason|DayRuleConfirmation|HouseholdReading)$') {
        throw "Obsolete input in $Name"
    }
    foreach ($id in $Required) { if ($id -notin $ids) { throw "Missing $id in $Name ($($ids -join ' '))" } }
    foreach ($id in $Absent) { if ($id -in $ids) { throw "Unexpected $id in $Name" } }
    $shapes = @($controls | Where-Object automationId -Like 'MapShape_*')
    if ($shapes.Count -and (@($shapes.automationId | Sort-Object -Unique).Count -ne $shapes.Count -or
        ($shapes | Where-Object { !$_.name -or $_.automationId -notmatch '^MapShape_[0-9a-f]{32}$' }))) {
        throw "Invalid or duplicate map shape in $Name"
    }
    if ($ExerciseDemo -and !$NoScreenshot) {
        $image = Join-Path $run "$Name.png"
        Invoke-DankaUI screenshot -o $image --json | Out-Null
        if (!(Test-Path -LiteralPath $image -PathType Leaf) -or !(Get-Item -LiteralPath $image).Length) { throw "Missing $Name screenshot." }
        $controls | Select-Object automationId,x,y,width,height | ConvertTo-Json -AsArray |
            Set-Content -LiteralPath (Join-Path $run "$Name.bounds.json")
    }
    $results.Add([pscustomobject]@{ Page=$Name; Controls=$controls.Count; Shapes=$shapes.Count })
    Write-Host "$Name ($($controls.Count) controls)"
}

function Wait-Control([string]$Id) { Invoke-DankaUI wait-for $Id -t 12000 | Out-Null }
function Wait-Enabled([string]$Id) { Invoke-DankaUI wait-for $Id -p IsEnabled --value True -t 12000 | Out-Null }
function Wait-Closed([string]$Id) {
    $kind = @(if ($Id -eq 'Save') { '--type'; 'Button' })
    Invoke-DankaUI wait-for $Id --gone @kind -t 12000 | Out-Null
}
function Wait-AutoSave { Invoke-DankaUI wait-for AutoSaveStatus -p Name --value '✓ 保存済み' -t 30000 | Out-Null }
function Invoke-Control([string]$Id) { Wait-Enabled $Id; Invoke-DankaUI invoke $Id | Out-Null }
function Set-Field([string]$Id,[string]$Value) { Invoke-DankaUI set-value $Id $Value | Out-Null }
function Get-Field([string]$Id) { (Invoke-DankaUI get-value $Id --json | ConvertFrom-Json).text }
function Send-Keys([string]$Keys) { Invoke-DankaUI send-keys $Keys --via send-input | Out-Null }

function Find-Control([string]$Pattern) {
    $element = Get-UiControls | Where-Object { $_.automationId -match $Pattern } | Select-Object -First 1
    if (!$element) { throw "No control matching $Pattern" }
    $element.automationId
}

function Start-Demo {
    $running = @(Get-Process -Name Danka.NET.UI.WinUI -ErrorAction SilentlyContinue | Where-Object { !$_.HasExited })
    if ($running) { throw "Close Danka.NET before starting the demo (PID $($running.Id -join ', '))." }
    $options = @(if ($script:owned) { '--no-build' })
    $instance = & winapp run $project --arch x64 --unique-identity --detach --devtools off --json @options | ConvertFrom-Json
    if ($LASTEXITCODE -or !$instance.ProcessId) { throw "The packaged application did not start ($LASTEXITCODE) $($instance | ConvertTo-Json -Compress)" }
    $script:AppPid = $instance.ProcessId
    $script:owned = Get-Process -Id $AppPid
    [void]$owned.Handle
    $family = ($instance.AUMID -split '!')[0]
    if ($family -notmatch '^[a-zA-Z0-9.-]+[.]w[a-f0-9]{24}_[a-z0-9]+$') { throw 'The demo package identity is not isolated.' }
    $path = Join-Path $env:LOCALAPPDATA "Packages/$family/LocalCache/Local/Danka.NET/preferences.json"
    if (!$script:prefs) {
        $script:prefs = $path
        $script:original = if (Test-Path -LiteralPath $prefs) { [IO.File]::ReadAllText($prefs) }
        if ($original -and ($original | ConvertFrom-Json).SkipSignIn) { throw 'The demo identity has automatic sign-in enabled.' }
        Write-Host "Demo package $family"
    } elseif ($prefs -ne $path) { throw 'The demo package identity changed after reopening.' }
    Invoke-DankaUI wait-for HubCreate -t 60000 | Out-Null
    if (!$script:demoSized) {
        Add-Type -AssemblyName System.Windows.Forms
        $screen = [Windows.Forms.Screen]::FromHandle($owned.MainWindowHandle).WorkingArea
        $scale = [DankaDesktop.Input]::GetDpiForSystem() / 96
        $width = [int](1504 * $scale)
        $height = [int](864 * $scale)
        if ($screen.Width -ge $width -and $screen.Height -ge $height) {
            $x = $screen.X + [int](($screen.Width - $width) / 2)
            $y = $screen.Y + [int](($screen.Height - $height) / 2)
            if (![DankaDesktop.Input]::SetWindowPos($owned.MainWindowHandle, 0, $x, $y, $width, $height, 20)) { throw 'Demo window resize failed.' }
        }
        $script:demoSized = $true
    }
}

function Close-Demo {
    if ($owned -and !$owned.HasExited) {
        if (!$owned.CloseMainWindow()) { throw "Cannot request window close for the demo (PID $AppPid)." }
        if (!$owned.WaitForExit(12000)) { throw "The demo did not close within 12 seconds (PID $AppPid)." }
    }
    if ($owned.ExitCode -ne 0) { throw "The demo exited with code $($owned.ExitCode) (PID $AppPid)." }
}

function Open-Demo {
    Wait-Enabled Password
    Set-Field LoginName admin
    Set-Field Password $password
    Invoke-Control HubPrimary
    Wait-Enabled RosterSearch
}

function Set-Credentials {
    Set-Field LoginName admin
    Set-Field Password $password
    Set-Field PasswordConfirmation $password
}

function Save-OutputFile([string]$Path,[switch]$Existing) {
    if ($Existing -and !(Test-Path -LiteralPath $Path -PathType Leaf)) { throw 'Input file is missing.' }
    if (!$Existing -and (Test-Path -LiteralPath $Path)) { throw 'This test only writes new files.' }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $picker = (Invoke-DankaUI list-windows --json | ConvertFrom-Json | Where-Object className -eq '#32770').hwnd
        if (!$picker) { continue }
        $items = Get-UiElements (& winapp ui inspect -i -d 20 -w $picker --json | ConvertFrom-Json).windows[0].elements
        $edit = ($items | Where-Object { $_.type -eq 'Edit' -and $_.automationId -in '1001','1148' }).selector
        $button = ($items | Where-Object { $_.type -eq 'Button' -and $_.automationId -eq '1' }).selector
        if ($edit -and $button) {
            & winapp ui set-value $edit $Path -w $picker | Out-Null
            if ($LASTEXITCODE) { throw 'The file picker rejected the path.' }
            $entered = & winapp ui get-value $edit -w $picker --json | ConvertFrom-Json
            if ($LASTEXITCODE -or $entered.text -cne $Path) {
                & winapp ui invoke 2 --type Button -w $picker | Out-Null
                throw 'The file name changed before confirmation. Cancelled the picker.'
            }
            & winapp ui invoke $button -w $picker | Out-Null
            if ($LASTEXITCODE) { throw 'The file picker did not accept the selection.' }
            return
        }
    } while ($timer.Elapsed.TotalSeconds -lt 12)
    throw 'The file picker did not open.'
}

function Close-OutputDialog([string]$Name, [switch]$Document) {
    Wait-Enabled ShowOutputFolder
    $required = @('ShowOutputFolder','CloseButton')
    if ($Document) {
        Invoke-DankaUI wait-for PrimaryButton -p Name --value 'ファイルを開く' -t 3000 | Out-Null
        Invoke-DankaUI wait-for SecondaryButton -p Name --value 'このまま印刷' -t 3000 | Out-Null
        $required += 'PrimaryButton','SecondaryButton'
    }
    Test-UiPage "$Name-saved" $required
    Invoke-Control CloseButton
    Wait-Closed ShowOutputFolder
}

function Get-ControlWidth([string]$Id) {
    $width = (Get-UiControls | Where-Object automationId -eq $Id | Select-Object -First 1).width
    if (!$width) { throw "No visible width for $Id" }
    $width
}

function Restore-Demo([string]$Archive,[string]$Name) {
    $target = Join-Path $run $Name
    if (Test-Path -LiteralPath $target) { throw 'Restore destination already exists.' }
    [void][IO.Directory]::CreateDirectory($target)
    Start-Demo
    Invoke-Control HubRestore
    Wait-Control RecoveryCode
    Test-UiPage "restore-$Name" @('ChooseArchive','ReplaceExisting','RecoveryCode','HubPrimary') @('ExistingPassword')
    Set-Field Archive $Archive
    Set-Field WorkspaceDirectory $target
    Set-Field RecoveryCode $recovery
    Set-Credentials
    Invoke-Control HubPrimary
    Invoke-Control PrimaryButton
    Wait-Control RecoveryCodeValue
    $restoredCode = Get-Field RecoveryCodeValue
    if (!$restoredCode -or (($restoredCode -ceq $recovery) -ne ($Name -eq 'backup'))) { throw 'Unexpected recovery code rotation.' }
    Invoke-Control PrimaryButton
    Open-Demo
    Test-HouseholdColumns -Customized
    if ((Get-ControlWidth 'HouseholdsGrid-Sort-世帯名') -ne $columnWidth) { throw "Column width was lost in $Name" }
    Set-Field RosterSearch '架空山田家'
    Invoke-DankaUI wait-for HouseholdsGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control (Find-Control '^HouseholdsGrid-[0-9a-f]{32}$')
    Wait-Enabled HouseholdName
    Test-SavedHousehold
    Test-UiPage $Name @('HouseholdName','AddFamily')
    if ((Get-ControlWidth 'HouseholdName') -ne $detailWidth) { throw "Pane width was lost in $Name" }
    Test-SavedTree $Name
    Close-Demo
}


function Select-Option([string]$Id,[int]$Index) {
    Invoke-DankaUI focus $Id | Out-Null
    Send-Keys ('alt+down home ' + ('down ' * $Index) + 'enter')
}

function Select-Relation([string]$Id,[string]$Value,[string]$HitId,[string]$ExpectedName = $Value,[switch]$Click) {
    Invoke-DankaUI focus TextBox --root $Id | Out-Null
    Invoke-DankaUI send-keys $Value --via send-input --verbatim | Out-Null
    if (!$HitId) {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        do {
            $hits = @(Get-UiControls | Where-Object {
                $title = $_.name -creplace '^(人物|過去帳)　',''
                $_.automationId -match "^$Id-[0-9a-f]{32}$" -and
                    ($title -ceq $ExpectedName -or $title.StartsWith("$ExpectedName　", [StringComparison]::Ordinal))
            })
            if ($hits.Count -gt 1) { throw "Ambiguous match for $Value in $Id" }
            if ($hits.Count -eq 1) { $HitId = $hits[0].automationId; break }
        } while ($timer.Elapsed.TotalSeconds -lt 12)
        if (!$HitId) { throw "No suggestion for $Value in $Id" }
    }
    Wait-Control $HitId
    if ($Click) { Invoke-DankaUI click $HitId | Out-Null }
    else { Send-Keys 'down enter' }
    Wait-Closed $HitId
}

function Test-JapaneseInput([string]$Id, [string]$Reading) {
    Invoke-DankaUI scroll-into-view $Id | Out-Null
    Invoke-DankaUI focus $Id | Out-Null
    Invoke-DankaUI wait-for $Id -p HasKeyboardFocus --value True -t 3000 | Out-Null
    $window = $owned.MainWindowHandle
    $sequence = ('KAKUUYAMADATAROUNOKAZOKU'.ToCharArray() | ForEach-Object { 'vk=0x' + ([int]$_).ToString('X') }) -join ' '
    foreach ($part in 1..5) {
        if (![DankaDesktop.Input]::ImeOpen($window)) { throw "Expected Japanese IME on focus in $Id." }
        Send-Keys "$sequence $sequence enter"
    }
    $expected = 'かくうやまだたろうのかぞく' * 10
    Invoke-DankaUI wait-for $Id -p Value --value $expected -t 12000 | Out-Null
    if (![string]::Equals((Get-Field $Id), $expected, [StringComparison]::Ordinal)) { throw 'IME text mismatch.' }
    if ($Reading) {
        Invoke-DankaUI wait-for $Reading -p Value --value $expected -t 12000 | Out-Null
        if (![string]::Equals((Get-Field $Reading), $expected, [StringComparison]::Ordinal)) { throw 'IME reading mismatch.' }
    }
    Write-Host "IME committed $($expected.Length) characters in $Id"
    return $expected
}

function Test-HouseholdColumns([switch]$Customized) {
    $titles = if ($Customized) { '世帯名、代表者、代表者よみ、住所、電話番号、地区、維持費、区分' }
              else { '世帯名、代表者、代表者よみ、住所、電話番号、地区、区分' }
    Invoke-DankaUI wait-for HouseholdsGrid -p Name --value $titles -t 12000 | Out-Null
}

function Test-SavedHousehold {
    if ((Get-Field HouseholdName) -cne '架空山田家' -or (Get-Field HouseholdCode) -cne $script:householdCode -or
        (Get-Field MaintenanceFee) -cne '12000') { throw 'Household data did not survive reopening.' }
    if ($script:expectedNote -and (Get-Field HouseholdNote) -cne $script:expectedNote) { throw 'Autosave lost IME text.' }
}

function Test-Roster {
    Test-UiPage 'roster' @('NavRoster','NavMemorial','NavTables','NavBurial','NavProtection','NavAdmin','Lock','Account','NewHousehold')
    Invoke-DankaUI wait-for NavProtection -p Name --value 'バックアップ' -t 3000 | Out-Null
    Invoke-DankaUI wait-for NavAdmin -p Name --value '設定' -t 3000 | Out-Null
    Send-Keys 'ctrl+f'
    Invoke-DankaUI wait-for RosterSearch -p HasKeyboardFocus --value True -t 3000 | Out-Null
    Invoke-Control NewHousehold
    Wait-Control HouseholdName
    $name = '架空山田家'
    $script:householdCode = Get-Field HouseholdCode
    if ($householdCode -cnotmatch '^H-[23456789ABCDEFGHJKMNPQRSTUVWXYZ]{6}$') { throw 'Invalid generated household code.' }
    if ($JapaneseIme) { $name = Test-JapaneseInput HouseholdName }
    else {
        Set-Field HouseholdName $name
        Invoke-DankaUI focus HouseholdName | Out-Null
    }
    Wait-Enabled Save
    Test-UiPage 'household' @('Save','CancelEdit','DetailSplitter','RegenerateHouseholdCode','MaintenanceFee','GraveStatus','BuddhaCount') @('AutoSaveNow')
    Invoke-DankaUI wait-for HouseholdName -p HasKeyboardFocus --value True -t 3000 | Out-Null
    [void]$owned.CloseMainWindow()
    Wait-Control SecondaryButton
    Invoke-Control CloseButton
    Wait-Closed SecondaryButton
    Wait-Enabled HouseholdName
    Invoke-DankaUI wait-for HouseholdName -p HasKeyboardFocus --value True -t 3000 | Out-Null
    if (![string]::Equals((Get-Field HouseholdName), $name, [StringComparison]::Ordinal)) { throw 'Close cancelled but draft not retained.' }
    if ($JapaneseIme) { Set-Field HouseholdName '架空山田家' }
    Test-UiPage 'named-household' @('HouseholdName','HouseholdCode','Save')
    Send-Keys 'ctrl+s'
    Wait-Enabled AddFamily
    Test-UiPage 'household-saved' @('AddFamily','OpenFamilyTree') @('Save')
    Invoke-DankaUI scroll-into-view MaintenanceFee | Out-Null
    Invoke-DankaUI focus MaintenanceFee | Out-Null
    if ($JapaneseIme -and [DankaDesktop.Input]::ImeOpen($owned.MainWindowHandle)) { throw 'Expected direct input for the maintenance fee.' }
    Set-Field MaintenanceFee '12000'
    Wait-AutoSave
    Invoke-DankaUI wait-for MaintenanceFee -p HasKeyboardFocus --value True -t 3000 | Out-Null
    Test-UiPage 'autosave' @('MaintenanceFee','BuddhaCount') @('Save')
    if ($JapaneseIme) {
        $script:expectedNote = Test-JapaneseInput HouseholdNote
        Wait-AutoSave
        Invoke-DankaUI wait-for HouseholdNote -p HasKeyboardFocus --value True -t 3000 | Out-Null
    }
    $script:expectedNote = "終了直前の入力　$script:expectedNote"
    Set-Field HouseholdNote $script:expectedNote
    Close-Demo
    Start-Demo
    Wait-Control HubOther
    Invoke-Control HubPrimary
    Open-Demo
    Invoke-Control (Find-Control '^HouseholdsGrid-[0-9a-f]{32}$')
    Wait-Enabled AddFamily
    Test-SavedHousehold
    Invoke-Control AddFamily
    Wait-Enabled PersonName
    if ($JapaneseIme) { [void](Test-JapaneseInput PersonName PersonReading) }
    Set-Field PersonName '架空山田太郎'
    Set-Field PersonReading 'かくうやまだたろう'
    Set-Field (Find-Control '^Membership.*Relationship$') '父'
    Set-Field BirthDate '昭和十五年三月'
    Wait-Enabled Save
    Invoke-DankaUI focus PersonName | Out-Null
    Invoke-DankaUI wait-for PersonName -p HasKeyboardFocus --value True -t 3000 | Out-Null
    Test-UiPage 'family' @('BirthDateDetails','AddAlias','Save')
    Invoke-Control Save
    Wait-Enabled Representative
    Select-Option Representative 1
    Send-Keys 'ctrl+s'
    Wait-AutoSave
    Wait-Enabled HouseholdName
    Invoke-DankaUI focus HouseholdName | Out-Null
    Invoke-DankaUI wait-for HouseholdName -p HasKeyboardFocus --value True -t 3000 | Out-Null
    Test-UiPage 'edit' @('HouseholdName','Representative','OpenFamilyTree')
    $before = Get-ControlWidth 'HouseholdName'
    Invoke-Control DetailSplitter
    $script:detailWidth = Get-ControlWidth 'HouseholdName'
    if ($detailWidth -eq $before) { throw 'The detail pane did not resize.' }
    Invoke-DankaUI focus HouseholdName | Out-Null
    Send-Keys 'esc'
    Wait-Closed HouseholdName
    Invoke-DankaUI wait-for HouseholdsGrid-Count -p Name --value '1 件' -t 3000 | Out-Null
    Test-HouseholdColumns
    Invoke-Control HouseholdColumnsButton
    Wait-Enabled HouseholdColumn_MaintenanceFee
    Invoke-DankaUI invoke HouseholdColumn_MaintenanceFee --action toggle-on | Out-Null
    Invoke-Control HouseholdColumnUp_MaintenanceFee
    Test-UiPage 'columns' @('HouseholdColumn_MaintenanceFee','HouseholdColumn_HouseholdCode','HouseholdColumnsReset','PrimaryButton')
    Invoke-Control PrimaryButton
    Wait-Closed HouseholdColumnsReset
    Test-HouseholdColumns -Customized
    Test-UiPage 'custom-roster' @('HouseholdsGrid-Sort-維持費','HouseholdsGrid-Sort-代表者よみ') @('HouseholdsGrid-Sort-世帯番号')
    $header = 'HouseholdsGrid-Sort-世帯名'
    $before = Get-ControlWidth $header
    Invoke-DankaUI focus $header | Out-Null
    Send-Keys 'ctrl+right'
    $script:columnWidth = Get-ControlWidth $header
    if ($columnWidth -le $before) { throw 'The household column did not expand.' }
    $row = Find-Control '^HouseholdsGrid-[0-9a-f]{32}$'
    Invoke-DankaUI focus $row | Out-Null
    Send-Keys 'ctrl+enter'
    Wait-Control '家族　架空山田太郎（父）'
    $member = Find-Control '^Row[0-9a-f]{32}Member'
    Test-UiPage 'expanded-household' @($row,$member) @('HouseholdName')
    Invoke-DankaUI click "$row-Expand" | Out-Null
    Wait-Closed $member
    Invoke-Control RosterView2
    Wait-Control 'PeopleGrid-Sort-氏名'
    Test-UiPage 'people' @('RosterSearch','NewPerson')
    Invoke-Control NavBurial
    Wait-Enabled BurialNewSite
    Invoke-Control NavMemorial
    Wait-Enabled NewDeceased
    Invoke-Control NavRoster
    Wait-Control 'PeopleGrid-Sort-氏名'
    Send-Keys 'ctrl+f'
    Invoke-DankaUI wait-for RosterSearch -p HasKeyboardFocus --value True -t 3000 | Out-Null
}

function Select-RegisterPerson([string]$Id, [string]$Name) {
    Invoke-Control $Id
    Wait-Enabled DeathPersonSearch
    Set-Field DeathPersonSearch $Name
    $rows = @(Get-UiControls | Where-Object {
        $_.automationId -match '^DeathPerson-[0-9a-f]{32}$' -and $_.name.StartsWith("$Name　", [StringComparison]::Ordinal)
    })
    if ($rows.Count -ne 1) { throw "Expected one match for $Name in $Id, found $($rows.Count)" }
    Invoke-Control $rows[0].automationId
    Wait-Closed DeathPersonSearch
}

function Test-DeceasedColumns {
    $standard = '俗名、戒名・法名、没年、没年月日・原記載、確認、年齢の原記載、読み、戒名・法名の読み、世帯数'
    Invoke-Control DeceasedColumnsButton
    Wait-Enabled DeceasedColumn_Households
    Invoke-DankaUI invoke DeceasedColumn_Households --action toggle-on | Out-Null
    Invoke-Control DeceasedColumnUp_Households
    Invoke-DankaUI invoke DeceasedColumn_RecordedAge --action toggle-off | Out-Null
    Test-UiPage 'register-columns' @('DeceasedColumn_Note','DeceasedColumn_BirthDate','DeceasedColumnsReset','PrimaryButton')
    Invoke-Control PrimaryButton
    Invoke-DankaUI wait-for DeceasedGrid -p Name --value '俗名、戒名・法名、没年、没年月日・原記載、確認、読み、戒名・法名の読み、世帯名、世帯数' -t 5000 | Out-Null
    Invoke-Control DeceasedColumnsButton
    Invoke-Control DeceasedColumnsReset
    Invoke-Control PrimaryButton
    Invoke-DankaUI wait-for DeceasedGrid -p Name --value $standard -t 5000 | Out-Null
}

function Test-Memorial {
    Invoke-Control NavMemorial
    Invoke-DankaUI wait-for MemorialSections1 -p Name --value '年忌対象者一覧' -t 5000 | Out-Null
    Invoke-DankaUI wait-for MemorialSections3 -p Name --value '年忌・忌日の設定' -t 5000 | Out-Null
    Invoke-Control NewDeceased
    Wait-Enabled DeathPersonSearch
    $first = Find-Control '^DeathPerson-[0-9a-f]{32}$'
    Test-UiPage 'person-picker' @('DeathPersonSearch','DeathPersonFilter0','DeathPersonFilter1','DeathPersonCreate',$first)
    Set-Field DeathPersonSearch '架空山田太郎'
    Invoke-DankaUI wait-for DeathPersonFilter0 -p Name --value '未登録 1人（選択中）' -t 5000 | Out-Null
    Invoke-DankaUI focus DeathPersonSearch | Out-Null
    Send-Keys 'down enter'
    Wait-Enabled SecularName
    if ((Get-Field SecularName) -cne '架空山田太郎') { throw 'Wrong person.' }
    Invoke-DankaUI wait-for DeceasedSubjectSelected -p Name --value '本人　架空山田太郎（選択中）' -t 3000 | Out-Null
    Invoke-DankaUI wait-for DeceasedSubjectHouseholds -p Name --value '名簿の所属　架空山田家（代表者）' -t 3000 | Out-Null
    Test-UiPage 'selected-person' @('ReselectDeceased','SecularName','DeathDate') @('DeceasedSubject')
    Invoke-Control NavTables
    Invoke-Control CloseButton
    Wait-Enabled ReselectDeceased
    Wait-Control DeceasedSubjectSelected
    Select-Relation DeceasedHousehold '架空山田家' -Click
    Wait-Control DeceasedHouseholdSelected
    Set-Field DeathDate '2025年'
    Set-Field DharmaName '架空院釋明信'
    Set-Field DharmaReading 'かくういんしゃくみょうしん'
    Invoke-Control ReselectDeceased
    Wait-Enabled DeathPersonSearch
    Invoke-Control CloseButton
    Wait-Enabled ReselectDeceased
    if ((Get-Field DeathDate) -cne '2025年' -or (Get-Field DharmaName) -cne '架空院釋明信') { throw 'Reselection lost the draft.' }
    $inherited = Find-Control '^DeceasedFamily[0-9a-f]{32}Relation$'
    if ((Get-Field $inherited) -cne '父') { throw 'Household membership was not inherited.' }
    $successor = Find-Control '^DeathSuccessor[0-9a-f]{32}$'
    Invoke-DankaUI scroll-into-view SecularName | Out-Null
    Test-UiPage 'register' @('DeathDateDetails','Save') @('DeathDateDay')
    Invoke-Control DeathDateDetails
    Wait-Control DeathDateYear
    Test-UiPage 'date-evidence' @('DeathDateCalendar','DeathDatePrecision','DeathDateBasis','DeathDateVerification')
    if ((Get-Field DeathDateYear) -ne '2025' -or (Get-Field DeathDateMonth) -or (Get-Field DeathDateDay)) { throw 'Unexpected calendar components.' }
    Invoke-Control DeathDateDetails
    Wait-Closed DeathDateYear
    Invoke-Control DeceasedRelated
    Wait-Enabled DeathPersonSearch
    Set-Field DeathPersonSearch '架空山田花子'
    Invoke-Control DeathPersonCreate
    Wait-Enabled InlineName
    if ((Get-Field InlineName) -cne '架空山田花子') { throw 'Wrong inline name.' }
    Test-UiPage 'inline-person' @('InlineReading','InlineRegister','InlineCancel')
    Set-Field InlineReading 'かくうやまだはなこ'
    Invoke-Control InlineRegister
    Wait-Closed InlineName
    $relation = Find-Control '^DeceasedPerson[0-9a-f]{32}Relation$'
    Set-Field $relation '娘'
    if ((Get-UiControls | Where-Object automationId -eq 'Save').isEnabled) { throw 'Representative replacement is required.' }
    Wait-Enabled $successor
    Select-RegisterPerson $successor '架空山田花子'
    Wait-Control ($successor + 'Selected')
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    if ((Get-Field $relation) -cne '娘') { throw 'Inline relationship was lost.' }
    Invoke-DankaUI scroll-into-view SecularName | Out-Null
    Test-UiPage 'deceased' @('DeceasedFamilyTree','SecularName','DharmaName')
    Test-DeceasedColumns
    Invoke-Control MemorialSections3
    Wait-Enabled JodoRuleItems
    Invoke-DankaUI wait-for Anniversary1 --value On -t 3000 | Out-Null
    Invoke-DankaUI wait-for Anniversary25 --value Off -t 3000 | Out-Null
    Test-UiPage 'rule' @('StandardRuleItems','JodoRuleItems','Anniversary3','Anniversary100','AddRuleItem') @('RuleCode','ConfirmRule','Save')
    Invoke-Control JodoRuleItems
    Invoke-DankaUI wait-for Anniversary25 --value On -t 3000 | Out-Null
    Wait-AutoSave
    Invoke-Control MemorialSections1
    Wait-Enabled CalculateCandidates
    Invoke-DankaUI wait-for CalculateCandidates -p Name --value '対象者を表示' -t 5000 | Out-Null
    Test-UiPage 'year' @('CandidateYear','CalculateCandidates','ExportMemorialCsv') @('CandidateRule')
    Set-Field CandidateYear 2026
    Invoke-Control CalculateCandidates
    Wait-Enabled ExportMemorialCsv
    $badge = Find-Control '^CandidateStatus'
    Invoke-DankaUI wait-for CandidateFilter2 -p Name --value '計算できない記録' -t 5000 | Out-Null
    Test-UiPage 'candidates' @('CandidateFilter1','ExportMemorialCsv','MemorialCandidatesGrid-Sort-年忌の該当日','MemorialCandidatesGrid-Sort-該当理由',$badge)
    Invoke-Control $badge
    Invoke-DankaUI wait-for BackToCandidates -p Name --value '年忌対象者一覧に戻る' -t 5000 | Out-Null
    if ((Get-Field DeathDate) -cne '2025年') { throw 'Partial date changed.' }
    Invoke-Control BackToCandidates
    Invoke-Control ExportMemorialCsv
    Invoke-Control PrimaryButton
    $csv = Join-Path $run 'candidates.csv'
    Save-OutputFile $csv
    Close-OutputDialog 'candidates' -Document
    Wait-Enabled ExportMemorialCsv
    if ((Get-Content -LiteralPath $csv -Raw) -notmatch '月日不明') { throw 'Expected year precision in CSV.' }
}


function Test-BurialRecord($Kind,$Lookup,$Target,$DateField,$Date,$NoteField) {
    $new = if ($Kind -eq 'Right') { 'NewBurialRight' } else { 'NewInterment' }
    Invoke-Control $new
    Wait-Enabled $Lookup
    Select-Relation $Lookup $Target -Click
    Wait-Control ($Lookup + 'Selected')
    Set-Field $DateField $Date
    Test-UiPage "create-$Kind" @($NoteField,$DateField,'Save')
    Invoke-Control Save
    Wait-Closed Save
    $actions = Find-Control "^Actions$Kind-"
    Invoke-Control $actions
    Invoke-Control ($actions -replace '^Actions','Correct')
    Wait-Enabled BurialCorrectionNote
    if ((Get-Field $DateField) -cne $Date) { throw "Original date missing in $Kind" }
    Set-Field $NoteField '架空台帳の備考を訂正'
    Test-UiPage "correct-$Kind" @($NoteField,$DateField,'BurialCorrectionNote','Save')
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    if ((Find-Control "^Actions$Kind-") -eq $actions) { throw "No correction recorded for $Kind" }
}

function Test-BurialHistory {
    $rowPattern = '^BurialSpacesGrid-[0-9a-f-]{36}$'
    $source = Find-Control $rowPattern
    $split = Find-Control '^SplitInterment-'
    $previous = Find-Control '^SucceedRight-'
    Invoke-Control $previous
    Wait-Enabled RightHolder
    Select-Relation RightHolder '架空山田花子'
    Set-Field KnownSince '2026年'
    Test-UiPage 'succession' @('RightContactNote','KnownSince','Save')
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    Wait-Enabled $split
    if ((Find-Control '^SucceedRight-') -eq $previous) { throw 'Missing successor.' }
    $release = Find-Control '^RelinquishRight-'
    Invoke-Control $release
    Wait-Enabled RelinquishedOn
    Set-Field RelinquishedOn '2026年'
    Invoke-DankaUI wait-for Save -p IsEnabled --value False -t 3000 | Out-Null
    Invoke-Control CancelEdit
    Wait-Enabled $split
    foreach ($code in 'B-02','C-03') {
        $rows = (Get-UiControls).automationId -match $rowPattern
        Invoke-Control BurialNewSpace
        Wait-Closed NewBurialRight
        Wait-Enabled BurialCode
        Set-Field BurialCode $code
        Select-Option BurialUsage 1
        if ($code -eq 'C-03') { Select-Option BurialKind 2 }
        Invoke-Control Save
        Wait-Closed Save
        Wait-Control NewInterment
        $new = @((Get-UiControls).automationId -match $rowPattern | Where-Object { $_ -notin $rows })
        if ($new.Count -ne 1) { throw "Missing new plot $code." }
        $target = [guid]($new[0] -replace '^BurialSpacesGrid-','')
        Invoke-Control $source
        $action = if ($code -eq 'B-02') { $split } else { $split -replace '^SplitInterment-','Rebury-' }
        Invoke-Control $action
        Wait-Enabled TransferSpace
        Select-Relation TransferSpace $code ('TransferSpace-' + $target.ToString('N'))
        Wait-Enabled TransferSpaceClear
        Set-Field TransferDate '2026年'
        Test-UiPage "transfer-$code" @('TransferSpaceClear','TransferDate','TransferNote','Save')
        Invoke-Control Save
        Invoke-Control PrimaryButton
        Wait-Closed Save
        Wait-Enabled NewInterment
        if ((Get-Field BurialCode) -cne $code) { throw "Wrong destination after transfer to $code." }
        if ($code -eq 'B-02') {
            $script:activeBurialRow = $new[0]
            Invoke-Control NewBurialRight
            Wait-Enabled RightHousehold
            Select-Relation RightHousehold '架空山田家'
            Set-Field KnownSince '2026年'
            Invoke-Control Save
            Wait-Closed Save
            Wait-Enabled NewInterment
        }
    }
    Invoke-Control (Find-Control '^IntermentHistory-')
    $originalLink = $split -replace '^SplitInterment-','HistorySpace-'
    Wait-Enabled $originalLink
    Invoke-DankaUI scroll-into-view $originalLink | Out-Null
    Test-UiPage 'reburial-history' @($originalLink,'NewInterment')
    Invoke-Control $originalLink
    Invoke-Control $release
    Wait-Enabled RelinquishedOn
    Set-Field RelinquishedOn '2026年'
    Select-Option AfterReturn 1
    Test-UiPage 'relinquish' @('RelinquishedOn','AfterReturn','Save')
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    Invoke-DankaUI wait-for NewInterment -p IsEnabled --value False -t 12000 | Out-Null
    if ((Get-Field BurialCode) -cne 'A-01' -or (Get-UiControls).automationId -match '^(SucceedRight|Rebury)-') {
        throw 'The returned plot still has current records.'
    }
}

function Get-MapNumber([string]$Id) {
    [double](Invoke-DankaUI get-value InputBox --root $Id --json | ConvertFrom-Json).text
}

function Show-MapNumbers {
    Wait-Enabled MapNumbers
    $toggle = Get-UiControls | Where-Object automationId -eq 'MapNumbers'
    if ($toggle.name -eq '数値で微調整 ▸') { Invoke-Control MapNumbers }
}

function Open-MapDocument {
    Wait-Enabled MapInspector
    if ('MapSections1' -notin (Get-UiControls).automationId) { Invoke-Control MapInspector }
    Invoke-Control MapSections1
    Wait-Enabled MapName
    Show-MapNumbers
    Wait-Control MapWidth
}

function Publish-Map {
    Invoke-Control MapPublish
    Invoke-Control PrimaryButton
    Invoke-DankaUI wait-for MapPublishedState -p Name --value '公開済み' -t 30000 | Out-Null
}

function Test-Burial {
    Invoke-Control NavBurial
    Invoke-Control BurialNewSite
    Wait-Enabled BurialSiteName
    Set-Field BurialSiteName '検証墓地'
    Invoke-Control Save
    Wait-Enabled MapInspector
    Invoke-Control BurialSurface0
    Wait-Enabled BurialTreeToggle
    if ('BurialNewLocation' -notin (Get-UiControls).automationId) { Invoke-Control BurialTreeToggle }
    Invoke-Control BurialNewLocation
    Wait-Enabled BurialLocationName
    Set-Field BurialLocationName '東地区'
    Invoke-Control Save
    Wait-Closed Save
    Invoke-Control BurialNewSpace
    Wait-Enabled BurialCode
    Set-Field BurialCode 'A-01'
    Select-Option BurialUsage 2
    Select-Option BurialVerification 1
    Select-Option BurialRestriction 0
    Set-Field BurialEvidence '架空台帳で照合'
    Invoke-Control Save
    Wait-Closed Save
    Test-UiPage 'burial' @('BurialSite','BurialSurface1','BurialSurface2','BurialCode','NewBurialRight','NewInterment')
    Test-BurialRecord Right RightHousehold '架空山田家' KnownSince '2021年' RightContactNote
    Test-BurialRecord Interment IntermentDeceased '架空山田太郎' IntermentDate '2025年' IntermentNote
    Invoke-Control BurialSurface1
    Open-MapDocument
    Set-Field MapName '東地区案内図'
    Wait-AutoSave
    Test-UiPage 'map-document' @('MapName','MapNumbers') @('MapSave')
    foreach ($dimension in 'MapWidth','MapHeight') {
        if ((Get-MapNumber $dimension) -le 0) { throw "Missing diagram dimension $dimension" }
    }
    Invoke-Control MapSections2
    Wait-Control MapImportVisitor
    Test-UiPage 'map-background' @('MapLayers0','MapLayers1','MapLayers2','MapImportInternal','MapImportVisitor')
    Invoke-Control MapMode0
    Invoke-Control MapAddShape
    Wait-Enabled MapLinkSelected
    $left = Get-MapNumber MapShapeX
    $width = Get-MapNumber MapShapeWidth
    $shape = Find-Control '^MapShape_'
    Test-UiPage 'new-map' @($shape,'MapLinkSelected','MapUnlinked','MapZoomIn','MapFit') @('MapImportVisitor')
    Invoke-DankaUI focus $shape | Out-Null
    Send-Keys 'right ctrl+shift+right'
    Invoke-DankaUI wait-for InputBox --root MapShapeWidth -p Value --value ($width + 1) -t 3000 | Out-Null
    if ((Get-MapNumber MapShapeX) -ne ($left + 1)) { throw 'The arrow key did not move the selected shape.' }
    Invoke-Control MapUndo
    Invoke-DankaUI wait-for InputBox --root MapShapeWidth -p Value --value $width -t 3000 | Out-Null
    Invoke-Control MapRedo
    Invoke-DankaUI wait-for InputBox --root MapShapeWidth -p Value --value ($width + 1) -t 3000 | Out-Null
    Invoke-Control MapLinkSelected
    Wait-AutoSave
    Invoke-Control MapNeedsReview
    Invoke-Control MapVerify
    Invoke-DankaUI wait-for MapNeedsReview -p IsEnabled --value False -t 12000 | Out-Null
    Publish-Map
    Invoke-Control BurialSurface2
    Wait-Control 'BurialSpacesGrid-Sort-区画番号'
    Test-UiPage 'comparison' @($shape,'MapFit','BurialSearch','MapSections3','ComparisonLayout')
    Invoke-Control ComparisonLayout
    Test-UiPage 'comparison-alternate' @('BurialSpacesGrid-Sort-区画番号','MapFit','MapSections3','ComparisonLayout')
    Invoke-Control ComparisonLayout
    Invoke-Control MapSections3
    Wait-Enabled MapPreviewGuide
    Test-UiPage 'guide' @('MapPlaceEntrance','MapPlaceArrow','MapPreviewGuide')
    Invoke-Control BurialSurface0
    Wait-Enabled BurialCode
    if ((Get-Field BurialCode) -cne 'A-01') { throw 'Map selection was lost.' }
    Test-BurialHistory
}

function Test-Admin {
    Invoke-Control NavAdmin
    Invoke-Control AdminPages3
    Wait-Enabled AuditActor
    $row = Find-Control '^AuditEventsGrid-\d+$'
    Test-UiPage 'audit-list' @('AuditEntity','AuditActor',$row) @('AuditAction','AuditTime','AuditEventsGrid-Sort-理由','AuditEventsGrid-Sort-連番')
    Invoke-Control $row
    Wait-Enabled AuditTechnical
    Test-UiPage 'audit' @('AuditEntity','AuditActor','AuditFrom','AuditTo','ResetAuditFilters','ApplyAuditFilters') @('AuditChangesJson')
    Invoke-DankaUI invoke AuditTechnical --action expand | Out-Null
    Wait-Control AuditChangesJson
    Invoke-Control ClosePane
    Select-Option AuditActor 1
    Invoke-Control ApplyAuditFilters
    Wait-Enabled ResetAuditFilters
    Invoke-Control ResetAuditFilters
    Invoke-Control AdminPages1
    foreach ($kind in 'District','HouseholdCategory') {
        $labels = if ($kind -eq 'District') { '東地区','西地区' } else { '檀家','信徒' }
        if ($kind -eq 'HouseholdCategory') { Invoke-Control LookupKind1 }
        foreach ($label in $labels) {
            Invoke-Control "New$kind"
            Wait-Enabled DirectoryLookupLabel
            Set-Field DirectoryLookupLabel $label
            Test-UiPage "$kind-$label" @('DirectoryLookupInactive','Save') @('DirectoryLookupCode','DirectoryLookupSortOrder')
            Invoke-Control Save
            Wait-Closed Save
        }
        $second = Get-UiControls | Where-Object { $_.automationId -like 'EditLookup-*' -and $_.name -ceq $labels[1] }
        if (!$second) { throw "Missing newly added $kind." }
        $up = $second.automationId -replace '^EditLookup-', 'MoveLookupUp-'
        Invoke-Control $up
        Invoke-DankaUI wait-for $up -p IsEnabled --value False -t 12000 | Out-Null
        Wait-Enabled ($up -replace '^MoveLookupUp-', 'MoveLookupDown-')
        Wait-Control DirectoryLookupsGrid
        Test-UiPage ($kind.ToLowerInvariant()) @($up,"New$kind")
    }
    Invoke-Control AdminPages2
    Invoke-Control NewAppUser
    Wait-Enabled AppUserLogin
    Set-Field AppUserLogin reader
    Set-Field AppUserDisplayName '試用閲覧者'
    Test-UiPage 'user' @('AppUserRole','AppUserPassword','Save')
    Set-Field AppUserPassword $password
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    Invoke-Control NewAppUser
    Wait-Enabled AppUserLogin
    Set-Field AppUserLogin editor
    Set-Field AppUserDisplayName '試用入力担当'
    Select-Option AppUserRole 1
    Set-Field AppUserPassword $password
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Wait-Closed Save
    Invoke-Control Lock
    Wait-Enabled Password
    Test-UiPage 'locked' @('LoginName','Password') @('NavRoster','AppUserLogin','AuditActor','Lock')
    Set-Field LoginName editor
    Set-Field Password $password
    Invoke-Control HubPrimary
    Wait-Enabled RosterSearch
    Test-OwnPassword editor NewHousehold
    Invoke-Control NavMemorial
    Invoke-Control MemorialSections3
    Wait-Enabled JodoRuleItems
    Invoke-Control MemorialSections2
    Wait-Enabled TableNew
    Invoke-Control Lock
    Wait-Enabled Password
    Set-Field LoginName reader
    Set-Field Password $password
    Invoke-Control HubPrimary
    Wait-Enabled RosterSearch
    Test-OwnPassword reader NavRoster
    Set-Field RosterSearch '架空山田家'
    Invoke-DankaUI wait-for HouseholdsGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control (Find-Control '^HouseholdsGrid-[0-9a-f]{32}$')
    Wait-Control HouseholdName
    Test-UiPage 'viewer' @('HouseholdName','NavMemorial','NavBurial') @('OpenCsvImport','NewHousehold','NavTables','NavAdmin','NavProtection','Save','AddFamily')
    if ((Get-UiControls | Where-Object automationId -eq 'HouseholdName').isEnabled) { throw 'Viewing must be read only.' }
    Invoke-Control OpenFamilyTree
    Wait-Control FamilyTreeCanvas
    Invoke-Control (Find-Control '^FamilyMember_')
    Wait-Control TreeOpenPerson
    Test-UiPage 'viewer-tree' @('TreeOpenPerson') @('TreeAddParent','TreeAddSpouse','TreeAddChild','TreeSuggest','TreePdf')
    Invoke-Control NavMemorial
    Wait-Control DeceasedSearch
    Invoke-Control (Find-Control '^DeceasedGrid-[0-9a-f]{32}$')
    Wait-Control DeathDate
    Test-UiPage 'viewer-register' @('DeathDate','SecularName') @('NewDeceased','Save','DeceasedTrashAction','DeceasedRelated')
    Invoke-Control MemorialSections2
    Wait-Closed DeathDate
    Test-UiPage 'viewer-tables' @('MemorialSections0') @('TableNew','TablePrint','TablePreview','TableSavePdf')
    Invoke-Control NavBurial
    Wait-Enabled BurialSearch
    Set-Field BurialSearch 'C-03'
    Invoke-DankaUI wait-for BurialSpacesGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control NavRoster
    Wait-Control TreeOpenPerson
    Invoke-Control NavBurial
    Invoke-DankaUI wait-for BurialSpacesGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    if ((Get-Field BurialSearch) -cne 'C-03') { throw 'The plot search was lost on return.' }
    Set-Field BurialSearch ''
    Wait-Control BurialSurface0
    Invoke-Control $script:activeBurialRow
    Wait-Control BurialCode
    Wait-Enabled BurialSurface1
    Test-UiPage 'viewer-burial' @('BurialCode','BurialSurface1') @('NewBurialRight','NewInterment','BurialNewSpace','Save')
    if ((Get-UiControls).automationId -match '^(Actions(Right|Interment)|SplitInterment|Rebury|SucceedRight|RelinquishRight)-') {
        throw 'Burial editing actions exposed to viewer.'
    }
}

if (!$ExerciseDemo) {
    if ((Get-Process -Id $AppPid).ProcessName -ne 'Danka.NET.UI.WinUI') { throw 'Expected the Danka.NET process.' }
    Test-UiPage 'current' @()
    return
}

$run = Join-Path $root ('artifacts/fleet-mvp/ui/' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($run)
$workspace = Join-Path $run 'demo'
[void][IO.Directory]::CreateDirectory($workspace)
$password = [guid]::NewGuid().ToString('N')
$prefs = $original = $null
Write-Host $run
try {
    Start-Demo
    Test-UiPage 'start' @('HubCreate','HubRestore','HubPrimary','UserGuide') -NoScreenshot:([bool]$original)
    Invoke-Control HubCreate
    Wait-Control TempleName
    if ((Get-Field LoginName) -cne 'admin') { throw 'Missing suggested administrator login name.' }
    Set-Field TempleName '架空光明寺'
    Invoke-DankaUI invoke Demo --action toggle-on | Out-Null
    Set-Field AdministratorName '検証管理者'
    Test-UiPage 'create' @('WorkspaceDirectory','ChooseDirectory','Demo','PasswordConfirmation','HubPrimary')
    Set-Field WorkspaceDirectory $workspace
    Set-Credentials
    Invoke-Control HubPrimary
    Wait-Control RecoveryCodeValue
    Test-UiPage 'confirm-code' @('PrimaryButton','CloseButton') -NoScreenshot
    $recovery = Get-Field RecoveryCodeValue
    if (!$recovery) { throw 'No recovery code.' }
    Invoke-Control CloseButton
    Wait-Closed RecoveryCodeValue
    Invoke-Control HubPrimary
    Wait-Control RecoveryCodeValue
    if ((Get-Field RecoveryCodeValue) -cne $recovery) { throw 'Recovery code changed before acknowledgement.' }
    Invoke-Control PrimaryButton
    Open-Demo
    . "$PSScriptRoot/Test-Import.ps1"
    Test-Roster
    Test-Memorial
    Test-Burial
    . "$PSScriptRoot/Test-Registration.ps1"
    . "$PSScriptRoot/Test-MapEditing.ps1"
    Test-MapEditing
    . "$PSScriptRoot/Test-LivingName.ps1"
    Test-LivingName
    Test-Registration
    . "$PSScriptRoot/Test-FamilyTree.ps1"
    Test-FamilyTree
    Invoke-Control BackupStatus
    Wait-Enabled MoreMaintenance
    Invoke-DankaUI invoke MoreMaintenance --action expand | Out-Null
    Wait-Enabled CheckRecovery
    Test-UiPage 'protection' @('CreateBackup','OpenPortableExport','AutomaticBackupSettings','CheckRecovery','InspectIntegrity')
    Test-RecoveryAndLock
    $backup = Join-Path $run 'manual.dankabackup'
    Invoke-Control CreateBackup
    Save-OutputFile $backup
    Close-OutputDialog 'backup'
    Wait-Enabled CreateBackup
    if (!(Test-Path -LiteralPath $backup)) { throw 'No encrypted backup.' }
    Test-UiPage 'backup-history' @('CreateBackup',(Find-Control '^MaintenanceRunsGrid-[0-9a-f]'))
    $portable = Join-Path $run 'portable.dankaexport'
    Invoke-Control OpenPortableExport
    Wait-Control PortableRecoveryCode
    Test-UiPage 'portable-export' @('PortableRecoveryCode','ExportPortable')
    Set-Field PortableRecoveryCode $recovery
    Invoke-Control ExportPortable
    Save-OutputFile $portable
    Invoke-Control PrimaryButton
    Close-OutputDialog 'portable'
    Wait-Enabled CreateBackup
    if (!(Test-Path -LiteralPath $portable)) { throw 'No portable export.' }
    Test-UiPage 'history' @('CreateBackup',(Find-Control '^MaintenanceRunsGrid-[0-9a-f]'))
    Test-Admin
    Close-Demo
    $saved = Get-Content -LiteralPath $prefs -Raw | ConvertFrom-Json
    if ($saved.LastWorkspaceDirectory -ne $workspace -or !$saved.Placement) {
        throw 'The demo did not persist its workspace and window placement.'
    }
    Start-Demo
    Wait-Control HubOther
    Invoke-Control HubPrimary
    Open-Demo
    Test-HouseholdColumns -Customized
    Set-Field RosterSearch '架空山田家'
    Invoke-DankaUI wait-for HouseholdsGrid-Count -p Name --value '1 件' -t 12000 | Out-Null
    Invoke-Control (Find-Control '^HouseholdsGrid-[0-9a-f]{32}$')
    Wait-Enabled OpenFamilyTree
    Test-SavedHousehold
    Test-UiPage 'reopened' @('HouseholdName','OpenFamilyTree')
    Test-SavedTree 'original'
    Invoke-Control NavMemorial
    Invoke-Control MemorialSections3
    Invoke-DankaUI wait-for Anniversary25 --value On -t 12000 | Out-Null
    Invoke-DankaUI wait-for ObonMonth --value '7' -t 12000 | Out-Null
    Test-UiPage 'reopened-rule' @('Anniversary25','ObonDate1')
    Close-Demo
    Restore-Demo $backup 'backup'
    Restore-Demo $portable 'portable'
} finally {
    $recovery = $password = $null
    if ($owned -and !$owned.HasExited) {
        [void]$owned.CloseMainWindow()
        $closing = [Diagnostics.Stopwatch]::StartNew()
        while (!$owned.WaitForExit(250) -and $closing.Elapsed.TotalSeconds -lt 12) {
            try { $controls = @(Get-UiControls) }
            catch { if (!$owned.HasExited) { Write-Warning $_ }; break }
            if ('ShowOutputFolder' -in $controls.automationId) {
                Invoke-Control CloseButton
                Wait-Closed ShowOutputFolder
                [void]$owned.CloseMainWindow()
                continue
            }
            $discard = $controls | Where-Object { $_.automationId -in 'SecondaryButton','PrimaryButton' -and $_.name -in '破棄','変更を破棄する' }
            if ($discard) {
                Invoke-Control $discard.automationId
                break
            }
            if ('RecoveryCodeValue' -in $controls.automationId) {
                Invoke-Control PrimaryButton
                break
            }
        }
        if (!$owned.WaitForExit(12000)) { Write-Warning "The demo process $AppPid is still open." }
    }
    if ($prefs -and $owned -and $owned.HasExited -and (Test-Path -LiteralPath $prefs)) {
        $last = (Get-Content -LiteralPath $prefs -Raw | ConvertFrom-Json).LastWorkspaceDirectory
        if ($last -in $workspace,(Join-Path $run 'backup'),(Join-Path $run 'portable')) {
            if ($original) { [IO.File]::WriteAllText($prefs, $original) }
            else { Remove-Item -LiteralPath $prefs }
        }
    }
    $results | ConvertTo-Json -AsArray | Set-Content -LiteralPath (Join-Path $run 'results.json')
}
$run
