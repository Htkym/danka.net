#requires -Version 7.4
param(
    [string]$Compiler = 'ISCC.exe',
    [string]$SignTool
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Push-Location (Split-Path $PSScriptRoot)
try {
    $tags = @(git tag --points-at HEAD --list 'v[0-9]*')
    if ($tags.Count -ne 1) { throw 'Check out a single vMAJOR.MINOR.PATCH tag, optionally with a prerelease suffix.' }
    $version = [semver]::Parse($tags[0].Substring(1))
    if ("v$version" -cne $tags[0]) { throw "Not a canonical SemVer tag: $($tags[0])" }
    if (git status --porcelain -- src assets native scripts Directory.Build.props global.json LICENSE) {
        throw 'Build from a clean tagged checkout.'
    }

    if ([semver](dotnet --version) -lt [semver]'11.0.101') {
        throw 'Use .NET SDK 11.0.101 or later to bundle the serviced .NET 11 runtime.'
    }

    $ui = 'src/Danka.NET.UI.WinUI'
    $output = Join-Path $PWD "artifacts/fleet-mvp/installer/$version"
    $payload = Join-Path $output ([guid]::NewGuid().ToString('N'))
    dotnet publish "$ui/Danka.NET.UI.WinUI.csproj" -c Release -r win-x64 --self-contained true -o $payload `
        -p:Platform=x64 -p:WindowsPackageType=None -p:EnableMsixTooling=false -p:WindowsAppSDKSelfContained=true `
        -p:DebugType=None -p:DebugSymbols=false "-p:Version=$version" -m:1

    $assets = Get-Content -Raw "$ui/obj/project.assets.json" | ConvertFrom-Json -AsHashtable
    $deps = Get-Content -Raw "$payload/Danka.NET.UI.WinUI.deps.json" | ConvertFrom-Json -AsHashtable
    foreach ($id in $deps.libraries.Keys) {
        if ($deps.libraries[$id].type -notin 'package', 'runtimepack') { continue }
        $name = $id -replace '^runtimepack\.', ''
        foreach ($cache in $assets.packageFolders.Keys) {
            $package = Join-Path $cache $name
            if (!(Test-Path -LiteralPath $package)) { continue }
            foreach ($notice in Get-ChildItem -LiteralPath $package -File | Where-Object Name -Match '^(license|.*notice.*)(\.txt)?$') {
                Copy-Item -LiteralPath $notice.FullName -Destination "$payload/licenses/$($name.Replace('/', '-'))-$($notice.Name)"
            }
            break
        }
    }

    $name = "Danka.NET-$version-win-x64-setup"
    $numeric = "$($version.Major).$($version.Minor).$($version.Patch).0"
    Get-ChildItem -LiteralPath $payload -Filter '*.dll' -File | ForEach-Object {
        "$($_.Name)=$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)"
    } | Set-Content -LiteralPath "$payload/Danka.NET.binaries" -Encoding utf8BOM

    $signing = if ($SignTool) { '--define=SignRelease', "--signtool=danka=$SignTool" } else { @() }
    & $Compiler --quiet @signing "--define=AppSemVer=$version" "--define=NumericVersion=$numeric" "--define=Payload=$payload" `
        "--output-dir=$output" "--output-filename=$name" "$PSScriptRoot/windows/Danka.iss"
    $file = Get-Item -LiteralPath "$output/$name.exe"
    if ($SignTool -and (Get-AuthenticodeSignature -LiteralPath $file.FullName).Status -ne 'Valid') {
        throw 'The installer signature is invalid.'
    }
    $hash = Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256
    "$($hash.Hash.ToLowerInvariant())  $($file.Name)" | Set-Content -Encoding ascii -LiteralPath "$output/SHA256SUMS.txt"
    $file.FullName
}
finally {
    Pop-Location
}
