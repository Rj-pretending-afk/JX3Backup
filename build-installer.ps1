param(
    [string]$Version = "1.0.0",
    [string]$InnoCompiler = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "JX3ConfigSwitcher\JX3ConfigSwitcher.csproj"
$publish = Join-Path $root "artifacts\publish\win-x64"
$installerOutput = Join-Path $root "artifacts\installer"
$script = Join-Path $root "installer\JX3BackupSwitcher.iss"
$toolsProject = Join-Path $root "installer\InstallerTools.csproj"

foreach ($path in @($publish, $installerOutput)) {
    $resolvedParent = [IO.Path]::GetFullPath((Split-Path -Parent $path))
    if (-not $resolvedParent.StartsWith([IO.Path]::GetFullPath((Join-Path $root "artifacts")), [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean a path outside the workspace artifacts directory: $path"
    }
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
    New-Item -ItemType Directory -Path $path -Force | Out-Null
}

dotnet publish $project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $publish `
    --no-restore `
    -p:Version=$Version `
    -p:DebugType=None `
    -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

dotnet restore $toolsProject
if ($LASTEXITCODE -ne 0) { throw "Failed to restore the installer compiler." }

# Never package developer data, settings, logs, or backups.
foreach ($privateName in @("data", "logs", "backups", "snapshots", "appsettings.json")) {
    $privatePath = Join-Path $publish $privateName
    if (Test-Path -LiteralPath $privatePath) {
        Remove-Item -LiteralPath $privatePath -Recurse -Force
    }
}

$candidates = @(
    $InnoCompiler,
    (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 7\ISCC.exe"),
    (Join-Path $env:USERPROFILE ".nuget\packages\tools.innosetup\6.7.3\tools\ISCC.exe"),
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue)
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique

$compiler = $candidates | Select-Object -First 1
if (-not $compiler) {
    throw "Inno Setup Compiler was not found. Restore InstallerTools.csproj or pass -InnoCompiler."
}

& $compiler "/DMyAppVersion=$Version" $script
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }

$setup = Join-Path $installerOutput "JX3BackupSwitcher-Setup-x64.exe"
if (-not (Test-Path -LiteralPath $setup)) { throw "Installer was not generated: $setup" }
$hash = Get-FileHash -LiteralPath $setup -Algorithm SHA256
Set-Content -LiteralPath "$setup.sha256" -Value "$($hash.Hash)  $($hash.Path | Split-Path -Leaf)" -Encoding ascii
Write-Host "Installer: $setup"
Write-Host "SHA256: $($hash.Hash)"
