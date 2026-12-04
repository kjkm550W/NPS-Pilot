param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "src\NpsPilot\NpsPilot.csproj"
$core = Join-Path $root "src\NpsPilot\core\npc.exe"
$outDir = Join-Path $root "dist\NpsPilot"
$zip = Join-Path $root "dist\NpsPilot-win-x64.zip"

if (-not (Test-Path $core)) {
    throw "Missing src\NpsPilot\core\npc.exe."
}

if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Force $outDir | Out-Null

dotnet publish $project -c $Configuration -r win-x64 --self-contained false `
    -p:PublishSingleFile=false -o $outDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

New-Item -ItemType Directory -Force (Join-Path $outDir "core") | Out-Null
Copy-Item $core (Join-Path $outDir "core\npc.exe") -Force
Copy-Item (Join-Path $root "README.md") $outDir -Force
Copy-Item (Join-Path $root "LICENSE") $outDir -Force
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") $outDir -Force

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $outDir "*") -DestinationPath $zip -CompressionLevel Optimal

Write-Host "Application package: $zip" -ForegroundColor Green
