# Builds Sozvon for Windows and packs it with Velopack: Setup.exe, the full and delta packages and releases.win.json,
# the feed the app updates from. Used by the Windows workflow and for a local test of the updater. Publishes nothing.
#   powershell -NoProfile -ExecutionPolicy Bypass -File windows\pack.ps1 -Version 0.2.0 [-Output <dir>] [-AzureSignFile <metadata.json>]
# -AzureSignFile: Azure Trusted Signing metadata (Endpoint, CodeSigningAccountName, CertificateProfileName); the signing
# itself reads its credentials from AZURE_TENANT_ID, AZURE_CLIENT_ID and AZURE_CLIENT_SECRET. Without it nothing is signed.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Output = "",
    [string]$AzureSignFile = "",
    [switch]$NoBuild
)
$ErrorActionPreference = "Stop"

# The install folder is %LOCALAPPDATA%\<PackId>: never "Sozvon", which is the engine's data folder (calls' voices,
# models, settings): an uninstall removes its install folder whole.
$PackId = "SozvonApp"
$Channel = "win"

$windows = $PSScriptRoot
$repo = Split-Path $windows -Parent
if (-not $Output) { $Output = Join-Path $repo "build\windows" }
$dotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
# vpk is a .NET tool: with a per-user .NET it needs to be told where the runtime is.
if (-not $env:DOTNET_ROOT) { $env:DOTNET_ROOT = Split-Path $dotnet -Parent }
$vpk = (Get-Command vpk -ErrorAction SilentlyContinue).Source
if (-not $vpk) { $vpk = Join-Path $env:USERPROFILE ".dotnet\tools\vpk.exe" }
if (-not (Test-Path -LiteralPath $vpk)) { throw "vpk is missing: dotnet tool install -g vpk --version 1.2.161 (the same version as the Velopack package)." }

if (-not $NoBuild) {
    & $dotnet build (Join-Path $windows "Sozvon.App\Sozvon.App.csproj") -c Release -p:Platform=x64 --nologo
    if ($LASTEXITCODE -ne 0) { throw "The build failed with code $LASTEXITCODE." }
}

# The build output, not "dotnet publish" (publish leaves out the compiled XAML and Sozvon.pri), with the engine next to
# it as install-local.ps1 lays it out: the app copies it into the data folder at launch (EngineSync).
$built = Join-Path $windows "Sozvon.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64"
$stage = Join-Path ([IO.Path]::GetTempPath()) ("sozvon-pack-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    Copy-Item -Path (Join-Path $built "*") -Destination $stage -Recurse -Force
    $engine = Join-Path $stage "engine"
    New-Item -ItemType Directory -Path $engine | Out-Null
    $skip = @(".venv", "tests", "__pycache__", ".pytest_cache", ".ruff_cache")
    Get-ChildItem -LiteralPath (Join-Path $repo "engine") -Force |
        Where-Object { $skip -notcontains $_.Name -and $_.Name -notlike "*.log" -and $_.Name -notlike "cli-home-*" -and $_.Name -notlike "index.db*" } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $engine -Recurse -Force }
    Get-ChildItem -LiteralPath $engine -Recurse -Directory -Filter "__pycache__" | Remove-Item -Recurse -Force
    foreach ($required in "server.py", "setup.ps1", "models.json", "pyproject.toml", "uv.lock", "bin\process_call.py") {
        if (-not (Test-Path -LiteralPath (Join-Path $engine $required))) { throw "engine\$required is missing from the package." }
    }

    $arguments = @("pack", "--packId", $PackId, "--packVersion", $Version, "--packDir", $stage, "--mainExe", "Sozvon.exe",
        "--packTitle", "Sozvon", "--packAuthors", "Able1991", "--icon", (Join-Path $windows "Sozvon.App\Shell\Assets\Sozvon.ico"),
        "--channel", $Channel, "--runtime", "win-x64", "--outputDir", $Output)
    # Unsigned is the normal path for now (Boris's choice): Windows warns on the first install only, Velopack's updates
    # don't go through SmartScreen. The Azure step stays ready for when a certificate exists.
    if ($AzureSignFile) {
        $arguments += @("--azureTrustedSignFile", $AzureSignFile)
        Write-Host "Signing with Azure Trusted Signing ($AzureSignFile)."
    } else {
        Write-Host "UNSIGNED build: no signing metadata given. Windows shows a warning on the first install."
    }
    & $vpk @arguments
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed with code $LASTEXITCODE." }
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host ("Packed Sozvon $Version into $Output, " + $(if ($AzureSignFile) { "signed" } else { "unsigned" }) + ".")

