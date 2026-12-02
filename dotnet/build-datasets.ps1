<#
.SYNOPSIS
    Builds the FewShotMCP knowledge bases from the three source dataset projects.

.DESCRIPTION
    For each source dataset it produces both implementations' stores:

      * C# / .NET 10  -> SQLite FTS5 database  {language}.db   (via FewShot.DbCreate)
      * Python        -> LanceDB table         {language}_patterns (via dbcreate.py)

    The C# databases are written next to the published executables (publish\server,
    publish\manual, publish\dbcreate) so the C# server loads them from its running
    location by default (AppContext.BaseDirectory). The Python LanceDB tables are
    written to the Python project's default location (data\lancedb).

    Source -> language mapping:
      dotnet-dataset\dotnet10_dataset.jsonl      -> dotnet
      python-dataset\python314_dataset.jsonl     -> python
      typescript-dataset angular22_dataset.jsonl -> typescript

.PARAMETER Configuration
    .NET build/publish configuration. Default: Release.

.PARAMETER DatasetsRoot
    Folder that contains the dataset projects (dotnet-dataset, python-dataset,
    typescript-dataset). Defaults to the parent of the script folder.

.PARAMETER SkipBuild
    Skip the dotnet build (assumes the projects are already built).

.PARAMETER SkipPublish
    Skip dotnet publish (only rebuild/republish the databases).

.PARAMETER SkipPython
    Skip the Python/LanceDB dbcreate.

.EXAMPLE
    .\build-datasets.ps1
    Build everything in Release and publish the C# apps.

.EXAMPLE
    .\build-datasets.ps1 -SkipPublish
    Only (re)build the SQLite + LanceDB stores, without republishing.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$DatasetsRoot,
    [switch]$SkipBuild,
    [switch]$SkipPublish,
    [switch]$SkipPython
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ---------------------------------------------------------------------------
# Paths
# ---------------------------------------------------------------------------
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $scriptRoot) { $scriptRoot = Get-Location }
$scriptRoot = (Resolve-Path -Path $scriptRoot).Path

# The dataset projects live beside FewShotMCP (e.g. C:/Project-Git).
if (-not $DatasetsRoot) {
    $DatasetsRoot = Split-Path -Parent $scriptRoot
}
if (-not $DatasetsRoot) { $DatasetsRoot = $scriptRoot }
$DatasetsRoot = (Resolve-Path -Path $DatasetsRoot).Path

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source

if (-not $dotnet) {
    throw "'dotnet' not found on PATH. Run from a Developer Shell or add the .NET SDK to PATH."
}

$uv = (Get-Command uv -ErrorAction SilentlyContinue).Source
if (-not $uv) {
    throw "'uv' not found on PATH. Install it (pip install uv) or add it to PATH."
}

# ---------------------------------------------------------------------------
# Language / source mapping
# ---------------------------------------------------------------------------
$languages = @(
    [pscustomobject]@{ Language = 'dotnet';    Source = Join-Path $DatasetsRoot 'dotnet-dataset/dotnet10_dataset.jsonl' },
    [pscustomobject]@{ Language = 'python';    Source = Join-Path $DatasetsRoot 'python-dataset/python314_dataset.jsonl' },
    [pscustomobject]@{ Language = 'rust';      Source = Join-Path $DatasetsRoot 'rust-dataset/rust_dataset.jsonl' },
    [pscustomobject]@{ Language = 'typescript';Source = Join-Path $DatasetsRoot 'typescript-dataset/typescript_dataset.jsonl' }
)

$appProjects = @(
    @{ Name = 'server'; Project = Join-Path $scriptRoot 'src/FewShot.Server/FewShot.Server.csproj' },
    @{ Name = 'manual'; Project = Join-Path $scriptRoot 'src/FewShot.Standalone/FewShot.Standalone.csproj' },
    @{ Name = 'dbcreate'; Project = Join-Path $scriptRoot 'src/FewShot.DbCreate/FewShot.DbCreate.csproj' }
)

# Where the C# SQLite databases are built, then distributed to each published app.
$csharpDbFolder = Join-Path $scriptRoot 'data'
# The Python project lives in the sibling python/ folder.
$pythonProject = Join-Path $scriptRoot '..\python'
# Python's default LanceDB store location.
$pythonDbFolder = Join-Path $scriptRoot 'data/lancedb'
$publishPath = Join-Path $scriptRoot 'publish'

function Write-Step([string]$title) {
    Write-Host "" -ForegroundColor DarkGray
    Write-Host "==> $title" -ForegroundColor Cyan
}

function Invoke-CommandChecked([scriptblock]$block, [string]$description) {
    try {
        & $block
    }
    catch {
        throw "Failed $description : $_"
    }
}

# ---------------------------------------------------------------------------
# Pre-flight
# ---------------------------------------------------------------------------
Write-Step "Resolving locations"
Write-Host "  script folder : $scriptRoot" -ForegroundColor DarkGray
Write-Host "  datasets root : $DatasetsRoot" -ForegroundColor DarkGray
Write-Host "  C# DB folder  : $csharpDbFolder" -ForegroundColor DarkGray
Write-Host "  Python store  : $pythonDbFolder" -ForegroundColor DarkGray
Write-Host "  Python project: $pythonProject" -ForegroundColor DarkGray
Write-Host "  publish path  : $publishPath" -ForegroundColor DarkGray

foreach ($lang in $languages) {
    if (-not (Test-Path $lang.Source)) {
        throw "Source dataset not found: $($lang.Source)"
    }
}

# ---------------------------------------------------------------------------
# 1. Build
# ---------------------------------------------------------------------------
if (-not $SkipBuild) {
    Write-Step "Building the .NET solution ($Configuration)"
    Invoke-CommandChecked -block { dotnet build $scriptRoot -c $Configuration --nologo -v quiet } `
        -description "building the .NET solution"
}
else {
    Write-Host "Skipping build (-SkipBuild)." -ForegroundColor DarkGray
}

$dbCreateDll = Join-Path $scriptRoot "src/FewShot.DbCreate/bin/$Configuration/net10.0/FewShot.DbCreate.dll"
if (-not (Test-Path $dbCreateDll)) {
    throw "DbCreate binary not found at '$dbCreateDll'. Re-run without -SkipBuild."
}

# ---------------------------------------------------------------------------
# 2. C# dbcreate -> SQLite {language}.db
# ---------------------------------------------------------------------------
Write-Step "Creating C# SQLite databases ($csharpDbFolder)"
New-Item -ItemType Directory -Path $csharpDbFolder -Force | Out-Null

foreach ($lang in $languages) {
    $dbPath = Join-Path $csharpDbFolder ($lang.Language + '.db')
    $tableName = $lang.Language + '_patterns'
    Write-Host "  [$($lang.Language)] $($lang.Source)" -ForegroundColor DarkGray
    Invoke-CommandChecked -block { dotnet $dbCreateDll --input-file $lang.Source --db-path $dbPath --table-name $tableName } `
        -description "creating $($lang.Language) in $dbPath"
}

# ---------------------------------------------------------------------------
# 3. Publish the C# apps
# ---------------------------------------------------------------------------
if (-not $SkipPublish) {
    Write-Step "Publishing C# apps ($publishPath)"
    if (Test-Path $publishPath) { Remove-Item $publishPath -Recurse -Force }
    New-Item -ItemType Directory -Path $publishPath | Out-Null

    foreach ($app in $appProjects) {
        $appPath = Join-Path $publishPath $app.Name
        New-Item -ItemType Directory -Path $appPath | Out-Null
        Invoke-CommandChecked -block { dotnet publish $app.Project -c $Configuration --nologo -v quiet -o $appPath } `
            -description "publishing $($app.Name)"
    }

    # Drop debug symbols; they are not required to run the apps.
    Remove-Item $publishPath\*.pdb -Recurse -Force -ErrorAction SilentlyContinue

    # -----------------------------------------------------------------------
    # 4. Distribute the databases so each app loads them from its running
    #    location (AppContext.BaseDirectory).
    # -----------------------------------------------------------------------
    Write-Step "Copying databases next to each published app"
    foreach ($app in $appProjects) {
        $appPath = Join-Path $publishPath $app.Name
        foreach ($lang in $languages) {
            Copy-Item -Path (Join-Path $csharpDbFolder ($lang.Language + '.db')) -Destination $appPath -Force
        }
        Write-Host "  -> $appPath" -ForegroundColor DarkGray
    }
}
else {
    Write-Host "Skipping publish (-SkipPublish)." -ForegroundColor DarkGray
}

# ---------------------------------------------------------------------------
# 5. Python dbcreate -> LanceDB {language}_patterns (default location)
# ---------------------------------------------------------------------------
if (-not $SkipPython) {
    Write-Step "Creating Python LanceDB tables ($pythonDbFolder)"
    New-Item -ItemType Directory -Path $pythonDbFolder -Force | Out-Null

    foreach ($lang in $languages) {
        $tableName = $lang.Language + '_patterns'
        Write-Host "  [$($lang.Language)] $($lang.Source)" -ForegroundColor DarkGray
        $dbCreatePy = Join-Path $pythonProject 'dbcreate.py'
        Invoke-CommandChecked -block { uv run --directory $pythonProject python $dbCreatePy --input-file $lang.Source --db-path $pythonDbFolder --table-name $tableName } `
            -description "creating $($lang.Language) in LanceDB table $tableName"
    }
}
else {
    Write-Host "Skipping Python dbcreate (-SkipPython)." -ForegroundColor DarkGray
}

# ---------------------------------------------------------------------------
# 6. Verify
# ---------------------------------------------------------------------------
Write-Step "Verifying"

$ok = $true

foreach ($lang in $languages) {
    $dbPath = Join-Path $csharpDbFolder ($lang.Language + '.db')
    if (-not (Test-Path $dbPath)) {
        Write-Host "  MISSING C# DB : $dbPath" -ForegroundColor Red
        $ok = $false
        continue
    }

    $lanceTable = Join-Path $pythonDbFolder ($lang.Language + '_patterns.lance')
    if (-not (Test-Path $lanceTable)) {
        Write-Host "  MISSING LanceDB table: $lanceTable" -ForegroundColor Red
        $ok = $false
        continue
    }

    # Confirm the published manual tool loads the DB from its running location
    # (no --base-dir given) and returns results for this language.
    if ($SkipPublish) { continue }
    $manualExe = Join-Path $publishPath "manual\FewShot.Standalone.exe"
    if (Test-Path $manualExe) {
        $sample = if ($lang.Language -eq 'dotnet') { 'dotnet trytohexstring span' }
                   elseif ($lang.Language -eq 'python') { 'python asyncio await' }
                   elseif ($lang.Language -eq 'rust') { 'rust trait lifetimes' }
                   else { 'typescript signals zoneless' }
        $query = Invoke-CommandChecked -block { & $manualExe @($sample) } `
            -description "querying $($lang.Language) via the published manual tool"
        if ($query -match 'Reference Pattern') {
            Write-Host "  OK  $($lang.Language): C# DB + running-location load verified (manual query matched)." -ForegroundColor Green
        }
        else {
            Write-Host "  WARN  $($lang.Language): DB present but manual query returned no matches." -ForegroundColor Yellow
        }
    }
}

if ($ok) {
    Write-Host "" -ForegroundColor DarkGray
    Write-Host "Done. Databases are ready." -ForegroundColor Green
    Write-Host "  C# SQLite : $csharpDbFolder (*.db, copied into publish\*)" -ForegroundColor DarkGray
    Write-Host "  Python    : $pythonDbFolder (LanceDB tables)" -ForegroundColor DarkGray
    Write-Host "  Python src: $pythonProject" -ForegroundColor DarkGray
    if (-not $SkipPublish) {
        Write-Host "  C# apps   : $publishPath (server / manual / dbcreate, each loads its DB from its own folder)" -ForegroundColor DarkGray
    }
    return 0
}
else {
    Write-Host "" -ForegroundColor DarkGray
    Write-Host "Verification found missing artifacts." -ForegroundColor Red
    return 1
}
