# Linux paketi: yayin\cikti\linux\ (web, gateway, kur.sh, servis ve nginx dosyaları) + karmobil-linux.tar.gz
# Uygulamalar linux-x64 self-contained (sunucuya .NET kurulmaz). Parola/anahtar pakete GİRMEZ (sunucuda /etc/karmobil/*.env).
$ErrorActionPreference = 'Stop'
$kok = Resolve-Path "$PSScriptRoot\..\.."
$cikti = "$kok\yayin\cikti\linux"
if (Test-Path $cikti) { Remove-Item $cikti -Recurse -Force }

Write-Host '1/4 Arayuz derleniyor...'
Push-Location "$kok\web"
try { npm run build; if ($LASTEXITCODE -ne 0) { throw 'Arayuz derlenemedi.' } } finally { Pop-Location }

Write-Host '2/4 API (linux-x64)...'
dotnet publish "$kok\api\Karmobil.Api.csproj" -c Release -r linux-x64 --self-contained true -o "$cikti\web" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'API yayinlanamadi.' }
Get-ChildItem "$cikti\web" -Filter 'appsettings.*.json' | Remove-Item -Force
Copy-Item "$kok\web\dist" "$cikti\web\wwwroot" -Recurse

Write-Host '3/4 Gateway (linux-x64)...'
dotnet publish "$kok\Karmobil.Gateway\Karmobil.Gateway.csproj" -c Release -r linux-x64 --self-contained true -o "$cikti\gateway" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Gateway yayinlanamadi.' }
Get-ChildItem "$cikti\gateway" -Filter 'appsettings.*.json' | Remove-Item -Force

Write-Host '4/4 Kurulum dosyalari...'
foreach ($f in 'kur.sh', 'sertifika.sh', 'karmobil-web.service', 'karmobil-gateway.service', 'karmobil.nginx') {
    # Linux satır sonu (CRLF bash'i bozar)
    $m = [IO.File]::ReadAllText("$PSScriptRoot\$f") -replace "`r`n", "`n"
    [IO.File]::WriteAllText("$cikti\$f", $m, (New-Object Text.UTF8Encoding $false))
}
$tar = "$kok\yayin\cikti\karmobil-linux.tar.gz"
if (Test-Path $tar) { Remove-Item $tar -Force }
tar -czf $tar -C $cikti .
if ($LASTEXITCODE -ne 0) { throw 'tar olusturulamadi.' }
"Hazir: $tar ($([math]::Round((Get-Item $tar).Length / 1MB, 1)) MB)"
