# Yeni gateway kurulum paketini üretir: yayin\cikti\KarmobilGateway (+ .zip).
# Bağlantı bilgisini geliştirme gizli ayarlarından (user-secrets) alıp appsettings.Production.json'a yazar; ekrana basmaz.
$ErrorActionPreference = 'Stop'
$kok = Resolve-Path "$PSScriptRoot\..\.."
$proje = "$kok\Karmobil.Gateway"
$cikti = "$kok\yayin\cikti\KarmobilGateway"

if (Test-Path $cikti) { Remove-Item $cikti -Recurse -Force }
dotnet publish $proje -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $cikti -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız.' }

$gizli = (dotnet user-secrets list --project $proje) | Where-Object { $_ -like 'ConnectionStrings:Postgres = *' }
if (-not $gizli) { throw 'user-secrets içinde ConnectionStrings:Postgres yok.' }
$baglanti = $gizli.Substring('ConnectionStrings:Postgres = '.Length)
$baglantilar = [ordered]@{ Postgres = $baglanti }
# Alarm servisi MSSQL'den alarm ayarlarını okur (yalnız okuma); tanımlı değilse alarm servisi kapalı kalır.
$mssql = (dotnet user-secrets list --project $proje) | Where-Object { $_ -like 'ConnectionStrings:Karmobil = *' }
if ($mssql) { $baglantilar.Karmobil = $mssql.Substring('ConnectionStrings:Karmobil = '.Length) } else { Write-Host 'Uyari: ConnectionStrings:Karmobil yok, alarm servisi kapali olacak.' }
$ayar = [ordered]@{
    ConnectionStrings = $baglantilar
    Gateway = @{ Kaynak = 'Pasif'; Port = 6080; ArayuzIp = '10.58.27.158' }
}
$ayar | ConvertTo-Json -Depth 4 | Set-Content "$cikti\appsettings.Production.json" -Encoding UTF8

Copy-Item "$PSScriptRoot\kur.ps1", "$PSScriptRoot\kur.cmd", "$PSScriptRoot\kaldir.cmd", "$PSScriptRoot\guncelle.ps1", "$PSScriptRoot\guncelle.cmd" $cikti
@"
Karmobil yeni gateway - kurulum (ARACTAKIP, 10.58.27.158)

1. Bu klasoru sunucuya kopyalayin (or. C:\kurulum\KarmobilGateway).
2. kur.cmd dosyasina sag tiklayip 'Run as administrator' ile calistirin.
3. Ekranda servis 'Running' gorunmeli.

Kaldirmak icin: kaldir.cmd (yonetici olarak).
Guncelleme: KarmobilGateway.zip'i C:\KarmobilGateway icine kopyalayin, guncelle.cmd'yi yonetici olarak calistirin.
appsettings.Production.json veritabani parolasini icerir; paylasmayin.
"@ | Set-Content "$cikti\BENIOKU.txt" -Encoding UTF8

$zip = "$kok\yayin\cikti\KarmobilGateway.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$cikti\*" -DestinationPath $zip
"Hazir: $cikti  ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB zip)"
