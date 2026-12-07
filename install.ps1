<#
.SYNOPSIS
    Full installation script for FewShotMCP -- .NET or Python, MCP or oh-my-pi.

.DESCRIPTION
    Interactive workflow:
      1. Choose runtime: .NET or Python
      2. Check / install dependency (dotnet SDK or uv)
      3. Download dataset source files from GitHub
      4. Build the selected runtime (dotnet publish or uv venv)
      5. Build per-language databases
      6. Choose install mode: MCP or oh-my-pi
      7. Configure and wire everything up

.PARAMETER Mode
    Skip interactive prompts and run silently.
    Allowed: 'net', 'python', 'mcp', 'ohmypi', 'net-mcp', 'net-ohmypi', 'python-mcp', 'python-ohmypi'.
    When provided in combination (e.g. 'net-ohmypi'), all preceding steps are assumed satisfied.

.PARAMETER SkipInstallCheck
    Skip dependency installation prompts. Fails if dependency is missing.

.PARAMETER NoJudge
    When using oh-my-pi with .NET, remove the "question:" line from target rules
    (indicates Judge / TypeSafe is not being used).

#>
[CmdletBinding()]
param(
    [ValidateSet('net', 'python', 'mcp', 'ohmypi', 'net-mcp', 'net-ohmypi', 'python-mcp', 'python-ohmypi')]
    [string]$Mode = '',
    [switch]$SkipInstallCheck,
    [switch]$NoJudge
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------
function Write-Step([string]$title) {
    Write-Host "`n>>> $title" -ForegroundColor Cyan
}

function Write-Success([string]$text) {
    Write-Host "  [ok] $text" -ForegroundColor Green
}

function Write-Warn([string]$text) {
    Write-Host "  [warn] $text" -ForegroundColor Yellow
}

function Write-Info([string]$text) {
    Write-Host "    $text" -ForegroundColor DarkGray
}

function ConvertTo-JsPath([string]$path) {
    (Resolve-Path -Path $path).Path.Replace('\', '/')
}

function Write-JsonSnippet([string]$snippet) {
    Write-Host ""
    Write-Host "    # --- MCP client config (JSON-RPC stdio) ---" -ForegroundColor DarkGray
    Write-Host "    $snippet" -ForegroundColor DarkGray
    Write-Host ""
}

function Test-CommandExists([string]$name) {
    return $null -ne (Get-Command $name -ErrorAction SilentlyContinue)
}

# ---------------------------------------------------------------------------
# Resolve base paths
# ---------------------------------------------------------------------------
$ScriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $ScriptRoot) { $ScriptRoot = Get-Location }
$ScriptRoot = (Resolve-Path -Path $ScriptRoot).Path

$HomeDir = $env:USERPROFILE
if (-not $HomeDir) { throw "env:USERPROFILE is not set." }
$HomeDir = (Resolve-Path -Path $HomeDir).Path

$DotnetDir   = Join-Path $ScriptRoot 'dotnet'
$PythonDir   = Join-Path $ScriptRoot 'python'
$OmPiDir     = Join-Path $ScriptRoot 'oh-my-pi'
$DataDir     = Join-Path $ScriptRoot 'data'
$DatasetFiles = @('dotnet-patterns.jsonl', 'typescript-patterns.jsonl', 'python-patterns.jsonl', 'rust-patterns.jsonl')

# ---------------------------------------------------------------------------
# 1. Select runtime
# ---------------------------------------------------------------------------
$Runtime = ''

if ($Mode -ne '') {
    # Parse combined mode flags
    if ($Mode -match '^net|python-') {
        $Runtime = 'net'
    }
    if ($Mode -match '^python') {
        $Runtime = 'python'
    }
}
else {
    Write-Step "Select Runtime"
    Write-Host "  Which runtime would you like to install?"
    Write-Host ""
    Write-Host "    1) .NET 10 (C# SQLite databases, standalone CLI)"
    Write-Host "    2) Python   (uv venv, LanceDB databases)"
    Write-Host ""
    $choice = Read-Host "Enter 1 or 2"
    if ($choice -eq '1') { $Runtime = 'net' }
    elseif ($choice -eq '2') { $Runtime = 'python' }
    else {
        Write-Host "  Invalid choice. Aborting." -ForegroundColor Red
        exit 1
    }
}

Write-Success "Runtime selected: $Runtime"

# ---------------------------------------------------------------------------
# 2. Check / install dependency
# ---------------------------------------------------------------------------
$DepMet = $true

if ($Runtime -eq 'net') {
    Write-Step "Checking .NET SDK"

    if (Test-CommandExists 'dotnet') {
        $dotnetVer = & dotnet --version 2>&1
        Write-Success ".NET SDK found: $dotnetVer"
    }
    else {
        if ($SkipInstallCheck) {
            throw ".NET SDK not found on PATH. Use -SkipInstallCheck only if it's already on PATH."
        }

        Write-Warn ".NET SDK not found."
        Write-Host "  Would you like to download and install the .NET 10 SDK now?"
        $install = Read-Host "Install? (y/N)"
        if ($install -eq 'y' -or $install -eq 'Y') {
            Write-Step "Installing .NET SDK"
            Write-Host "  Running: powershell -ExecutionPolicy ByPass -c `"irm https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.ps1 | iex`""
            try {
                powershell -ExecutionPolicy ByPass -c "irm https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.ps1 | iex"
                # Re-check PATH -- dotnet-install can add to PATH for the current session
                # but we need the new location. Try to find it.
                $env:Path = [Environment]::GetEnvironmentVariable('Path', 'User') + ';' +
                            [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' +
                            [Environment]::GetEnvironmentVariable('Path', 'Process')
            }
            catch {
                Write-Host "  Install failed: $_" -ForegroundColor Red
                Write-Host "  Please install manually or add dotnet to PATH and re-run." -ForegroundColor Red
                exit 1
            }

            if (Test-CommandExists 'dotnet') {
                $dotnetVer = & dotnet --version 2>&1
                Write-Success ".NET SDK installed: $dotnetVer"
            }
            else {
                Write-Warn ".NET SDK installed but not on PATH. Open a new shell and re-run."
                $DepMet = $false
            }
        }
        else {
            Write-Warn "Skipping .NET SDK install. You must have dotnet on PATH to proceed."
            $DepMet = $false
        }
    }
}
else {
    Write-Step "Checking uv"

    if (Test-CommandExists 'uv') {
        $uvVer = & uv --version 2>&1
        Write-Success "uv found: $uvVer"
    }
    else {
        if ($SkipInstallCheck) {
            throw "uv not found on PATH. Use -SkipInstallCheck only if it's already on PATH."
        }

        Write-Warn "uv not found."
        Write-Host "  Would you like to download and install uv now?"
        $install = Read-Host "Install? (y/N)"
        if ($install -eq 'y' -or $install -eq 'Y') {
            Write-Step "Installing uv"
            Write-Host "  Running: powershell -ExecutionPolicy ByPass -c `"irm https://astral.sh/uv/install.ps1 | iex`""
            try {
                powershell -ExecutionPolicy ByPass -c "irm https://astral.sh/uv/install.ps1 | iex"
                # uv installer puts uv in ~/.local/bin (Linux/macOS) or %USERPROFILE%\.local\bin (Windows)
                # On Windows it should already be on PATH, but refresh just in case
                $env:Path = [Environment]::GetEnvironmentVariable('Path', 'User') + ';' +
                            [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' +
                            [Environment]::GetEnvironmentVariable('Path', 'Process')
            }
            catch {
                Write-Host "  Install failed: $_" -ForegroundColor Red
                Write-Host "  Please install manually (pip install uv) or add uv to PATH and re-run." -ForegroundColor Red
                exit 1
            }

            if (Test-CommandExists 'uv') {
                $uvVer = & uv --version 2>&1
                Write-Success "uv installed: $uvVer"
            }
            else {
                Write-Warn "uv installed but not on PATH. Open a new shell and re-run."
                $DepMet = $false
            }
        }
        else {
            Write-Warn "Skipping uv install. You must have uv on PATH to proceed."
            $DepMet = $false
        }
    }
}

if (-not $DepMet) {
    Write-Host "`n  Dependency not met. Open a new shell and re-run the installer." -ForegroundColor Red
    exit 1
}

# ---------------------------------------------------------------------------
# 3. Dataset source files
# ---------------------------------------------------------------------------
Write-Step "Dataset source files"

$GitHubUrl = 'https://github.com/coe-artificial/fewshot-datasets/raw/refs/heads/main/data/'
$DownloadEnabled = $false   # Set $true once datasets are published to the repo

$NeedDownload = $false
$DataDirFiles = Get-ChildItem -Path $DataDir -Filter '*.jsonl' -File -ErrorAction SilentlyContinue

if (-not (Test-Path $DataDir) -or $DataDirFiles.Count -eq 0) {
    $NeedDownload = $true
    Write-Info "No dataset source files found in '$DataDir'."
}
else {
    foreach ($f in $DatasetFiles) {
        if (-not (Test-Path (Join-Path $DataDir $f))) {
            $NeedDownload = $true
            Write-Info "Missing: $f"
        }
    }
}

if ($NeedDownload) {
    if ($DownloadEnabled) {
        Write-Host "  Downloading source datasets from GitHub..." -ForegroundColor DarkCyan
        New-Item -ItemType Directory -Path $DataDir -Force | Out-Null

        foreach ($fname in $DatasetFiles) {
            $url  = "$GitHubUrl$fname"
            $dest = Join-Path $DataDir $fname

            Write-Info "  $fname"
            try {
                Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -ErrorAction Stop
                Write-Success "$fname downloaded"
            }
            catch {
                Write-Warn "$fname download failed: $_"
                Write-Host "  Ensure the repository 'coe-artificial/fewshot-datasets' exists and the file is at 'data/$fname'." -ForegroundColor Red
                exit 1
            }
        }
    }
    else {
        Write-Host "  GitHub download is disabled (DownloadEnabled = `$false)." -ForegroundColor Yellow
        Write-Host "  Missing dataset source files (must be placed manually):" -ForegroundColor Red
        foreach ($f in $DatasetFiles) {
            $fp = Join-Path $DataDir $f
            if (-not (Test-Path $fp)) {
                Write-Host "    - $f" -ForegroundColor Red
            }
        }
        Write-Host ""
        Write-Host "  Expected location: $DataDir\" -ForegroundColor DarkGray
        Write-Host "  Expected files: $($DatasetFiles -join ', ')" -ForegroundColor DarkGray
        Write-Host "  Place the .jsonl dataset files there, then re-run this script." -ForegroundColor DarkGray
        exit 1
    }
}
else {
    Write-Success "Dataset source files already present ($($DataDirFiles.Count) files)."
}

# ---------------------------------------------------------------------------
# 4. Build selected runtime
# ---------------------------------------------------------------------------
if ($Runtime -eq 'net') {
    # Step 4a -- .NET publish
    Write-Step "Building .NET"

    $PublishDir = Join-Path $DotnetDir 'publish'

    # Only publish if required binaries are missing
    $ManualExe   = Join-Path $PublishDir 'standalone/FewShot.Standalone.exe'
    $DbCreateExe = Join-Path $PublishDir 'dbcreate/FewShot.DbCreate.exe'
    $ServerExe   = Join-Path $PublishDir 'server/FewShot.Server.exe'

    if ((Test-Path $ManualExe) -and (Test-Path $DbCreateExe) -and (Test-Path $ServerExe)) {
        Write-Success "Already published -- skipping dotnet build/publish."
    }
    else {
        Write-Host "  Publishing .NET apps to '$PublishDir'..." -ForegroundColor DarkCyan
        Set-Location $DotnetDir

        try {
            dotnet restore --nologo
            dotnet publish -c Release --nologo -v quiet
            dotnet publish src/FewShot.Server/FewShot.Server.csproj -c Release --nologo -v quiet -o "$PublishDir/server"
            dotnet publish src/FewShot.Standalone/FewShot.Standalone.csproj -c Release --nologo -v quiet -o "$PublishDir/standalone"
            dotnet publish src/FewShot.DbCreate/FewShot.DbCreate.csproj -c Release --nologo -v quiet -o "$PublishDir/dbcreate"

            # Remove PDBs from published output (keep them out of the final install)
            Remove-Item (Join-Path $PublishDir '*.pdb') -Recurse -Force -ErrorAction SilentlyContinue

            Write-Success ".NET apps published."
        }
        catch {
            Write-Host "  .NET build/publish failed: $_" -ForegroundColor Red
            exit 1
        }
        finally {
            Set-Location $ScriptRoot
        }
    }
}
else {
    # Step 4b -- Python uv venv
    Write-Step "Setting up Python environment"

    $PyVenvDir = Join-Path $PythonDir '.venv'

    if (Test-Path (Join-Path $PyVenvDir 'pyvenv.cfg')) {
        Write-Success "uv venv already exists at '$PyVenvDir'."
    }
    else {
        Write-Host "  Creating uv venv at '$PyVenvDir'..." -ForegroundColor DarkCyan
        Set-Location $PythonDir
        try {
            uv venv
            uv pip install -e .
            Write-Success "uv venv created and dependencies installed."
        }
        catch {
            Write-Host "  Python setup failed: $_" -ForegroundColor Red
            exit 1
        }
        finally {
            Set-Location $ScriptRoot
        }
    }
}

# ---------------------------------------------------------------------------
# 5. Build databases
# ---------------------------------------------------------------------------
Write-Step "Building databases"

$languages = @(
    [pscustomobject]@{ Lang = 'dotnet';    CsharpSrc = Join-Path $DataDir 'dotnet-patterns.jsonl'      },
    [pscustomobject]@{ Lang = 'python';    CsharpSrc = Join-Path $DataDir 'python-patterns.jsonl'       },
    [pscustomobject]@{ Lang = 'rust';      CsharpSrc = Join-Path $DataDir 'rust-patterns.jsonl'        },
    [pscustomobject]@{ Lang = 'typescript';CsharpSrc = Join-Path $DataDir 'typescript-patterns.jsonl'   }
)

if ($Runtime -eq 'net') {
    # Build C# SQLite databases
    $TargetDbDir = Join-Path $DataDir 'db'

    if ((Test-Path (Join-Path $TargetDbDir 'dotnet.db')) -and
        (Test-Path (Join-Path $TargetDbDir 'python.db')) -and
        (Test-Path (Join-Path $TargetDbDir 'typescript.db'))) {
        Write-Success "C# SQLite databases already exist. Skipping rebuild."
    }
    else {
        New-Item -ItemType Directory -Path $TargetDbDir -Force | Out-Null
        $DbCreateExe = Join-Path $DotnetDir 'publish/dbcreate/FewShot.DbCreate.exe'

        if (-not (Test-Path $DbCreateExe)) {
            $DbCreateExe = Join-Path $DotnetDir 'src/FewShot.DbCreate/bin/Release/net10.0/FewShot.DbCreate.dll'
            if (-not (Test-Path $DbCreateExe)) {
                Write-Warn "DbCreate binary not found. Run a .NET publish first, then re-run this script."
                exit 1
            }
        }

        foreach ($lang in $languages) {
            $dbPath = Join-Path $TargetDbDir "$($lang.Lang).db"
            $tableName = "$($lang.Lang)_patterns"
            Write-Info "  [$($lang.Lang)] $($lang.CsharpSrc) -> $dbPath"
            try {
                if ($DbCreateExe -match '\.dll$') {
                    dotnet $DbCreateExe --input-file $lang.CsharpSrc --db-path $dbPath --table-name $tableName --nologo
                }
                else {
                    & $DbCreateExe --input-file $lang.CsharpSrc --db-path $dbPath --table-name $tableName
                }
            }
            catch {
                Write-Warn "Failed to build $($lang.Lang) database: $_"
            }
        }

        if ((Test-Path (Join-Path $TargetDbDir 'dotnet.db')) -or
            (Test-Path (Join-Path $TargetDbDir 'python.db')) -or
            (Test-Path (Join-Path $TargetDbDir 'typescript.db'))) {
            Write-Success "C# SQLite databases built in '$TargetDbDir'."
        }
        else {
            Write-Warn "No C# databases were created."
        }
    }

    # Distribute DBs into published app folders
    $DistDir = Join-Path $TargetDbDir 'dist'
    $appFolders = @('server', 'standalone', 'dbcreate')
    foreach ($app in $appFolders) {
        $appPath = Join-Path $DotnetDir "publish/$app"
        if (Test-Path $appPath) {
            foreach ($lang in $languages) {
                $srcDb = Join-Path $TargetDbDir "$($lang.Lang).db"
                if (Test-Path $srcDb) {
                    Copy-Item -Path $srcDb -Destination $appPath -Force
                }
            }
            Write-Success "DBs distributed to '$appPath'."
        }
    }
}
else {
    # Build Python LanceDB tables
    $TargetLanceDir = Join-Path $PythonDir 'data/lancedb'

    if ((Test-Path (Join-Path $TargetLanceDir 'dotnet_patterns.lance')) -and
        (Test-Path (Join-Path $TargetLanceDir 'python_patterns.lance')) -and
        (Test-Path (Join-Path $TargetLanceDir 'typescript_patterns.lance'))) {
        Write-Success "Python LanceDB tables already exist. Skipping rebuild."
    }
    else {
        New-Item -ItemType Directory -Path $TargetLanceDir -Force | Out-Null
        $DbCreatePy = Join-Path $PythonDir 'dbcreate.py'

        Set-Location $PythonDir
        try {
            foreach ($lang in $languages) {
                $tableName = "$($lang.Lang)_patterns"
                Write-Info "  [$($lang.Lang)] $($lang.CsharpSrc) -> $tableName (LanceDB)"
                try {
                    uv run --directory $PythonDir python $DbCreatePy --input-file $lang.CsharpSrc --db-path $TargetLanceDir --table-name $tableName
                }
                catch {
                    Write-Warn "Failed to build $($lang.Lang) LanceDB table: $_"
                }
            }
        }
        finally {
            Set-Location $ScriptRoot
        }

        $lanceCount = (Get-ChildItem (Join-Path $TargetLanceDir '*.lance') -Directory -ErrorAction SilentlyContinue).Count
        if ($lanceCount -gt 0) {
            Write-Success "Python LanceDB tables built in '$TargetLanceDir' ($lanceCount tables)."
        }
        else {
            Write-Warn "No Python LanceDB tables were created."
        }
    }
}

# ---------------------------------------------------------------------------
# 6. Install mode
# ---------------------------------------------------------------------------
$InstallMode = ''

if ($Mode -ne '') {
    if ($Mode -match 'mcp') { $InstallMode = 'mcp' }
    if ($Mode -match 'ohmypi') { $InstallMode = 'ohmypi' }
}
else {
    Write-Step "Select Installation Mode"
    Write-Host "  How would you like to install FewShotMCP?"
    Write-Host ""
    Write-Host "    1) MCP -- Register as an MCP server (JSON-RPC over stdio)"
    Write-Host "    2) oh-my-pi -- Full oh-my-pi integration (wrapper + rules)"
    Write-Host ""
    $choice = Read-Host "Enter 1 or 2"
    if ($choice -eq '1') { $InstallMode = 'mcp' }
    elseif ($choice -eq '2') { $InstallMode = 'ohmypi' }
    else {
        Write-Host "  Invalid choice. Aborting." -ForegroundColor Red
        exit 1
    }
}

Write-Success "Installation mode: $InstallMode"

# ---------------------------------------------------------------------------
# 7. MCP mode
# ---------------------------------------------------------------------------
if ($InstallMode -eq 'mcp') {
    Write-Step "MCP Server Configuration"

    if ($Runtime -eq 'net') {
        $exePath  = Join-Path $DotnetDir 'publish/server/FewShot.Server.exe'
        $exeJs    = ConvertTo-JsPath $exePath
        $dataJs   = ConvertTo-JsPath (Join-Path $DotnetDir 'publish/server')

        # Copy DBs into the server publish dir if not already there
        foreach ($lang in $languages) {
            $srcDb = Join-Path (Join-Path $DataDir 'db') "$($lang.Lang).db"
            if (Test-Path $srcDb) {
                Copy-Item -Path $srcDb -Destination (Join-Path $DotnetDir 'publish/server') -Force -ErrorAction SilentlyContinue
            }
        }

        $mcpConfig = @"
{
  "mcpServers": {
    "fewshot": {
      "command": "$exeJs",
      "args": [],
      "env": {}
    }
  }
}
"@

        Write-Host "  MCP server executable : $exeJs" -ForegroundColor DarkGray
        Write-Host "  DB directory          : $dataJs" -ForegroundColor DarkGray
        Write-JsonSnippet $mcpConfig
    }
    else {
        $pyScript = Join-Path $PythonDir 'server.py'
        $venvPy   = Join-Path $PythonDir '.venv/Scripts/python.exe'
        $pyPath   = if (Test-Path $venvPy) { $venvPy } else { 'python' }

        $mcpConfig = @"
{
  "mcpServers": {
    "fewshot": {
      "command": "$pyPath",
      "args": ["$pyScript"],
      "env": {}
    }
  }
}
"@

        Write-Host "  MCP server script     : $pyScript" -ForegroundColor DarkGray
        Write-Host "  Python interpreter    : $pyPath" -ForegroundColor DarkGray
        Write-JsonSnippet $mcpConfig
    }

    Write-Success "MCP configuration printed above. Add it to your client config."
}

# ---------------------------------------------------------------------------
# 8. oh-my-pi mode
# ---------------------------------------------------------------------------
if ($InstallMode -eq 'ohmypi') {
    Write-Step "oh-my-pi installation"

    $ToolsDir = Join-Path $HomeDir '.omp\agent\tools'
    $RulesDir = Join-Path $HomeDir '.omp\agent\rules'
    New-Item -ItemType Directory -Path $ToolsDir -Force | Out-Null
    New-Item -ItemType Directory -Path $RulesDir -Force | Out-Null

    $JudgeModel = $true  # default to yes (TypeSafe)

    if ($Runtime -eq 'net') {
        # --- Copy Standalone app -------------------------------------------------
        $StandalonePublishDir = Join-Path $DotnetDir 'publish/standalone'
        $StandaloneTargetDir  = Join-Path $HomeDir '.omp\FewShot'
        New-Item -ItemType Directory -Path $StandaloneTargetDir -Force | Out-Null

        # Copy the entire standalone publish (DLLs, runtimes, config, etc.)
        Copy-Item -Path "$StandalonePublishDir\*" -Destination $StandaloneTargetDir -Recurse -Force
        Write-Success "FewShot.Standalone copied to '$StandaloneTargetDir'."

        # Copy DBs into target folder
        foreach ($lang in $languages) {
            $srcDb = Join-Path (Join-Path $DataDir 'db') "$($lang.Lang).db"
            if (Test-Path $srcDb) {
                Copy-Item -Path $srcDb -Destination $StandaloneTargetDir -Force
            }
        }
        Write-Success "Databases copied to target folder."

        # --- Wrapper template -----------------------------------------------------
        $WrapperSrc  = Join-Path $OmPiDir 'fewshot-wrapper.ts'
        $WrapperDest = Join-Path $ToolsDir 'fewshot-wrapper.ts'

        if (-not (Test-Path $WrapperSrc)) {
            Write-Host "  ERROR: Wrapper template not found at '$WrapperSrc'" -ForegroundColor Red
            exit 1
        }

        $standaloneExe = Join-Path $StandaloneTargetDir 'FewShot.Standalone.exe'
        $exeJs         = ConvertTo-JsPath $standaloneExe
        $dataJs        = ConvertTo-JsPath $StandaloneTargetDir

        $wrapper = Get-Content -Path $WrapperSrc -Raw
        $wrapper = $wrapper.Replace("const EXECUTABLE = '';", "const EXECUTABLE = '$exeJs';")
        $wrapper = $wrapper.Replace("const DATA_DIR = '';",    "const DATA_DIR = '$dataJs';")
        Set-Content -Path $WrapperDest -Value $wrapper -Encoding UTF8
        Write-Success "Wrapper installed to '$WrapperDest'."

        # --- Rules ---------------------------------------------------------------
        $ruleFiles = Get-ChildItem -Path $OmPiDir -Filter '*.md' -File
        if ($ruleFiles.Count -eq 0) {
            Write-Warn "No rule files found in '$OmPiDir'."
        }
        else {
            foreach ($rule in $ruleFiles) {
                Copy-Item -Path $rule.FullName -Destination $RulesDir -Force
            }
            Write-Success "Rule files copied to '$RulesDir' ($($ruleFiles.Count) files)."
        }

        # --- Judge model ---------------------------------------------------------
        if (-not $NoJudge) {
            $JudgeModel = $true
            $judgeChoice = 'y'
            Write-Host ""
            Write-Host "  Are you using the Judge model (TypeSafe)?" -ForegroundColor Cyan
            $judgeInput = Read-Host "  Answer y/N"
            if ($judgeInput -eq 'y' -or $judgeInput -eq 'Y') {
                $JudgeModel = $true
            }
            else {
                $JudgeModel = $false
            }
        }

        if (-not $JudgeModel) {
            Write-Host "  Removing 'question:' line from target rules..." -ForegroundColor DarkCyan
            foreach ($rule in $ruleFiles) {
                $ruleDest = Join-Path $RulesDir $rule.Name
                if (Test-Path $ruleDest) {
                    $content = Get-Content -Path $ruleDest -Raw
                    # Remove the "question:" line from the YAML front matter
                    $content = $content -replace '^\s*question:.*$', ''
                    Set-Content -Path $ruleDest -Value $content -Encoding UTF8 -Force
                }
            }
            Write-Success "Removed 'question:' from rules (Judge model not in use)."
        }

        Write-Success "oh-my-pi .NET installation complete."
    }
    else {
        # --- Python standalone mode ------------------------------------------------
        # Keep Python project in-place, just copy wrapper + rules
        $WrapperSrc    = Join-Path $OmPiDir 'fewshot-wrapper.ts'
        $WrapperDest   = Join-Path $ToolsDir 'fewshot-wrapper.ts'
        $PythonStandalone = Join-Path $PythonDir 'standalone.py'

        if (-not (Test-Path $WrapperSrc)) {
            Write-Host "  ERROR: Wrapper template not found at '$WrapperSrc'" -ForegroundColor Red
            exit 1
        }

        # Determine python interpreter: prefer venv python, fallback to system python
        $venvPy = Join-Path $PythonDir '.venv/Scripts/python.exe'
        $pyPath = if (Test-Path $venvPy) { $venvPy } else { 'python' }
        $pyScript = Join-Path $PythonDir 'standalone.py'

        # Build the wrapper content with python + uv invocation
        $wrapperTemplate = @"
// fewshot-wrapper.ts
// Official oh-my-pi custom tool: factory module for Python-based FewShotMCP.
// Executes standalone.py via uv inside the project's venv.

import type { CustomToolFactory } from "@oh-my-pi/pi-coding-agent";

const PYTHON_EXE = '';
const SCRIPT_PATH = '';
const VENV_DIR = '';

const factory: CustomToolFactory = pi => ({
	name: 'fewshot-patterns',
	label: 'Fetch fewshot patterns',
	description:
		'Use this tool at EVERY reasoning, planning, and coding step: call it before writing any code, before finalizing a plan, and to validate each implementation choice. It injects compile-ready reference patterns (BCL APIs, language innovations, performance patterns) instead of guesses. Select the language database with the optional \`language\` argument (dotnet, python, rust, or typescript; common spellings such as C#, .NET, py, ts, rs are accepted); when \`language\` is omitted the server uses a language token from the keywords, and defaults to dotnet when neither is present. The remaining keywords are the query, e.g. keywords ["HybridCache","stampede"] with language "dotnet", or keywords ["asyncio","await"] with language "python".',
	parameters: pi.zod.object({
		keywords: pi.zod.array(pi.zod.string()),
		language: pi.zod.string().optional(),
	}),

	async execute(toolCallId, params, onUpdate, _ctx, signal) {
		const keywords = params.keywords ?? [];
		const language = typeof params.language === 'string' && params.language.trim() !== ''
			? params.language.trim()
			: undefined;
		const payload = language ? { keywords, language } : { keywords };
		// Use uv run to execute standalone.py inside the venv context
		const args = ['run', '--directory', VENV_DIR, PYTHON_EXE, SCRIPT_PATH, '--json', JSON.stringify(payload)];

		const result = await pi.exec(PYTHON_EXE, args, { signal, cwd: pi.cwd });
		if (result.killed) {
			throw new Error('fewshot-patterns execution was cancelled');
		}
		if (result.code !== 0) {
			throw new Error(
				\`\${PYTHON_EXE} exited with code \${result.code}: \${String(result.stderr ?? '').trim()}\`
			);
		}

		const text = String(result.stdout ?? '');
		onUpdate?.({ content: [{ type: 'text', text }] });
		return {
			content: [{ type: 'text', text }],
			details: { keywords, language, exitCode: result.code },
		};
	},
});

export default factory;
"@

        $pyExeJs  = ConvertTo-JsPath $pyPath
        $scriptJs  = ConvertTo-JsPath $pyScript
        $venvJs    = ConvertTo-JsPath $PythonDir

        $wrapper = $wrapperTemplate.Replace("const PYTHON_EXE = '';", "const PYTHON_EXE = '$pyExeJs';")
        $wrapper = $wrapper.Replace("const SCRIPT_PATH = '';",      "const SCRIPT_PATH = '$scriptJs';")
        $wrapper = $wrapper.Replace("const VENV_DIR = '';",         "const VENV_DIR = '$venvJs';")

        Set-Content -Path $WrapperDest -Value $wrapper -Encoding UTF8
        Write-Success "Python wrapper installed to '$WrapperDest'."

        # --- Rules ---------------------------------------------------------------
        $ruleFiles = Get-ChildItem -Path $OmPiDir -Filter '*.md' -File
        if ($ruleFiles.Count -eq 0) {
            Write-Warn "No rule files found in '$OmPiDir'."
        }
        else {
            foreach ($rule in $ruleFiles) {
                Copy-Item -Path $rule.FullName -Destination $RulesDir -Force
            }
            Write-Success "Rule files copied to '$RulesDir' ($($ruleFiles.Count) files)."
        }

        # --- Judge model ---------------------------------------------------------
        if (-not $NoJudge) {
            $JudgeModel = $true
            $judgeChoice = 'y'
            Write-Host ""
            Write-Host "  Are you using the Judge model (TypeSafe)?" -ForegroundColor Cyan
            $judgeInput = Read-Host "  Answer y/N"
            if ($judgeInput -eq 'y' -or $judgeInput -eq 'Y') {
                $JudgeModel = $true
            }
            else {
                $JudgeModel = $false
            }
        }

        if (-not $JudgeModel) {
            Write-Host "  Removing 'question:' line from target rules..." -ForegroundColor DarkCyan
            foreach ($rule in $ruleFiles) {
                $ruleDest = Join-Path $RulesDir $rule.Name
                if (Test-Path $ruleDest) {
                    $content = Get-Content -Path $ruleDest -Raw
                    $content = $content -replace '^\s*question:.*$', ''
                    Set-Content -Path $ruleDest -Value $content -Encoding UTF8 -Force
                }
            }
            Write-Success "Removed 'question:' from rules (Judge model not in use)."
        }

        Write-Success "oh-my-pi Python installation complete."
    }
}

# ---------------------------------------------------------------------------
# 9. Summary
# ---------------------------------------------------------------------------
Write-Step "Installation Summary"

Write-Host ""
Write-Host "  Runtime   : $Runtime" -ForegroundColor DarkGray
Write-Host "  Install   : $InstallMode" -ForegroundColor DarkGray

if ($Runtime -eq 'net') {
    if (Test-CommandExists 'dotnet') {
        Write-Host "  .NET SDK  : $(& dotnet --version)" -ForegroundColor DarkGray
    }
    $pubDir = Join-Path $DotnetDir 'publish'
    if (Test-Path $pubDir) {
        $apps = Get-ChildItem -Path $pubDir -Directory -Name
        Write-Host "  Published : $($apps -join ', ')" -ForegroundColor DarkGray
    }
    $dbDir = Join-Path $DataDir 'db'
    if (Test-Path $dbDir) {
        Write-Host "  Databases : $($dbDir) (dotnet.db, python.db, typescript.db)" -ForegroundColor DarkGray
    }
    if ($InstallMode -eq 'ohmypi') {
        Write-Host "  oh-my-pi  : $ToolsDir / $RulesDir" -ForegroundColor DarkGray
        Write-Host "  Standalone: $StandaloneTargetDir" -ForegroundColor DarkGray
    }
}
else {
    if (Test-CommandExists 'uv') {
        Write-Host "  uv        : $(& uv --version)" -ForegroundColor DarkGray
    }
    if (Test-Path (Join-Path $PythonDir '.venv')) {
        Write-Host "  venv      : $PythonDir\.venv" -ForegroundColor DarkGray
    }
    $lanceDir = Join-Path $PythonDir 'data/lancedb'
    if (Test-Path $lanceDir) {
        Write-Host "  Databases : $lanceDir (LanceDB tables)" -ForegroundColor DarkGray
    }
    if ($InstallMode -eq 'ohmypi') {
        Write-Host "  oh-my-pi  : $ToolsDir / $RulesDir" -ForegroundColor DarkGray
    }
}

Write-Host ""
Write-Host "Done!" -ForegroundColor Green
