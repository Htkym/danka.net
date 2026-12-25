$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Push-Location $PSScriptRoot
try {
    dotnet tool restore
    Copy-Item ../src/Danka.NET.UI.WinUI/Assets/AppIcon.ico public/favicon.ico
    dotnet lithosharp build .

    $baseUrl = [uri](Get-Content -Raw lithosharp.json | ConvertFrom-Json).site.baseUrl
    $icon = '<link rel="icon" href="' + $baseUrl.AbsolutePath + 'favicon.ico">'
    foreach ($page in Get-ChildItem dist -Recurse -File -Filter *.html) {
        $html = [IO.File]::ReadAllText($page.FullName)
        if (!$html.Contains('</head>')) { throw "Missing HTML head in $page" }
        [IO.File]::WriteAllText($page.FullName, $html.Replace('</head>', $icon + '</head>'))
    }

    dotnet lithosharp verify-dist --output dist --base-url $baseUrl.AbsoluteUri
}
finally {
    Pop-Location
}
