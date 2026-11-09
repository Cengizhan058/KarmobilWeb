# Karmobil yeni gateway kurulumu (ARACTAKIP, 10.58.27.158). Yönetici olarak: kur.cmd
# Pasif çalışır: 6080 trafiğinin kopyasını okur, PostgreSQL'e (10.58.27.111) yazar. Delphi gateway'e dokunmaz.
# Tekrar çalıştırılabilir (güncelleme): servisi durdurur, dosyaları yeniler, yeniden başlatır.
$ErrorActionPreference = 'Stop'
$hedef = 'C:\KarmobilGateway'
$servis = 'KarmobilGateway'
$kaynak = Split-Path -Parent $MyInvocation.MyCommand.Path

if (Get-Service $servis -ErrorAction SilentlyContinue) {
    Write-Host 'Servis durduruluyor...'
    Stop-Service $servis -Force
    Start-Sleep -Seconds 2
}

if ((Resolve-Path $kaynak).Path.TrimEnd('\') -ieq $hedef) {
    Write-Host "Paket zaten $hedef icinde, kopyalama atlandi."
} else {
    Write-Host "Dosyalar kopyalaniyor: $hedef"
    New-Item -ItemType Directory -Force $hedef | Out-Null
    Get-ChildItem "$kaynak\*" -Exclude 'kur.ps1','kur.cmd','kaldir.cmd','BENIOKU.txt' | Copy-Item -Destination $hedef -Recurse -Force
}

if (-not (Get-Service $servis -ErrorAction SilentlyContinue)) {
    Write-Host 'Servis olusturuluyor...'
    & sc.exe create $servis binPath= "`"$hedef\Karmobil.Gateway.exe`"" start= auto DisplayName= "Karmobil Gateway (yeni, pasif)" | Out-Null
    & sc.exe description $servis "Cihaz trafiginin kopyasini okuyup PostgreSQL'e yazar. Delphi gateway'i etkilemez." | Out-Null
    & sc.exe failure $servis reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null
}

# Ham soket alımı için güvenlik duvarı izni (yalnız bu program, gelen yön).
& netsh advfirewall firewall delete rule name="Karmobil Gateway (yeni)" | Out-Null
& netsh advfirewall firewall add rule name="Karmobil Gateway (yeni)" dir=in action=allow program="$hedef\Karmobil.Gateway.exe" enable=yes | Out-Null

Write-Host 'Servis baslatiliyor...'
Start-Service $servis
Start-Sleep -Seconds 5
Get-Service $servis | Format-Table Status, Name, DisplayName -AutoSize
Write-Host 'Izleme sayfasi: http://10.58.27.158:8090  (sunucuda: http://localhost:8090)'
Write-Host 'Son olay gunlugu kayitlari:'
Get-EventLog -LogName Application -Source 'Karmobil.Gateway' -Newest 5 -ErrorAction SilentlyContinue | Format-Table TimeGenerated, EntryType, Message -AutoSize -Wrap
