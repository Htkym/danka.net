function Test-MapEditing {
    if (!$ExerciseDemo -or !$owned -or $owned.Id -ne $script:AppPid -or $owned.HasExited -or $workspace -ne (Join-Path $run 'demo')) {
        throw 'Use Test-Ui.ps1 -ExerciseDemo with its own demo process and workspace.'
    }

    function Set-MapTestNumber([string]$Id, [string]$Value) {
        Wait-Enabled $Id
        Invoke-DankaUI scroll-into-view $Id | Out-Null
        Invoke-DankaUI focus InputBox --root $Id | Out-Null
        Invoke-DankaUI wait-for InputBox --root $Id -p HasKeyboardFocus --value True -t 3000 | Out-Null
        Send-Keys 'ctrl+a'
        Invoke-DankaUI send-keys $Value --verbatim --via send-input | Out-Null
        Send-Keys 'enter'
        Invoke-DankaUI wait-for InputBox --root $Id -p Value --value $Value.Normalize([Text.NormalizationForm]::FormKC) -t 5000 | Out-Null
    }

    function Wait-MapTestCount([string]$Id, [int]$Count) {
        $label = if ($Id -eq 'MapUnlinked') { "◇ 区画未設定 $Count" } else { "⚠ 未確認 $Count" }
        Invoke-DankaUI wait-for $Id -p Name --value $label -t 30000 | Out-Null
    }

    function Test-TabletHall {
        Invoke-Control BurialMapNewSite
        Wait-Enabled BurialSiteName
        Set-Field BurialSiteName '蓮華位牌堂'
        Select-Option BurialSiteKind 3
        Invoke-Control Save
        Wait-Enabled MapMode1
        Invoke-Control MapMode1
        Wait-Enabled MapPaletteShelf
        Invoke-DankaUI drag MapPaletteShelf BurialMapWin2DCanvas | Out-Null
        Wait-Enabled MapUndo
        Wait-AutoSave
        Invoke-DankaUI click BurialMapWin2DCanvas --right | Out-Null
        Invoke-Control MapMenuLabel
        Wait-Enabled MapLabelEditor
        Set-Field MapLabelEditor '蓮華棚'
        Send-Keys enter
        Wait-Closed MapLabelEditor
        Invoke-DankaUI focus BurialMapWin2DCanvas | Out-Null
        Send-Keys f2
        Invoke-DankaUI wait-for MapLabelEditor --value '蓮華棚' -t 3000 | Out-Null
        Set-Field MapLabelEditor '蓮華棚 一段目'
        Test-UiPage 'map-label' @('MapLabelEditor','MapMode1')
        Send-Keys enter
        Wait-Closed MapLabelEditor
        Wait-AutoSave
        Invoke-DankaUI click BurialMapWin2DCanvas --right | Out-Null
        Invoke-Control MapMenuGrid
        Wait-Enabled MapGridRows
        Set-Field MapGridRows 2
        Set-Field MapGridColumns 2
        Invoke-DankaUI invoke MapGridLink --action toggle-on | Out-Null
        Wait-Enabled MapGridPrefix
        Set-Field MapGridPrefix '蓮-A-'
        Set-Field MapGridFirst 1
        Test-UiPage 'tablet-grid' @('MapGridRows','MapGridColumns','MapGridDirection','MapGridPlace')
        Invoke-Control MapGridPlace
        Invoke-Control PrimaryButton
        Wait-MapTestCount MapNeedsReview 4
        Wait-AutoSave
        Test-UiPage 'tablet-map' @('MapMode0','MapNeedsReview','MapUnlinked')
        Invoke-DankaUI focus BurialMapWin2DCanvas | Out-Null
        Send-Keys 'tab ctrl+c ctrl+v'
        Wait-MapTestCount MapUnlinked 1
        Invoke-Control MapUndo
        Wait-MapTestCount MapUnlinked 0
        Wait-AutoSave
        Invoke-Control BurialSurface0
        Invoke-DankaUI wait-for BurialSpacesGrid-Count -p Name --value '4 件' -t 12000 | Out-Null
        $slot = Find-Control '^BurialSpacesGrid-[0-9a-f-]{36}$'
        Invoke-Control $slot
        Invoke-Control EditTablet
        Wait-Enabled TabletInscription
        Wait-Control TabletHousehold
        Wait-Control TabletDeceased
        Set-Field TabletInscription '架空山田家先祖代々之霊位'
        Test-UiPage 'tablet' @('TabletNote','TabletInscription','Save')
        Invoke-Control Save
        Wait-Closed TabletInscription
        Invoke-Control ClosePane
        Wait-Closed BurialCode
        Invoke-Control $slot
        Invoke-Control EditTablet
        Invoke-DankaUI wait-for TabletInscription --value '架空山田家先祖代々之霊位' -t 12000 | Out-Null
        Invoke-Control ClosePane
        Wait-Closed TabletInscription
    }

    function Select-MapTestRange {
        Invoke-Control MapFit
        Invoke-Control MapRangeSelect
        Wait-Closed MapRangeSelect
        $tree = Invoke-DankaUI inspect -d 64 --json | ConvertFrom-Json -Depth 128
        $canvas = @(Get-UiElements $tree.windows.elements | Where-Object automationId -eq 'BurialMapWin2DCanvas')
        if ($canvas.Count -ne 1 -or $canvas[0].width -lt 150 -or $canvas[0].height -lt 150) { throw 'Missing map drawing surface.' }
        $bounds = $canvas[0]
        $left = $bounds.x ?? $bounds.left
        $top = $bounds.y ?? $bounds.top
        if ($null -eq $left -or $null -eq $top) { throw 'Map bounds unavailable.' }
        $points = foreach ($fraction in 0.36,0.64) {
            $x = [int]($left + $bounds.width * $fraction)
            $y = [int]($top + $bounds.height * $fraction)
            "$x,$y"
        }
        Invoke-DankaUI drag $points[0] $points[1] | Out-Null
        Wait-Enabled MapAlignLeft
        Test-UiPage 'map-range' @('MapAlignLeft','MapAlignRight','MapAlignTop','MapAlignBottom','MapAlignHorizontalSpacing','MapAlignVerticalSpacing')
        Invoke-Control MapAlignLeft
        Invoke-Control MapUndo
    }

    Wait-Enabled BurialCode
    if ((Get-Field BurialCode) -cne 'A-01') { throw 'Run map editing after Test-Burial.' }
    Invoke-Control ClosePane
    Wait-Closed BurialCode
    $previous = (Get-UiControls | Where-Object {
        $_.automationId -match '^BurialSpacesGrid-[0-9a-f-]{36}$' -and $_.name -eq 'A-01　選択中'
    } | Select-Object -First 1).automationId
    if (!$previous) { throw 'Expected the selected A-01 row.' }
    Invoke-Control BurialMapNewSite
    Wait-Enabled BurialSiteName
    Set-Field BurialSiteName '試験用格子墓地'
    Invoke-Control Save
    Wait-Enabled MapInspector
    Invoke-Control BurialSurface0
    Invoke-Control BurialNewSeries
    Wait-Enabled BurialSeriesPrefix
    Set-Field BurialSeriesPrefix '東-B-'
    Set-Field BurialSeriesDigits '３'
    Set-Field BurialSeriesCount '３００'
    Invoke-DankaUI invoke BurialSeriesConfirmed --action toggle-on | Out-Null
    Wait-Enabled BurialSeriesEvidence
    Invoke-DankaUI wait-for Save -p IsEnabled --value False -t 3000 | Out-Null
    Set-Field BurialSeriesEvidence '架空台帳で全区画の所在を確認'
    Select-Option BurialSeriesRestriction 0
    Test-UiPage 'map-series' @('BurialSeriesScope','BurialSeriesKind','BurialSeriesFirst','BurialSeriesEvidence','Save')
    Invoke-Control Save
    Invoke-Control PrimaryButton
    Invoke-DankaUI wait-for BurialSeriesCount --gone -t 30000 | Out-Null
    Invoke-Control BurialSurface1
    Open-MapDocument
    Set-Field MapName '架空格子図'
    Wait-AutoSave
    Invoke-Control MapLayoutOpen
    Wait-Enabled MapGridPlace
    if ((Get-Field MapGridPrefix) -cne '東-B-' -or (Get-Field MapGridDigits) -ne '3') { throw 'The registered series was lost.' }
    Set-Field MapGridRows '１５'
    Set-Field MapGridColumns '２０'
    Set-Field MapGridFirst 1
    Invoke-Control MapGridPlace
    Wait-MapTestCount MapNeedsReview 300
    Wait-MapTestCount MapUnlinked 0
    Wait-Enabled MapDuplicateSelection
    Invoke-DankaUI focus BurialMapWin2DCanvas | Out-Null
    Send-Keys 'ctrl+d'
    Wait-MapTestCount MapUnlinked 300
    Invoke-DankaUI focus BurialMapWin2DCanvas | Out-Null
    Send-Keys 'delete'
    Wait-MapTestCount MapUnlinked 0
    Wait-MapTestCount MapNeedsReview 300
    Select-MapTestRange

    $first = Find-Control '^MapShape_[0-9a-f]{32}$'
    Invoke-Control $first
    Set-MapTestNumber MapRotation '１２'
    Invoke-Control MapPolygonL
    Set-MapTestNumber MapVertexX 20
    Invoke-Control MapVertexAdd
    Invoke-Control MapVertexRemove
    Wait-Enabled MapVertexY
    Test-UiPage 'map-vertices' @('MapVertex','MapRectangle','MapVertexAdd','MapVertexRemove')
    Wait-AutoSave
    Invoke-Control MapMode1
    Invoke-Control MapSections4
    Invoke-Control MapLayoutTools1
    Invoke-Control MapFacilityPlace
    Wait-Closed MapFacilityPlace
    Invoke-DankaUI click BurialMapWin2DCanvas | Out-Null
    Set-MapTestNumber MapFacilityX 320
    Set-MapTestNumber MapFacilityY 410
    Wait-AutoSave
    Wait-Enabled MapPublish
    if ((Get-MapNumber MapFacilityX) -ne 320 -or (Get-MapNumber MapFacilityY) -ne 410) { throw 'Facility placement did not survive saving.' }
    Test-UiPage 'map-facilities' @('MapFacilitySelection','MapFacilityDelete')
    Invoke-Control MapMode0
    Invoke-Control MapSections0
    Invoke-Control $first
    Invoke-Control MapVertexToggle
    if ((Get-MapNumber MapRotation) -ne 12 -or (Get-MapNumber MapVertexX) -ne 20) { throw 'Contour did not survive saving.' }
    Invoke-Control MapSections1
    Test-Report ExportInternalMap 'internal-map'
    Invoke-Control MapSections2
    Invoke-Control MapImportInternal
    Save-OutputFile (Join-Path $run 'internal-map.pdf') -Existing
    Wait-Control MapPdfPageNumber
    if ((Get-Field MapPdfPageNumber) -ne '1') { throw 'Unexpected PDF underlay page.' }
    Invoke-Control PrimaryButton
    Wait-Enabled MapRemoveImage
    if ((Get-MapNumber MapScale) -le 0) { throw 'Invalid PDF placement.' }
    Test-UiPage 'map-underlay' @('MapLayers1','MapRemoveImage') @('MapSave')
    Wait-AutoSave
    Wait-Enabled MapPublish
    Invoke-Control MapSections0
    Invoke-Control MapSelectAll
    Wait-Enabled MapBatchVerify
    Test-UiPage 'map-grid' @('MapBatchVerify','MapBatchFlag','MapAlignLeft','MapDuplicateSelection','MapDeleteSelection')
    Invoke-Control MapBatchVerify
    Invoke-Control PrimaryButton
    Wait-MapTestCount MapNeedsReview 0
    Wait-MapTestCount MapUnlinked 0
    Publish-Map
    Invoke-Control MapSections0
    Invoke-Control (Find-Control '^MapShape_[0-9a-f]{32}$')
    Show-MapNumbers
    Wait-Control MapShapeX
    $x = Get-MapNumber MapShapeX
    $y = Get-MapNumber MapShapeY
    $w = Get-MapNumber MapShapeWidth
    $h = Get-MapNumber MapShapeHeight
    $aisle = if ($x -gt $w) { [int]($x - 4) } else { [int]($x + $w + 4) }
    $side = if ($y -gt $h) { -1 } else { 1 }
    $entry = [int]($y + $h / 2 + $side * $h)
    Invoke-Control MapSections3
    Invoke-Control MapGuideArea1
    Wait-Enabled MapPreviewGuide
    Test-UiPage 'map-grid-guide' @('MapGuideArea0','MapGuideArea1','MapPreviewGuide') @('MapSave')
    Invoke-DankaUI invoke MapGuideEntrance --action toggle-on | Out-Null
    Set-MapTestNumber MapEntranceX $aisle
    Set-MapTestNumber MapEntranceY $entry
    Invoke-DankaUI invoke MapGuideArrow --action toggle-on | Out-Null
    Set-MapTestNumber MapStartX $aisle
    Set-MapTestNumber MapStartY ($entry - $side * 10)
    Set-MapTestNumber MapEndX ([int]($x + $w / 2))
    Set-MapTestNumber MapEndY ([int]($y + $h / 2))
    Invoke-Control MapPreviewGuide
    Wait-Enabled PrimaryButton
    Test-UiPage 'visitor-preview' @('PrimaryButton','CloseButton')
    Invoke-Control PrimaryButton
    $visitor = Join-Path $run 'visitor-guide.pdf'
    Save-OutputFile $visitor
    Close-OutputDialog 'visitor-guide' -Document
    if ((Get-Item -LiteralPath $visitor).Length -lt 1000) { throw 'Missing visitor guide PDF.' }
    Invoke-Control BurialSurface0
    Wait-Enabled BurialCode
    Test-TabletHall
    Select-Option BurialSite 0
    Wait-Closed BurialCode
    Invoke-Control $previous
    Invoke-DankaUI wait-for BurialCode -p Value --value 'A-01' -t 12000 | Out-Null
}
