#Requires -Version 5.1
# Builds the panel, runs every test and creates the installer in artifacts/installer.
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string] $Version,

    # Repository with the published releases. The latest one is the base for the delta package.
    [string] $Repository
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'artifacts\app'
$installer = Join-Path $root 'artifacts\installer'

# Must differ from the data folder (%LocalAppData%\BlueBetter): uninstalling deletes the package folder.
$packageId = 'BlueBetter.Desktop'

function Invoke-Step([string] $name, [scriptblock] $step) {
    Write-Host "== $name"
    $global:LASTEXITCODE = 0
    & $step
    if ($LASTEXITCODE -ne 0) { throw "$name failed with exit code $LASTEXITCODE" }
}

foreach ($folder in $app, $installer) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
}

Push-Location $root
try {
    Push-Location ui
    try {
        Invoke-Step 'Panel dependencies' { npm ci --no-audit --no-fund }
        Invoke-Step 'Panel build' { npm run build }
        Invoke-Step 'Panel tests' { npm test }
    }
    finally { Pop-Location }

    Invoke-Step 'Core tests' { dotnet test tests/BlueBetter.Core.Tests --configuration Release --nologo }
    Invoke-Step 'Publish' {
        dotnet publish src/BlueBetter.Tray --configuration Release --runtime win-x64 --self-contained `
            --output $app --nologo "-p:Version=$Version" '-p:DebugType=embedded' '-p:ContinuousIntegrationBuild=true'
    }
    Invoke-Step 'Restore tools' { dotnet tool restore }
    if ($Repository) {
        Invoke-Step 'Previous release' { dotnet vpk download github --repoUrl $Repository --outputDir $installer }
    }
    Invoke-Step 'Installer' {
        dotnet vpk pack --packId $packageId --packVersion $Version --packDir $app --mainExe BlueBetter.exe `
            --packTitle 'BlueBetter' --packAuthors 'Davi Borges' --icon assets/bluebetter.ico --runtime win-x64 --framework webview2 `
            --shortcuts StartMenuRoot --outputDir $installer
    }
}
finally { Pop-Location }

# Each release describes only itself; the app puts the history together from the published releases.
$feed = Join-Path $installer 'releases.win.json'
$assets = @((Get-Content $feed -Raw | ConvertFrom-Json).Assets | Where-Object { $_.Version -eq $Version })
if ($assets.Count -eq 0) { throw "releases.win.json does not list $Version" }
[IO.File]::WriteAllText($feed, (ConvertTo-Json @{ Assets = $assets } -Depth 5))
Get-ChildItem $installer -Filter *.nupkg | Where-Object { $_.Name -notin $assets.FileName } | Remove-Item

Get-ChildItem $installer | Select-Object Name, @{ Name = 'MB'; Expression = { [math]::Round($_.Length / 1MB, 1) } }
