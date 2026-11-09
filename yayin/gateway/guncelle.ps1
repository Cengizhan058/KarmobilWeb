# Yeni gateway güncellemesi: KarmobilGateway.zip'i C:\KarmobilGateway içine kopyalayın, guncelle.cmd'yi yönetici olarak çalıştırın.
# Servisi durdurur, zip'i aynı klasöre açar (üzerine yazar), servisi başlatır, zip'i siler. Windows Server 2012 (PowerShell 3+) uyumlu.
$ErrorActionPreference = 'Stop'
$klasor = 'C:\KarmobilGateway'
$zip = Join-Path $klasor 'KarmobilGateway.zip'
$servis = 'KarmobilGateway'
if (-not (Test-Path $zip)) { Write-Host "Bulunamadi: $zip"; exit 1 }

Write-Host 'Servis durduruluyor...'
Stop-Service $servis -Force
Start-Sleep -Seconds 3

Write-Host 'Dosyalar aciliyor...'
$kabuk = New-Object -ComObject Shell.Application
$kabuk.Namespace($klasor).CopyHere($kabuk.Namespace($zip).Items(), 0x14)   # 0x10 hepsine evet + 0x04 ilerleme penceresi yok
Start-Sleep -Seconds 2
Remove-Item $zip -Force

Write-Host 'Servis baslatiliyor...'
Start-Service $servis
Start-Sleep -Seconds 5
Get-Service $servis | Format-Table Status, Name, DisplayName -AutoSize
Write-Host 'Izleme sayfasi: http://10.58.27.158:8090'
