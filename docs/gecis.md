# Eski gateway'i kapatma (Delphi → yeni gateway)

Yeni gateway 2026-11-09'dan beri pasif (yalnız dinleyerek) çalışıyor; veri, adres ve alarm eskisiyle karşılaştırıldı.
Kapatma günü yeni gateway 6080 portunu kendisi dinler, cihazlara yanıt ve komut gönderir.

## Önce (bir gün önceden)
- Sitenin ve gateway'in son paketleri kurulu olmalı. Gateway izleme sayfasında (http://10.58.27.158:8090/api/durum)
  `alarm.bildirim`, `komutKuyrugu.uyandirilan` alanları görünüyorsa sürüm doğru.
- Database Mail (`alarmats` profili) kurulu ve açık: `yayin/dbmail-kur.sql`.

## Kapatma (sunucu 10.58.27.158, yönetici olarak)
1. `C:\KarmobilGateway\appsettings.Production.json` içinde `Gateway` bölümü:
   ```json
   "Kaynak": "Aktif",
   "AlarmBildirim": true
   ```
2. SQL Server Agent'ta şu işleri devre dışı bırakın (silmeyin, geri dönüş için):
   - `checkalarms` (alarm kaydı + e-posta/SMS; artık gateway yapıyor, açık kalırsa e-postalar çift gider)
   - `fix` (fixSK + uyandir; artık gateway 30 dk'da bir yapıyor)
3. Delphi gateway programını kapatın (6080 portunu bıraksın).
4. `KarmobilGateway` servisini yeniden başlatın: `Restart-Service KarmobilGateway`.

## Kontrol (ilk 10 dakika)
http://10.58.27.158:8090/api/durum:
- `kaynak` = "Aktif", `aktif.udp + aktif.tcp` birkaç dakika içinde ~90'a çıkmalı (pasifteki sayı).
- `veritabani.bekleyen` ≈ 0, `veritabani.hata` boş.
- `komutKuyrugu.gonderilen` sitede "anlık konum" düğmesine basınca artmalı (test aracı).
- `alarm.hata` boş. E-posta yalnız sitede alarm alıcısı tanımlı araçlara gider (şu an tanımlı alıcı yok).
- Sitede haritada araçlar güncelleniyor, geçmiş ve raporlar bugünü gösteriyor.

## Geri dönüş
1. `Kaynak` = "Pasif", `AlarmBildirim` = false; servisi yeniden başlatın.
2. Delphi gateway'i açın.
3. `checkalarms` ve `fix` işlerini yeniden etkinleştirin.

## Bilinen eksik
- Hız sınırı (PH), cihaz ayarları (PD, PZ, PM), çıkış/motor kilidi (CIKIS4) komutlarının cihaza giden biçimi bilinmiyor:
  gönderilmez, kuyrukta bekler (`komutKuyrugu.bilinmeyen`). Kapatmadan önce siteden birer kez gönderilirse pasif dinleyici
  biçimi yakalar (`/api/giden`), eklenir.
