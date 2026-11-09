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

## Cihaz protokolü (paket kaydından, 2026-11-09 12:05-12:35, 5.135 paket)
`netsh trace` kaydı (ETL) `Get-WinEvent` ile okundu; Microsoft-Windows-NDIS-PacketCapture olay 1001, EventPayload: 12 bayt başlık + Ethernet çerçevesi.

Metin tabanlı, her iki taşımada aynı:
```
02 | NNNN | 01 | KOD | 0A | SIRA | 0A 0A | CIHAZID(10) | 0A | alan1 1D alan2 1D ... | son
```
- `NNNN`: 4 haneli, kendisinden sonraki bayt sayısı (toplam - 5).
- Son: UDP'de `0D`, TCP'de `!`.
- Sunucudan cihaza 20 dakikada hiç veri gitmedi (onay/ACK yok; yalnız cihazkomut varken komut gider).
- Kaynak IP konumlar.IPADRESS'e yazılıyor.

Kodlar (20 dk): VZ 1769, VC 1701, HG 439, VD 312, VM 159, GC 116, VR 114, GB 104, VA 59, OC 57, VN 39, VV 23, VH 23, G1 22, SR 22, VS 19, G2 14, AT 10, AV 5, AH 4, VK 1.

Örnek paketler:
```
VC: <02>0019<01>VC<0A>0<0A><0A>1075385896<0A><0D>                                (yaşıyorum sinyali)
VZ: <02>0088<01>VZ<0A>421<0A><0A>1073816207<0A>04041.3414E<1D>3750.7033N<1D>0.03<1D>091126090534<1D>292.90<1D>16<1D>25429.42<1D>528.9<1D>0<0D>
HG: <02>0042<01>HG<0A>121<0A><0A>5027588395<0A>6<1D>0.000000<1D>0.000000<1D>0<0D>
GB: <02>0029<01>GB<0A>41<0A><0A>4053311836<0A>4005<1D>75<1D>1!
VD: <02>0087<01>VD<0A>110<0A><0A>9048582787<0A>03645.4119E<1D>3725.1862N<1D>0.02<1D>091126090541<1D>213.75<1D>09<1D>12624.099<1D>659<1D>0!
```

Konum paketi (VZ/VD/VM/VR...) alanları, konumlar satırıyla doğrulandı (1073816843, TRANSNO 55-59):
| # | Örnek | konumlar | Dönüşüm |
|---|---|---|---|
| 1 | 04039.8123E | X 40.6635 | DDDMM.MMMM → DDD + MM.MMMM/60 (W ise eksi) |
| 2 | 3750.6702N | Y 37.8445 | DDMM.MMMM → DD + MM.MMMM/60 (S ise eksi) |
| 3 | 17.19 | HIZ 31 | knot × 1,852, tam sayıya kesilir |
| 4 | 091126090534 | TARIH | ggAAyySSddss UTC + TIMEDF (3 saat) |
| 5 | 1.05 | YON 1 | tam sayı |
| 6 | 14 | - | uydu sayısı (UYDUFILTRE için) |
| 7 | 36500.65 | MESAFE 36501000 | km → m (tetikleyici 1000'e yuvarlar) |
| 8 | 542.4 | - | yükseklik (tahmin) |
| 9 | 1 | KONTAK | 0/1 |
| - | SIRA | TRANSNO | |

Kontak kapalı ve hareketsiz (hız ~0) paketlerin bir kısmı konumlar'a yazılmıyor (KONTAKFILTRE / XYFILTRE). HG, GB, GC, OC, SR, VA, VN, VV kodlarının alan anlamları ve filtre kuralları kayıttaki paketler konumlar/clients ile tek tek karşılaştırılarak çıkarılacak (kayıt: `Gateway/gw.etl`).
