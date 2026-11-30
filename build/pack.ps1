#Requires -Version 5.1
# Builds the panel, runs every test and creates the installer in artifacts/installer.
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string] $Version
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
    Invoke-Step 'Installer' {
        dotnet vpk pack --packId $packageId --packVersion $Version --packDir $app --mainExe BlueBetter.exe `
            --packTitle 'BlueBetter' --packAuthors 'Davi Borges' --icon assets/bluebetter.ico --runtime win-x64 --framework webview2 `
            --shortcuts StartMenuRoot --outputDir $installer
    }
}
finally { Pop-Location }

Get-ChildItem $installer | Select-Object Name, @{ Name = 'MB'; Expression = { [math]::Round($_.Length / 1MB, 1) } }
