# Danka.NET user guide

[Read the Japanese guide](https://htkym.github.io/danka.net/)

Edit the Japanese Markdown in `content/`. Use a stable, site-relative `route` in each file and relative links to the other Markdown files. LithoSharp rewrites them for the project site. Keep the source filenames ordered within each topic.

## Build and preview

Run from the repository root with the .NET 11 SDK selected by `global.json` and PowerShell 7.4 or later.

```powershell
pwsh -NoProfile -File ./site/Build.ps1
Set-Location site
dotnet lithosharp serve . --host 127.0.0.1 --port 5050
```

Open [the local guide](http://127.0.0.1:5050/danka.net/). The development server previews the Markdown and CSS. The build script also copies the Windows app icon to `dist/favicon.ico`, links it on every HTML page and verifies the finished site.

## Publication

[The guide workflow](../.github/workflows/guide.yml) validates changes on pull requests. Publishing a stable GitHub release builds the tagged revision and deploys only `site/dist` to the `github-pages` environment. Use a release tag such as `v0.1.0`. Branch pushes, draft releases and prereleases do not update the public guide.

The site is public even while this repository is private. Everything under `public/` is copied to the site. Use fictional records and check screenshots for names, paths, passwords and recovery codes. Never include a workspace, backup, export or diagnostic log.
