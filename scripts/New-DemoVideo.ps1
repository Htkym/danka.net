param([string]$CaptureDirectory)
if ($PSVersionTable.PSVersion -lt [version]'7.4') { throw 'Use PowerShell 7.4 or later (pwsh) to create the demo video.' }

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = '0.2.0-alpha.1'
$root = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $root 'artifacts/fleet-mvp'
$video = Join-Path $artifacts "video/$version"
$frames = Join-Path $video ([guid]::NewGuid().ToString('N'))
$movie = Join-Path $video "Danka.NET-$version-Demo.mp4"
Get-Command ffmpeg,ffprobe -CommandType Application | Out-Null
if (!$CaptureDirectory) {
    $previousVersion = $env:Version
    try {
        $env:Version = $version
        $CaptureDirectory = & "$PSScriptRoot/Test-Ui.ps1" -ExerciseDemo | Select-Object -Last 1
    }
    finally { $env:Version = $previousVersion }
}
$source = (Get-Item -LiteralPath $CaptureDirectory).FullName
if ((Split-Path $source) -ne (Join-Path $artifacts 'ui') -or (Split-Path $source -Leaf) -notmatch '^[0-9a-f]{32}$') {
    throw 'Only use an isolated Test-Ui.ps1 demo.'
}
$results = Get-Content -LiteralPath "$source/results.json" -Raw | ConvertFrom-Json
foreach ($required in 'family-linked','backup-history','reopen-original','reopen-backup','reopen-portable') {
    if ($required -notin $results.Page) { throw "Incomplete demo capture. Missing $required." }
}
[void][IO.Directory]::CreateDirectory($frames)

$scenes = [Collections.Generic.List[object]]::new()
function Add-Scene([string]$Page, [string]$Caption, [string[]]$Focus = @()) {
    $scenes.Add([pscustomobject]@{ Chapter = $chapter; Page = $Page; Caption = $Caption; Focus = $Focus })
}

$chapter = '01　名簿の登録'
Add-Scene roster '「世帯を追加」から、鈴木家の登録を始めます。' NewHousehold
Add-Scene suzuki-household '世帯名を入力して、読みを確かめます。' HouseholdName,HouseholdReading
Add-Scene suzuki-head '代表者の氏名の右に、生前戒名・法名を入れます。' InitialMember0Name,InitialMember0LivingName
Add-Scene suzuki-member '家族の行を加えて、続柄を「夫」とします。' InitialMember1Name,InitialMember1Relation
Add-Scene suzuki-member '「保存」を一度押せば、世帯と家族を登録できます。' Save
Add-Scene suzuki-saved '世帯を開くと、家族の名前と戒名を確認できます。' 'Detail*Member*'

$chapter = '02　家系図をつなぐ・印刷する'
Add-Scene yamada-household '今度は山田家です。「家系図を開く」を押します。' OpenFamilyTree
Add-Scene family-tree '代表者の花子さんから、お父さんをつなぎます。' TreeAddParent
Add-Scene family-connect '過去帳の太郎さん。俗名と戒名を確かめて選びます。' 'TreeCandidate_*'
Add-Scene family-linked '夫と子どももつなぐと、三世代が自動で並びます。' 'FamilyMember_*'
Add-Scene family-linked 'この図を紙で渡すには「家系図PDF」を押します。' TreePdf
Add-Scene family-print '「檀家お渡し用」には、寺務用の備考が入りません。' TreeHandout
Add-Scene family-handout.pdf '印刷前に、載せる方と親子の向きを確かめます。'

$chapter = '03　過去帳と忌日表'
Add-Scene register '過去帳も、左に俗名、右に戒名・法名が並びます。' SecularName,DharmaName
Add-Scene day-schedule '没年月日を確かめて、忌日表を作ります。' DaySchedulePdf
Add-Scene schedule.pdf 'お名前と法要の日付を見てから、ご遺族に渡します。'
Add-Scene vertical-export '過去帳は縦書きでも保存できます。' ExportVerticalRegister
Add-Scene vertical.pdf '縦書きでは、戒名・法名の左に俗名が並びます。'

$chapter = '04　今年の年忌を調べる'
Add-Scene rule 'お寺の数え方を確かめ、年忌の規則を確定します。' ChangeReason,Save
Add-Scene year '規則と調べたい年を選び、候補を計算します。' CandidateRule,CandidateYear,CalculateCandidates
Add-Scene candidates '日付が不確かな方は、原本と照合します。' 'CandidateStatus*'
Add-Scene memorial.pdf '一覧では、俗名と戒名を見比べられます。'
Add-Scene mail-merge '案内を送るときは、宛名の差し込み用に保存できます。' ExportMailMergeCsv
Add-Scene postcard.pdf '印刷する前に、宛名と住所を読み合わせます。'

$chapter = '05　墓所と来訪者案内図'
Add-Scene create-Interment '納骨を記録するときも、俗名と戒名を見比べられます。' IntermentDeceasedClear,IntermentDate
Add-Scene comparison '台帳と区画図を並べ、墓所の位置を確かめます。' 'MapShape_*'
Add-Scene map-grid-guide '案内に載せたい範囲を選びます。' MapGuideArea0,MapGuideArea1
Add-Scene visitor-preview '目的の墓所を確認して、保存先を選びます。' PrimaryButton
Add-Scene visitor-guide.pdf '来訪者には、この案内図を一枚お渡しできます。'

$chapter = '06　控え（バックアップ）と履歴'
Add-Scene protection '作業が終わったら、台帳の控えを取ります。' CreateBackup
Add-Scene backup-history '実行履歴で、バックアップの日時と「成功」を確かめます。' 'MaintenanceRunsGrid-[0-9a-f]*'
Add-Scene automatic '自動で控えを取る間隔も決められます。' AutomaticBackupIntervalMinutes
Add-Scene audit-list '管理者は、誰が何を変更したかを確かめられます。' AuditEntity,AuditActor,AuditAction

$chapter = '07　再起動後の確認'
Add-Scene reopened 'アプリを開き直し、山田家を検索しました。' RosterSearch
Add-Scene reopened '世帯の詳細から、もう一度家系図を開きます。' OpenFamilyTree
Add-Scene reopen-original '太郎さんの俗名と戒名も、親子の線も残っています。' 'FamilyMember_*'
Add-Scene reopen-original '次に開いたときも、家族のつながりをたどれます。' 'TreeGo_*'

function Export-DemoPdfPage([string]$Path, [string]$Destination) {
    & powershell.exe -NoProfile -NonInteractive -Command {
        param($Source, $OutputPath)
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $extensions = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
        function Wait-Result($Operation, [type]$Result) {
            $method = $extensions | Where-Object { $_.IsGenericMethod -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' }
            $method.MakeGenericMethod($Result).Invoke($null, @($Operation)).GetAwaiter().GetResult()
        }
        $file = Wait-Result ([Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]::GetFileFromPathAsync($Source)) ([Windows.Storage.StorageFile])
        $pdf = Wait-Result ([Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType=WindowsRuntime]::LoadFromFileAsync($file)) ([Windows.Data.Pdf.PdfDocument])
        $page = $pdf.GetPage(0)
        $memory = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime]::new()
        $options = [Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType=WindowsRuntime]::new()
        $options.DestinationWidth = 1920
        $action = $extensions | Where-Object { !$_.IsGenericMethod -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' }
        $action.Invoke($null, @($page.RenderToStreamAsync($memory, $options))).GetAwaiter().GetResult() | Out-Null
        $memory.Seek(0)
        $fileStream = [IO.File]::Create($OutputPath)
        try { [IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($memory).CopyTo($fileStream) }
        finally { $fileStream.Dispose(); $memory.Dispose(); $page.Dispose() }
    } -Args $Path,$Destination
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $Destination)) { throw "Cannot render $(Split-Path $Path -Leaf)." }
}

Add-Type -AssemblyName System.Drawing
function New-Ink([string]$Hex) { [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($Hex)) }
function New-Font([int]$Size, [Drawing.FontStyle]$Style = 'Bold') {
    [Drawing.Font]::new('Yu Gothic UI', $Size, $Style, 'Pixel')
}

$logo = [Drawing.Image]::FromFile((Join-Path $root 'src/Danka.NET.UI.WinUI/Assets/Square150x150Logo.png'))

$reference = [Drawing.Image]::FromFile("$source/roster.png")
$size = $reference.Size
$reference.Dispose()
$brand = New-Font 29
$chapterFont = New-Font 22
$bodyFont = New-Font 31
$smallFont = New-Font 20 Regular
$violet = New-Ink '#503C71'
$ink = New-Ink '#251F2C'
$gray = New-Ink '#635E6B'
$muted = New-Ink '#E8E2ED'
$gold = [Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml('#FFD277'), 4)
$shadow = [Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml('#523426'), 7)

function Show-Focus($Scene, $Image, [double]$Scale, [double]$X, [double]$Y) {
    $controls = Get-Content -Raw -LiteralPath "$source/$($Scene.Page).bounds.json" | ConvertFrom-Json
    $close = $controls | Where-Object { $_.automationId -eq 'Close' -and $_.width -gt 0 } | Select-Object -First 1
    if (!$close) { throw "Missing main window for $($Scene.Page)" }
    $targets = foreach ($match in $Scene.Focus) {
        $found = @($controls | Where-Object { $_.automationId -like $match -and $_.width -gt 0 -and $_.height -gt 0 })
        if (!$found) { throw "Missing $match in $($Scene.Page)." }
        $found
    }
    $x0 = $close.x + $close.width - $Image.Width
    $y0 = $close.y
    $x1 = ($targets.x | Measure-Object -Minimum).Minimum - $x0
    $y1 = ($targets.y | Measure-Object -Minimum).Minimum - $y0
    $x2 = ($targets | ForEach-Object { $_.x + $_.width } | Measure-Object -Maximum).Maximum - $x0
    $y2 = ($targets | ForEach-Object { $_.y + $_.height } | Measure-Object -Maximum).Maximum - $y0
    $left = [Math]::Max(5, [int]($X + $Scale * $x1 - 7))
    $top = [Math]::Max(5, [int]($Y + $Scale * $y1 - 7))
    $right = [Math]::Min(1915, [int]($X + $Scale * $x2 + 7))
    $bottom = [Math]::Min(955, [int]($Y + $Scale * $y2 + 7))
    if ($right - $left -lt 18 -or $bottom - $top -lt 18) { throw "Focus outside $($Scene.Page)." }
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    try {
        $path.AddArc($left, $top, 16, 16, 180, 90)
        $path.AddArc($right - 16, $top, 16, 16, 270, 90)
        $path.AddArc($right - 16, $bottom - 16, 16, 16, 0, 90)
        $path.AddArc($left, $bottom - 16, 16, 16, 90, 90)
        $path.CloseFigure()
        $g.DrawPath($shadow, $path)
        $g.DrawPath($gold, $path)
    }
    finally { $path.Dispose() }
}

function Write-DemoFrame($Scene, [int]$Index) {
    $paper = $Scene.Page.EndsWith('.pdf')
    $path = "$source/$($Scene.Page).png"
    if ($paper) {
        $path = Join-Path $frames "$Index.png"
        Export-DemoPdfPage (Join-Path $source $Scene.Page) $path
    }
    $image = [Drawing.Image]::FromFile($path)
    if (!$paper -and $image.Size -ne $size) {
        $heading = $image.Height - $size.Height
        if ($image.Width -lt $size.Width -or $heading -lt 16 -or $heading -gt 48) {
            $image.Dispose()
            throw "Unexpected demo window dimensions in $($Scene.Page)."
        }
        $window = $image.Clone([Drawing.Rectangle]::new(0, $heading, $size.Width, $size.Height), $image.PixelFormat)
        $image.Dispose()
        $image = $window
    }
    $frame = [Drawing.Bitmap]::new(1920, 1080)
    $g = [Drawing.Graphics]::FromImage($frame)
    try {
        $g.Clear([Drawing.ColorTranslator]::FromHtml('#211F26'))
        $g.InterpolationMode = 'HighQualityBicubic'
        $g.SmoothingMode = 'AntiAlias'
        $g.TextRenderingHint = 'AntiAliasGridFit'
        $crop = if ($paper) { 0 } else {
            $bar = Get-Content -Raw -LiteralPath "$source/$($Scene.Page).bounds.json" | ConvertFrom-Json |
                Where-Object { $_.automationId -eq 'Minimize' -and $_.height -gt 0 } | Select-Object -First 1
            if (!$bar) { throw "The title bar was not found in $($Scene.Page)." }
            [int]($bar.height * 1.5)
        }
        $height = switch ($Scene.Page) {
            'vertical.pdf' { [int]($image.Width * 0.66) }
            'schedule.pdf' { [int]($image.Width * 0.68) }
            'memorial.pdf' { [int]($image.Width * 0.5) }
            default { $image.Height - $crop }
        }
        $width = $image.Width
        if ($Scene.Page -eq 'backup-history') {
            $grid = Get-Content -Raw -LiteralPath "$source/backup-history.bounds.json" | ConvertFrom-Json
            $close = $grid | Where-Object { $_.automationId -eq 'Close' -and $_.width -gt 0 } | Select-Object -First 1
            $limit = $grid | Where-Object automationId -eq 'MaintenanceRunsGrid-Sort-エラー'
            if (!$close -or !$limit -or !$limit.width) { throw 'Cannot exclude the output path from the history view.' }
            $width = $limit.x - ($close.x + $close.width - $image.Width) - 7
            $height = [Math]::Min($height, [int]($width / 2))
        }
        $scale = [Math]::Min(1920 / $width, $(if ($paper) { 924 } else { 960 }) / $height)
        $x = (1920 - $width * $scale) / 2
        $y = (960 - $height * $scale) / 2
        $dest = [Drawing.Rectangle]::new($x, $y, $width * $scale, $height * $scale)
        $g.DrawImage($image, $dest, 0, $crop, $width, $height, [Drawing.GraphicsUnit]::Pixel)
        if (!$paper -and $Scene.Focus.Count) { Show-Focus $Scene $image $scale $x ($y - $crop * $scale) }
        $g.FillRectangle([Drawing.Brushes]::White, 0, 960, 1920, 120)
        $g.DrawImage($logo, 28, 976, 84, 84)
        $g.DrawString('Danka.NET', $brand, $violet, 125, 978)
        $g.DrawString("v$version", $smallFont, $gray, 126, 1023)
        $g.FillRectangle($muted, 318, 981, 2, 74)
        $g.DrawString($Scene.Chapter, $chapterFont, $violet, 356, 973)
        if ($g.MeasureString($Scene.Caption, $bodyFont).Width -gt 1520) { throw "Caption too wide at $Index." }
        $g.DrawString($Scene.Caption, $bodyFont, $ink, 354, 1010)
        $g.DrawString('架空の台帳を使用', $smallFont, $gray, 1710, 975)
        $g.FillRectangle($muted, 0, 1074, 1920, 6)
        $frame.Save((Join-Path $frames ('scene-{0:d2}.png' -f $Index)), [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $g.Dispose(); $frame.Dispose(); $image.Dispose() }
}

$metadata = [Collections.Generic.List[string]]::new()
$metadata.Add(';FFMETADATA1')
$metadata.Add("title=Danka.NET v$version　主な使い方")
try {
    $at = 0
    foreach ($group in ($scenes | Group-Object Chapter)) {
        $start = $at * 4000
        Write-Host $group.Name
        foreach ($scene in $group.Group) {
            Write-DemoFrame $scene $at
            $at++
        }
        $metadata.Add("[CHAPTER]`nTIMEBASE=1/1000`nSTART=$start`nEND=$($at * 4000)`ntitle=$($group.Name)")
    }
}
finally {
    foreach ($item in $logo,$brand,$chapterFont,$bodyFont,$smallFont,$violet,$ink,$gray,$muted,$gold,$shadow) { $item.Dispose() }
}
$metaPath = Join-Path $frames 'chapters.txt'
$metadata | Set-Content -LiteralPath $metaPath -Encoding utf8NoBOM
$duration = $scenes.Count * 4
$filters = "[0:v]fps=30[app];color=c=0xED8859:s=1920x6:r=30[bar];[app][bar]overlay=x='-W+W*t/$duration':y=1074:shortest=1,format=yuv420p"
ffmpeg -nostdin -loglevel error -y -framerate 1/4 -i "$frames/scene-%02d.png" -f ffmetadata -i $metaPath -map_metadata 1 -map_chapters 1 -filter_complex $filters -an -c:v libx264 -crf 16 -threads 4 -preset medium -movflags +faststart $movie
$info = ffprobe -v error -count_frames -show_chapters -show_streams -show_format -of json $movie | ConvertFrom-Json
$track = $info.streams | Where-Object codec_type -eq video
if ($track.codec_name -ne 'h264' -or $track.width -ne 1920 -or $track.height -ne 1080 -or $track.pix_fmt -ne 'yuv420p' -or
    $track.r_frame_rate -ne '30/1' -or $track.nb_read_frames -ne $duration * 30 -or $info.chapters.Count -ne 7 -or
    [double]$info.format.duration -lt 140 -or [double]$info.format.duration -gt 165) { throw 'The demo failed media validation.' }
$movie
