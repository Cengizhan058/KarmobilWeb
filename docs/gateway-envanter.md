# Gateway envanteri (2026-11-09)

Kaynak: `Gateway/` klasöründeki çalışan programlar (kaynak kod yok), .ini dosyaları, hata günlüğü ve veritabanı (salt okunur sorgular).

## Programlar
| Program | Tarih | Not |
|---|---|---|
| BiosUDP_XE5v26.exe | 2022-11 | UDP, güncel sürüm (ERRORLOG açık) |
| BiosXE5TCPv2.exe | 2022-01 | TCP, güncel sürüm |
| BiosXE5TCP.exe, BiosXE5TCPv3.exe, BiosUDP_XE5v2.exe, BiosUDP_XE5v26_.exe | 2016-2021 | eski sürümler |

Delphi XE5, ODBC (`driver={SQL Server}`), `sa` ile `127.0.0.1` → gateway veritabanı sunucusunun (ARACTAKIP, 10.58.27.158) kendisinde çalışıyor.

## Ayarlar (.ini)
- `PORTS#6080` (TCP ve UDP), `TIMEDF#03:00:00` (cihaz saati UTC, +3 saat), `MULTITHREAD#1`, `BUFFERSIZE#250`
- `HARITA#LOCAL` + `Map/default.map` (927 MB): adres (KONUM) yerel haritadan bulunuyor; ayrıca `dbo.ulkebul(...)` çağrılıyor.
- `COMMANDTODEVICE#1`, `KONTAKFILTRE#1`, `XYFILTRE#1`, `UYDUFILTRE#0`, `LBS#0`, `LISANS#...`

## Veritabanına yaptıkları (exe içindeki SQL metinleri)
- `INSERT INTO konumlar (CIHAZID, CLIENTID, X, Y, TARIH, HIZ, KONUM, KONTAK, IPADRESS, YON, MESAFE, RAPORKODU, ALARM, SITUATIONS, ISI, TRANSNO[, STATUS])`
- `clients` güncellemeleri: IPNO, HATA, CONNTYPE, CONNEND, MOTOR, GSM, SKBATTERY, KAPI_IO, SOFOR, GPSHATA, SKKONUM, VCCOUNT
- `clientsRfid` ekle/sil, `surucurapor` ekle (sürücü kimliği)
- Komutlar: `cihazkomut` (STATUS=0, son 6 dk içinde sinyal veren, HATA uygun, CIHAZID 10 hane) okunur, cihaza gönderilir, `STATUS=1` yapılır.
- SQL metin birleştirmeyle kuruluyor (parametre yok): günlükteki 75 "Incorrect syntax near" hatası buradan.

## Veritabanındaki iş kuralları (gateway değil, tetikleyiciler)
- `sk_guncelleee` (konumlar AFTER INSERT): clients son konum alanları (SK*, CURRENTSPEED, LASTSTOP, MAXHIZ, SOFOR, ILKSINYALTARIH), `mesafe` günlük tablosu, G2/G1 ile `seferozet`.
- Diğer tetikleyiciler: clients_update, clients_del, cihazkomut_loging, konumaEkle (gsmpositions), sms_insert, firmalar_update, trg_fngr_ins.
- Sonuç: yeni gateway aynı `konumlar` INSERT'ünü yaparsa raporlar/sefer/mesafe aynen çalışır.

## Yük
- Aktif cihaz: UDP 228 (son 30 dk'da 74), TCP 90 (13). CIHAZTIPI alanı boş.
- Son 1 saatte ~5.500 konum satırı (~1,5/sn). En çok VZ, sonra VM, VR, VD, G1/G2, VH, VS, AH.

## Hata günlüğü (BiosUDP_XE5v26.log, 2025-11 → 2026-11)
- 44.243 "Socket Error # 10054 Connection reset by peer"
- 1.989 ODBC "Query timeout expired"
- 75 "Incorrect syntax near"

## Eksik: cihaz protokolü
Paket biçimi exe içinde düz metin değil. Gerekli: protokol belgesi (cihaz üreticisi) ya da sunucuda 6080 portunun kısa bir paket kaydı.
