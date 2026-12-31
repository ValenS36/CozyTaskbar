# Skrip build paket portabel win-x64 untuk Cozy Taskbar House.
# Menghasilkan folder rilis self-contained dan arsip .zip di dalam folder dist/.

param(
    [string]$Version = "0.2.0",
    [string]$Runtime = "win-x64",
    [switch]$SkipZip
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\CozyHouse.App\CozyHouse.App.csproj"
$distRoot = Join-Path $repoRoot "dist"
$packageName = "CozyTaskbarHouse-$Version-$Runtime-portable"
$publishDir = Join-Path $distRoot $packageName
$zipPath = Join-Path $distRoot "$packageName.zip"

if (-not (Test-Path $projectPath)) {
    throw "File proyek tidak ditemukan: $projectPath"
}

Write-Host "Membersihkan hasil build portabel sebelumnya..." -ForegroundColor Cyan
if (Test-Path $publishDir) {
    Remove-Item -Path $publishDir -Recurse -Force
}
if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host "Mempublish CozyHouse.App ($Runtime, self-contained, Release)..." -ForegroundColor Cyan
dotnet publish $projectPath `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $publishDir `
    --nologo

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish gagal dengan kode keluar $LASTEXITCODE."
}

# Catatan singkat untuk pengguna paket portabel.
$readmePath = Join-Path $publishDir "BACA_SAYA.txt"
@"
Cozy Taskbar House v$Version ($Runtime Portable)

Cara menjalankan:
1. Ekstrak seluruh folder ini ke lokasi pilihan Anda.
2. Jalankan CozyHouse.App.exe.
3. Ikon rumah kecil akan muncul di atas taskbar dan di system tray.

Data lokal pengguna (database, pengaturan, karakter custom, API key terenkripsi)
disimpan terpisah di: %AppData%\CozyTaskbarHouse\data\
"@ | Set-Content -Path $readmePath -Encoding UTF8

if (-not $SkipZip) {
    Write-Host "Membuat arsip zip: $zipPath" -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
    $zipSizeMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
    Write-Host "Selesai! Folder: $publishDir | Zip: $zipPath ($zipSizeMb MB)" -ForegroundColor Green
}
else {
    Write-Host "Selesai! Folder: $publishDir" -ForegroundColor Green
}
