param(
    [string]$Version = "1.4.6",
    [switch]$SkipAppBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$zip = Join-Path $root "dist\NpsPilot-win-x64.zip"
$output = Join-Path $root "dist\NpsPilot-Setup-$Version.exe"
$source = Join-Path $root "installer\Installer.cs"
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not $SkipAppBuild) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "build.ps1") -Configuration Release
    if ($LASTEXITCODE -ne 0) { throw "Application publish failed." }
}

if (-not (Test-Path $zip)) { throw "Missing dist\NpsPilot-win-x64.zip." }
if (-not (Test-Path $csc)) { throw "Cannot find the .NET Framework C# compiler: $csc" }
if (-not (Test-Path $source)) { throw "Missing installer\Installer.cs." }

# csc.exe (Framework) wants a BOM for the Chinese UI strings.
$code = [System.IO.File]::ReadAllText($source, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText($source, $code, (New-Object System.Text.UTF8Encoding($true)))

$refs = @(
    "System.dll",
    "System.Core.dll",
    "System.Drawing.dll",
    "System.Windows.Forms.dll",
    "System.IO.Compression.dll",
    "System.IO.Compression.FileSystem.dll"
)

$cscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/out:$output",
    "/win32manifest:$(Join-Path $root 'installer\installer.manifest')",
    "/win32icon:$(Join-Path $root 'src\NpsPilot\Assets\app.ico')",
    "/resource:$zip,payload.zip"
)
foreach ($ref in $refs) { $cscArgs += "/reference:$ref" }
$cscArgs += $source

Write-Host "Compiling native .NET Framework installer..." -ForegroundColor Cyan
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE." }
if (-not (Test-Path $output)) { throw "Installer not created: $output" }

Write-Host "Installer: $output" -ForegroundColor Green
Write-Host "Size: $((Get-Item $output).Length) bytes" -ForegroundColor Green
