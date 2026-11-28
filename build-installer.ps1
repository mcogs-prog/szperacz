param(
    [ValidateSet("win-x64")][string]$Runtime = "win-x64",
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$Project = Join-Path $PSScriptRoot "Szperacz\Szperacz.csproj"
$PublishDir = Join-Path $PSScriptRoot "publish\$Runtime"
$DistDir = Join-Path $PSScriptRoot "dist"

Write-Host "== OGS: publikowanie aplikacji Szperacz 3.0.0 PRO (Tarcza Bezpieczenstwa) ==" -ForegroundColor Cyan
dotnet publish $Project -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish nie powiodl sie." }

$Iscc = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
if (-not $Iscc) {
    $Candidates = @(
        "$env:ProgramFiles(x86)\Inno Setup 7\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
        "$env:ProgramFiles(x86)\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LocalAppData\Programs\Inno Setup 7\ISCC.exe",
        "$env:LocalAppData\Programs\Inno Setup 6\ISCC.exe"
    )
    $IsccPath = $Candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
} else {
    $IsccPath = $Iscc.Source
}

New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

if (-not $IsccPath) {
    Write-Host "Aplikacja zostala opublikowana w: $PublishDir" -ForegroundColor Yellow
    Write-Host "Kompilator ISCC.exe nie zostal automatycznie wykryty. Uruchom Inno Setup recznie dla Installer\Szperacz.iss." -ForegroundColor Yellow
    exit 0
}

Write-Host "== OGS: budowanie instalatora Szperacz 3.0.0 przez $IsccPath ==" -ForegroundColor Cyan
& $IsccPath (Join-Path $PSScriptRoot "Installer\Szperacz.iss")
if ($LASTEXITCODE -ne 0) { throw "Kompilacja instalatora nie powiodla sie." }

$SetupExe = Join-Path $DistDir "Szperacz-Setup-3.0.0-x64.exe"
if (Test-Path $SetupExe) {
    $Hash = (Get-FileHash $SetupExe -Algorithm SHA256).Hash.ToLower()
    "$Hash *Szperacz-Setup-3.0.0-x64.exe" | Out-File -FilePath "$SetupExe.sha256" -Encoding ascii
    Write-Host "SHA-256 instalatora: $Hash" -ForegroundColor Cyan
}

Write-Host "Gotowe! Instalator Szperacz-Setup-3.0.0-x64.exe oraz suma kontrolna .sha256 znajduja sie w folderze dist." -ForegroundColor Green
