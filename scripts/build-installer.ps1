param(
    [string]$Version = "0.1.2",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\OtpBridge.App\OtpBridge.App.csproj"
$publishDir = Join-Path $root "artifacts\publish\$Runtime"
$outputDir = Join-Path $root "artifacts"
$iss = Join-Path $root "installer\OtpBridge.iss"

Write-Host "==> Publishing $project ($Configuration / $Runtime)"
if (Test-Path $publishDir) {
    Remove-Item -Recurse -Force $publishDir
}
dotnet publish $project -c $Configuration -r $Runtime --self-contained true `
    -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version `
    -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

foreach ($file in @("README.md", "LICENSE", "CHANGELOG.md")) {
    Copy-Item (Join-Path $root $file) (Join-Path $publishDir $file) -Force
}

$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
)
$iscc = $isccCandidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    $command = Get-Command iscc -ErrorAction SilentlyContinue
    if ($command) { $iscc = $command.Source }
}
if (-not $iscc) {
    throw "ISCC.exe not found. Install Inno Setup 6 first: winget install --id JRSoftware.InnoSetup --exact --scope user"
}

Write-Host "==> Compiling installer with $iscc"
& $iscc "/DMyAppVersion=$Version" "/DMyAppPublishDir=$publishDir" "/DMyAppOutputDir=$outputDir" $iss
if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE"
}

$setup = Join-Path $outputDir "OtpBridge-Setup-$Version-win-x64.exe"
if (-not (Test-Path $setup)) {
    throw "Installer output not found: $setup"
}
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$sizeMb = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host "==> Installer ready: $setup"
Write-Host "    Size: $sizeMb MB"
Write-Host "    SHA256: $hash"
