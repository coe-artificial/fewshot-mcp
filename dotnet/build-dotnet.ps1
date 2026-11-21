[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$PublishFolder = 'publish'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$publishPath = Join-Path $root $PublishFolder

Write-Host "Building FewShotMCP (.NET) in '$Configuration'..." -ForegroundColor Cyan

# Restore, build and publish the whole solution.
dotnet restore
dotnet build --no-restore -c $Configuration

# Publish each executable app (and its dependencies) into its own subfolder.
Write-Host "Publishing apps to '$publishPath'..." -ForegroundColor Cyan

if (Test-Path $publishPath) {
    Remove-Item $publishPath -Recurse -Force
}
New-Item -ItemType Directory -Path $publishPath | Out-Null

$appProjects = @(
    @{ Name = 'server';   Project = 'src/FewShot.Server/FewShot.Server.csproj' },
    @{ Name = 'manual';   Project = 'src/FewShot.Standalone/FewShot.Standalone.csproj' },
    @{ Name = 'dbcreate'; Project = 'src/FewShot.DbCreate/FewShot.DbCreate.csproj' }
)

foreach ($app in $appProjects) {
    $appPath = Join-Path $publishPath $app.Name
    New-Item -ItemType Directory -Path $appPath | Out-Null

    dotnet restore $app.Project
    dotnet publish $app.Project `
        --no-restore `
        -c $Configuration `
        -o $appPath

    Write-Host "  -> $appPath" -ForegroundColor DarkGray
}

# Remove debug symbols; they are not required to run the apps.
Remove-Item $publishPath\*.pdb -Recurse -Force -ErrorAction SilentlyContinue

Write-Host 'Done.' -ForegroundColor Green
Write-Host "Published artifacts: $publishPath" -ForegroundColor Yellow
