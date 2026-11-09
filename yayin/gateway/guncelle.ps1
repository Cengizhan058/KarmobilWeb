# Yeni gateway güncellemesi: KarmobilGateway.zip'i C:\KarmobilGateway içine kopyalayın, guncelle.cmd'yi yönetici olarak çalıştırın.
# Servisi durdurur, zip'i aynı klasöre açar (üzerine yazar), servisi başlatır, zip'i siler. Windows Server 2012 (PowerShell 3+, .NET 4.5) uyumlu.
$ErrorActionPreference = 'Stop'
$klasor = 'C:\KarmobilGateway'
$zip = Join-Path $klasor 'KarmobilGateway.zip'
$servis = 'KarmobilGateway'
if (-not (Test-Path $zip)) { Write-Host "Bulunamadi: $zip"; exit 1 }

Write-Host 'Servis durduruluyor...'
Stop-Service $servis -Force
(Get-Service $servis).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
Start-Sleep -Seconds 2

Write-Host 'Dosyalar aciliyor...'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$arsiv = [System.IO.Compression.ZipFile]::OpenRead($zip)
$sayi = 0
try {
    foreach ($oge in $arsiv.Entries) {
        $hedef = Join-Path $klasor $oge.FullName
        if ($oge.FullName.EndsWith('/') -or $oge.FullName.EndsWith('\')) { New-Item -ItemType Directory -Force $hedef | Out-Null; continue }
        $dizin = Split-Path -Parent $hedef
        if (-not (Test-Path $dizin)) { New-Item -ItemType Directory -Force $dizin | Out-Null }
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($oge, $hedef, $true)
        $sayi++
    }
} finally { $arsiv.Dispose() }
Write-Host "$sayi dosya yazildi."
Remove-Item $zip -Force

Write-Host 'Servis baslatiliyor...'
Start-Service $servis
Start-Sleep -Seconds 5
Get-Service $servis | Format-Table Status, Name, DisplayName -AutoSize
Write-Host 'Izleme sayfasi: http://10.58.27.158:8090'
