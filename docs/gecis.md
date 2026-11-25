# Geçiş: Windows (Delphi + MSSQL + IIS) → Linux (10.58.27.111, sonra .158)

Hedef: Windows sunucu 10.58.27.158 kapanır, Linux onun IP'sini alır. Güvenlik duvarı/NAT (46.221.44.215 → .158: 80, 443,
6080 UDP/TCP) ve DNS (takip, m, c.karmobil.com) değişmez. Cihazlar c.karmobil.com:6080'e bağlanmaya devam eder.

Linux'ta hazır (yayin/linux, `sudo bash kur.sh`): web servisi (karmobil-web, 127.0.0.1:5280, Nginx 80 → takip/m.karmobil.com),
gateway servisi kurulu ama kapalı (karmobil-gateway: Aktif, eski tablolar PostgreSQL, alarm e-postası açık), adres haritası.

## Önce (bir gün önceden)
- Son paket kurulu: geliştirme bilgisayarında `yayin\linux\paketle.ps1`, paketi `~/kurulum`'a açıp `sudo bash kur.sh`.
- `eski_yetki.sql` güncel hali çalıştırılmış (gateway kullanıcısının izinleri).
- Linux'ta site denenmiş (http, Host takip.karmobil.com): giriş, harita, geçmiş, raporlar.

## Geçiş gecesi (az trafikli saat; cihaz kesintisi ~5 dk, site ~10 dk)
Windows sunucuda (yönetici):
1. IIS'te `yeni.karmobil.com` (takip, 443) ve `m.karmobil.com` sitelerini durdurun (siteye yazma kesilsin).
Linux'ta (SSH):
2. Son aktarım (~1 dk): `~/aktarim/calistir.sh fark 2`, `tail -f ~/aktarim/aktarim.log` → "bitti" satırları.
3. Kimlik sayaçları: `cd ~/eski_sema && sudo -u postgres psql -d karmobil -v ON_ERROR_STOP=1 -q < eski_kimlik.sql && echo BITTI`
Windows'ta:
4. Delphi gateway programını ve `KarmobilGateway` servisini durdurun, sunucuyu **kapatın**.
Linux'ta (VM konsolundan; IP değişince SSH kopar):
5. `cd ~/kurulum && sudo bash gecis.sh` → IP .158, PostgreSQL dinleme adresi, gateway başlar, Let's Encrypt sertifikası.

## Kontrol (ilk 10 dakika)
- https://takip.karmobil.com açılıyor, giriş yapılıyor (yeni anahtar: herkes bir kez yeniden girer).
- `curl -s http://127.0.0.1:8090/api/durum`: `kaynak` = "Aktif", `aktif.udp + aktif.tcp` birkaç dakikada ~90'a çıkar,
  `veritabani.hata` ve `alarm.hata` boş.
- Haritada araçlar güncelleniyor; test aracında (27 ASY 91) "anlık konum" → `komutKuyrugu.gonderilen` artar.
- Mobil uygulama: giriş, araçlar, rapor.
- Günlükler: `journalctl -u karmobil-gateway -f`, `journalctl -u karmobil-web -f`.

## Geri dönüş
1. Linux: `sudo systemctl disable --now karmobil-gateway`, IP'yi geri alın
   (`sudo cp /root/00-installer-config.yaml.gecis-oncesi /etc/netplan/00-installer-config.yaml && sudo netplan apply`,
   postgresql.conf'ta listen_addresses .111).
2. Windows'u açın; IIS sitelerini ve Delphi'yi başlatın. Aradaki konumlar yalnız PostgreSQL'de kalır.

## Sonra
- `aktarim` girişi ve MSSQL bağlantı bilgileri silinir; Windows sunucu bir süre kapalı bekletilir.
- Eski tabloların `eski` şemasından `public`'e alınması ayrı bir gün (kod search_path ile ikisini de bulur).
- eski.karmobil.com:4443 (eski ASP site) ve 88 portu taşınmadı.

## Bilinen eksik
- Cihaz programlama: PD (dururken gönderim) ve TCP biçimi yakalanmadı (son kullanım 2023): gönderilmez, kuyrukta bekler
  (`komutKuyrugu.bilinmeyen`).
- Motor blokajı (CIKIS4): Karmobil cihazında biçimi yakalanmadı; blokaj donanımı tanımlı araç yok.
- Sürücü kartı (VI → clients.SOFOR) yeni gateway'de işlenmiyor.
