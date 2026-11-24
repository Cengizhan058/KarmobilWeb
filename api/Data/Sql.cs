namespace Karmobil.Api.Data;

/// <summary>
/// Tüm SQL metinleri. Tablo/kolon adları eski şemadan gelir (bkz. docs/veritabani-semasi.md);
/// davranış eski ASP dosyalarıyla aynı tutulur (login.asp, logincheck.asp, data/conn3.asp).
/// </summary>
public static class Sql
{
    // login.asp: USERNAME LIKE ... AND PASSWORD = ... (şifreler düz metin).
    // LIKE joker karakter açığı yaratmasın diye burada eşitlik kullanılır. Eski MSSQL harmanlaması büyük/küçük harf
    // duyarsızdı (kullanıcı adı ve şifre); aynı davranış lower() ile korunur.
    public const string KullaniciGiris = """
        SELECT ID, USERNAME, PASSWORD, USERLEVEL, YACT,
               COALESCE(YA,0) AS YA, COALESCE(YW,0) AS YW, COALESCE(YG,0) AS YG,
               COALESCE(YR,0) AS YR, COALESCE(YP,0) AS YP, COALESCE(YH,0) AS YH
        FROM users
        WHERE lower(USERNAME) = lower(@kullaniciAdi) AND lower(PASSWORD) = lower(@sifre)
        LIMIT 2
        """;

    public const string OturumKullaniciBul = """
        SELECT ID, USERNAME, ADI_SOYADI, USERLEVEL, FIRMAKODU, YACT, ADMINRIGHTS,
               COALESCE(YA,0) AS YA, COALESCE(YW,0) AS YW, COALESCE(YG,0) AS YG, COALESCE(YR,0) AS YR,
               COALESCE(YP,0) AS YP, COALESCE(YH,0) AS YH, COALESCE(YC,0) AS YC,
               COALESCE(SUPERVISOR,0) AS SUPERVISOR, COALESCE(USERLIMIT,0) AS USERLIMIT,
               COALESCE(AKILLIBLOKE,0) AS AKILLIBLOKE,
               CASE WHEN EXISTS (SELECT 1 FROM userclients uc JOIN clients c ON c.ID = uc.CLIENTID
                                 WHERE uc.USERID = users.ID AND c.STATUS = 1 AND c.FMS = 1) THEN 1 ELSE 0 END AS FMSVAR,
               CASE WHEN EXISTS (SELECT 1 FROM userclients uc JOIN clients c ON c.ID = uc.CLIENTID
                                 WHERE uc.USERID = users.ID AND c.STATUS = 1 AND COALESCE(LTRIM(RTRIM(c.DVRIPNO)), '') NOT IN ('', '1.1.1.1')) THEN 1 ELSE 0 END AS DVRVAR,
               MAPX1, MAPY1, MAPX2, MAPY2, TEMA,
               COALESCE(GORUNUM,0) AS GORUNUM, COALESCE(ARACLARIGRUPLA,0) AS ARACLARIGRUPLA, COALESCE(KOPUKLARIFILTRE,0) AS KOPUKLARIFILTRE
        FROM users
        WHERE ID = @id
        """;

    // Kullanıcının erişebildiği araçlar: userclients + usermobiles (data/_jsondata.asp ile aynı küme).
    private const string KullaniciAraclari = """
        c.STATUS = 1 AND c.ID IN (
            SELECT CLIENTID FROM userclients WHERE USERID = @kullaniciId
            UNION SELECT CLIENTID FROM usermobiles WHERE USERID = @kullaniciId)
        """;

    // data/_jsondata.asp: canlı konum + durum. Durum kuralı aynı:
    // son sinyal (KONTROLTARIH) 24 dakikadan eskiyse "Veri Yok", hız < 5 ise kontağa göre Rölanti/Park.
    public const string AracKonumlari = $"""
        SELECT c.ID, c.CIHAZID, c.PLAKA, c.DEVICE_TYPE, UPPER(c.CIHAZTIPI) AS CIHAZTIPI,
               gp_filoIds(c.ID) AS FILO_IDS,
               CASE WHEN ABS(datediff('minute', c.KONTROLTARIH, GETDATE())) > 24 THEN 'VeriYok'
                    WHEN c.CURRENTSPEED < 5 THEN CASE WHEN c.KONTAK = '1' THEN 'Rolanti' ELSE 'Park' END
                    ELSE 'Hareketli' END AS DURUM,
               c.KONTAK, c.SKY AS LAT, c.SKX AS LON, c.CURRENTSPEED AS HIZ, c.SKYON AS YON,
               c.GPSHATA, c.SKBATTERY AS BATARYA, c.ISI,
               surucuBul(@kullaniciId, c.SOFOR) AS SURUCU,
               c.SKTARIH AS GPS_TARIH, c.KONTROLTARIH AS SINYAL_TARIH,
               datediff('hour', c.KONTROLTARIH, GETDATE()) AS SINYAL_YASI_SAAT,
               c.SKKONUM AS ADRES, c.SKRAPORKODU AS RAPOR_KODU, c.SKALARM AS ALARM,
               c.DVRIPNO, c.MOTOR, c.ICON, c.ISITCHARGING,
               kadranKm(c.CIHAZID) AS KADRAN_KM, gunlukMesafe(c.CIHAZID) AS GUNLUK_KM
        FROM clients c
        WHERE {KullaniciAraclari}
          AND (@grupId::int IS NULL OR c.ID IN (SELECT CLIENTID FROM groupmembers WHERE GROUPID = @grupId::int))
        ORDER BY c.PLAKA
        """;

    // data/_getClientDetail.asp + _getClients.asp (Açıklama = EHLIYETNO, eski bilgi ekranıyla aynı).
    public const string AracDetay = $"""
        SELECT c.ID, c.CIHAZID, c.PLAKA, UPPER(c.CIHAZTIPI) AS CIHAZTIPI, c.CONNTYPE, c.SERVERIP, c.IPNO,
               c.GSM, c.IMEINO, c.ARACSAHIBI, c.ARACCINSI, c.ARACMARKASI, c.ARACTIPI, c.EHLIYETNO AS ACIKLAMA,
               c.DVRIPNO, c.MOTOR, c.SKBATTERY, c.KONTAK, c.LASTSTOP, c.SKKONUM, c.MAXHIZ,
               datediff('minute', c.LASTSTOP, GETDATE()) AS PARK_DAKIKA,
               c.ILKSINYALTARIH, c.KAYITTARIHI
        FROM clients c
        WHERE c.ID = @aracId AND {KullaniciAraclari}
        """;

    // _aracDetay.asp: günlük mesafe (bugün 00:00'dan şimdiye).
    public const string GunlukMesafe = "SELECT mesafeHesapla(@cihazId, @ilk, @son) AS MESAFE";

    // _aracDetay.asp: son kontak açma (G2) son 24 saatte; kontak kapalıysa son duruştan önceki.
    public const string SonKontakAcma = """
        SELECT TARIH, KONUM FROM konumlar
        WHERE CIHAZID = @cihazId AND RAPORKODU = 'G2'
          AND TARIH > getdate() - interval '24 hours'
          AND (@sinir::timestamp IS NULL OR TARIH <= @sinir::timestamp)
        ORDER BY TARIH DESC LIMIT 1
        """;

    // _aracDetay.asp: son alarm (son 24 saat).
    public const string SonAlarm = """
        SELECT TARIH, KONUM, ALARM FROM konumlar
        WHERE CIHAZID = @cihazId AND RAPORKODU IN ('AA','AH','XD','XH','XR','BA','XE')
          AND TARIH > getdate() - interval '24 hours'
        ORDER BY TARIH DESC LIMIT 1
        """;

    // data/_prcAnlikKonum.asp ile aynı: gateway cihazkomut'taki SK kaydını görüp cihaza konum isteği yollar.
    // Cihaz IP'si 0.0.0.0 ya da HATA=9 ise komut yazılmaz (eski davranış).
    public const string AnlikKonumIste = """
        WITH uygun AS (
            SELECT 1 FROM clients WHERE STATUS = 1 AND CIHAZID = @cihazId::text AND IPNO <> '0.0.0.0' AND COALESCE(HATA,'') <> '9' LIMIT 1),
        guncellenen AS (
            UPDATE cihazkomut SET TARIH = getdate(), STATUS = 0
            WHERE CIHAZID = @cihazId::text AND KOMUT = 'SK' AND EXISTS (SELECT 1 FROM uygun)
            RETURNING 1),
        eklenen AS (
            INSERT INTO cihazkomut (CIHAZID, KOMUT, STR1, STR2, TARIH, STATUS)
            SELECT @cihazId::text, 'SK', '-', '-', getdate(), 0
            WHERE EXISTS (SELECT 1 FROM uygun) AND NOT EXISTS (SELECT 1 FROM cihazkomut WHERE CIHAZID = @cihazId::text AND KOMUT = 'SK')
            RETURNING 1)
        SELECT CASE WHEN EXISTS (SELECT 1 FROM uygun) THEN 1 ELSE 0 END
        """;

    // Görünüm tercihleri: eski sitedeki _setClientView.asp (GORUNUM) ve _prcSetOption.asp
    // (ARACLARIGRUPLA, KOPUKLARIFILTRE) ile aynı alanlar; yalnızca oturumdaki kullanıcının kaydı.
    // NULL gelen parametre o alanı değiştirmez.
    public const string GorunumKaydet = """
        UPDATE users SET
            GORUNUM = COALESCE(@gorunum, GORUNUM),
            ARACLARIGRUPLA = COALESCE(@grupla, ARACLARIGRUPLA),
            KOPUKLARIFILTRE = COALESCE(@arizaliGizle, KOPUKLARIFILTRE)
        WHERE ID = @id
        """;

    // data/_raporKonum.asp: geçmiş konumlar (eski reportPosNewKadranNoPoi / reportPosNewKadran yordamlarının gövdesi).
    // kadranm = (konum sayacı - kadran girildiğindeki sayaç) / 1000 + girilen kadran km. Tarihler 'yyyy-MM-dd HH:mm:ss', uçlar hariç.
    private const string GecmisGovde = """
        k.ID, k.CIHAZID, k.X, k.Y, k.TARIH, k.HIZ, k.KONTAK, k.YON, k.MESAFE, k.RAPORKODU, k.alarm, k.SITUATIONS, k.ISI,
               c.ID AS CLID, c.PLAKA,
               COALESCE(round(((k.MESAFE - (SELECT MESAFE FROM kadran WHERE CIHAZID = c.CIHAZID LIMIT 1)) / 1000)::numeric, 0) + c.KADRAN_KM, 0) AS kadranm
        FROM clients c JOIN konumlar k ON k.CIHAZID = c.CIHAZID
        WHERE c.STATUS = 1 AND c.CIHAZID = @cihazId::text AND k.TARIH > @t1::timestamp AND k.TARIH < @t2::timestamp
          AND k.RAPORKODU <> 'VK' AND k.RAPORKODU <> 'AT'
        ORDER BY k.TARIH
        """;
    public const string GecmisKonumlar = "SELECT COALESCE(k.KONUM, '') AS konumx, " + GecmisGovde;
    public const string GecmisKonumlarPoi = "SELECT concat(checkPOI(@kullaniciId, k.X, k.Y), ' ', k.KONUM) AS konumx, " + GecmisGovde;

    // Cihazın bağlantı kopukken belleğe alıp sonradan toplu gönderdiği kayıtlar (TRANSNO 999); eski gateway bunlara GPS saati yazar.
    public const string GecmisKayitliIdler = "SELECT ID FROM konumlar WHERE CIHAZID = @cihazId AND TARIH >= @t1 AND TARIH <= @t2 AND TRANSNO = 999";

    // data/_prcToplamMesafe.asp
    public const string AralikMesafe = "SELECT mesafeHesapla(@cihazId, @t1, @t2) AS MESAFE";

    // _raporKonum.asp: VI (kart okutma) kaydında SITUATIONS alanı sürücü kartıdır.
    public const string SurucuBul = "SELECT surucuBul(@kullaniciId, @kart) AS SURUCU";

    // data/_getFleets.asp
    public const string Gruplar = """
        SELECT ID, GROUPNAME, PARENTID FROM groups
        WHERE USERID = @kullaniciId ORDER BY GROUPNAME
        """;

    public const string OkunmamisMesajSayisi = """
        SELECT COUNT(*) FROM mesajlar WHERE KIME = @kullaniciId AND durum = '0'
        """;

    // data/conn3.asp: bayi kodu sabit "karmobil".
    public const string BayiBilgisi = """
        SELECT BID, TITLE, LOGO, FIRMAKODU, DESTEKTEL, DESTEKWEB
        FROM bayiler
        WHERE STATUS = 1 AND BID = @bid
        LIMIT 1
        """;
}
