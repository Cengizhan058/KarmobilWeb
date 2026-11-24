namespace Karmobil.Api.Data;

/// <summary>
/// Eski MSSQL rapor yordamlarının (reportPosAsc, reportAlarm...) PostgreSQL karşılıkları: yordam gövdeleri aynı süzgeç,
/// sıra ve kolonlarla sorgu olarak. Parametreler: @cihazId (cihaz kimliği ya da 'all'), @t1/@t2 ('yyyy-MM-dd HH:mm:ss'),
/// @kullaniciId. Yordamların BETWEEN (uçlar dahil) ya da &gt; / &lt; (uçlar hariç) seçimi korunur.
/// </summary>
public static class EskiRaporSql
{
    // reportPosAsc: aracın konumları, VK hariç, eskiden yeniye.
    public const string KonumlarArtan = """
        SELECT k.*, c.ID AS CLID, c.PLAKA
        FROM clients c JOIN konumlar k ON k.CIHAZID = c.CIHAZID
        WHERE c.CIHAZID = @cihazId::text AND k.TARIH BETWEEN @t1::timestamp AND @t2::timestamp AND k.RAPORKODU <> 'VK'
        ORDER BY k.TARIH
        """;

    // reportPosAscP (@uid > 0): tüm konumlar eskiden yeniye, konumx = POI + adres.
    public const string KonumlarArtanPoi = """
        SELECT k.*, concat(checkPOI(@kullaniciId, k.X, k.Y), ' ', k.KONUM) AS konumx, c.ID AS CLID, c.PLAKA
        FROM clients c JOIN konumlar k ON k.CIHAZID = c.CIHAZID
        WHERE c.CIHAZID = @cihazId::text AND k.TARIH BETWEEN @t1::timestamp AND @t2::timestamp
        ORDER BY k.TARIH
        """;

    // reportPos2 (@uid = 0): VK hariç, yeniden eskiye.
    public const string KonumlarAzalan = """
        SELECT k.*, c.ID AS CLID, c.PLAKA
        FROM clients c JOIN konumlar k ON k.CIHAZID = c.CIHAZID
        WHERE c.CIHAZID = @cihazId::text AND k.TARIH BETWEEN @t1::timestamp AND @t2::timestamp AND k.RAPORKODU <> 'VK'
        ORDER BY k.TARIH DESC
        """;

    // reportYolcuAsc: yolcu sayacı (G3) kayıtları, bellekten gönderilenler (TRANSNO 999) hariç.
    public const string Yolcu = """
        SELECT k.*, c.ID AS CLID, c.PLAKA
        FROM clients c JOIN konumlar k ON k.CIHAZID = c.CIHAZID
        WHERE c.CIHAZID = @cihazId::text AND k.TARIH BETWEEN @t1::timestamp AND @t2::timestamp
          AND k.RAPORKODU = 'G3' AND k.TRANSNO <> 999
        ORDER BY k.TARIH
        """;

    // reportActivity: kontak açık kayıtlardan ilk/son hareket, azami hız; mesafe (km), ihlal, rölanti/hareket süresi (dk).
    // mesafe.TARIH gün (date): MSSQL tarih metnini güne çevirip karşılaştırıyordu, burada da gün olarak.
    // Kontak açık kayıt yoksa satır dönmez.
    public const string Aktivite = """
        SELECT CIHAZID, max(TARIH) AS sonhareket, min(TARIH) AS ilkhareket,
               mesafeHesapla(@cihazId::text, @t1::timestamp, @t2::timestamp) / 1000 AS mesafe, max(HIZ) AS maxhiz,
               (SELECT sum(HIZIHLALSAY) FROM mesafe
                WHERE TARIH BETWEEN @t1::date AND @t2::date AND CIHAZID = @cihazId::text) AS ihlalsay,
               rolantiSuresi(@cihazId::text, @t1::timestamp, @t2::timestamp) AS ROLANTI_SURE,
               hareketSuresi(@cihazId::text, @t1::timestamp, @t2::timestamp) AS HAREKET_SURE
        FROM konumlar
        WHERE TARIH > @t1::timestamp AND TARIH < @t2::timestamp AND CIHAZID = @cihazId::text AND KONTAK = 1
        GROUP BY CIHAZID
        """;

    // reportAlarm: raportanim kodları + G* (all), G* (GX) ya da tek kod; cihaz 'all' ise kullanıcının grup araçları.
    public const string Alarm = """
        SELECT k.*, c.ID AS CLID, c.PLAKA
        FROM clients c JOIN konumlar k ON k.CIHAZID = c.CIHAZID
        WHERE c.STATUS = 1 AND k.TARIH BETWEEN @t1::timestamp AND @t2::timestamp
          AND (CASE WHEN @cihazId::text = 'all'
                    THEN c.ID IN (SELECT clientid FROM gp_getUserclients(@kullaniciId::bigint, 0))
                    ELSE c.CIHAZID = @cihazId::text END)
          AND (CASE @raporKodu::text
                    WHEN 'all' THEN k.RAPORKODU IN (SELECT RAPORKODU FROM raportanim) OR k.RAPORKODU LIKE 'G%'
                    WHEN 'GX' THEN k.RAPORKODU LIKE 'G%'
                    ELSE k.RAPORKODU = @raporKodu::text END)
        ORDER BY k.TARIH DESC
        """;

    // reportCihazKomutLogs: cihaz programlama geçmişi, tanımlı komut kodlarıyla (açıklamasıyla).
    public const string CihazKomutLog = """
        SELECT k.*, c.ID AS CLID, c.PLAKA, h.ACIKLAMA
        FROM clients c JOIN cihazkomutlog k ON k.CIHAZID = c.CIHAZID JOIN cihazkomutkod h ON h.KOMUT = k.KOMUT
        WHERE c.STATUS = 1 AND k.TARIH BETWEEN @t1::timestamp AND @t2::timestamp
          AND c.ID IN (SELECT clientid FROM gp_getUserclients(@kullaniciId::bigint, 0))
          AND (@cihazId::text = 'all' OR c.CIHAZID = @cihazId::text)
          AND (@raporKodu::text = 'all' OR k.KOMUT = @raporKodu::text)
        ORDER BY k.TARIH, k.STATUS
        """;

    // raporKimlik: sürücü kartı (VI) okutulan her kontak dönemi (kart okutmadan önceki ilk kontak açma → sonraki kontak
    // kapama) için rölanti/hareket süresi, azami hız ve mesafe; gün, araç ve sürücüye göre toplanır.
    public const string Kimlik = """
        SELECT TARIH, SURUCU, PLAKA, sum(ROLANTI_SURE) AS ROLANTI_SURE, sum(HAREKET_SURE) AS HAREKET_SURE,
               max(MAX_HIZ) AS MAX_HIZ, sum(MESAFE) AS TOPLAM_MESAFE
        FROM (
            SELECT surucuAdi(t.SITUATIONS) AS SURUCU, t.SITUATIONS, t.CIHAZID,
                   (SELECT PLAKA FROM clients WHERE CIHAZID = t.CIHAZID LIMIT 1) AS PLAKA, t.TARIH::date AS TARIH,
                   rolantiSuresi(t.CIHAZID, t.KONTAK_ACMA, t.KONTAK_KAPATMA) AS ROLANTI_SURE,
                   hareketSuresi(t.CIHAZID, t.KONTAK_ACMA, t.KONTAK_KAPATMA) AS HAREKET_SURE,
                   (SELECT max(HIZ) FROM konumlar WHERE CIHAZID = t.CIHAZID AND TARIH BETWEEN t.KONTAK_ACMA AND t.KONTAK_KAPATMA) AS MAX_HIZ,
                   mesafeHesapla(t.CIHAZID, t.KONTAK_ACMA, t.KONTAK_KAPATMA) / 1000 AS MESAFE
            FROM (
                SELECT k1.TARIH, k1.CIHAZID, k1.SITUATIONS,
                       (SELECT TARIH FROM konumlar
                        WHERE CIHAZID = k1.CIHAZID AND KONTAK = 1
                          AND TARIH > (SELECT TARIH FROM konumlar WHERE CIHAZID = k1.CIHAZID AND TARIH < k1.TARIH AND KONTAK = 0
                                       ORDER BY TARIH DESC LIMIT 1)
                        ORDER BY TARIH LIMIT 1) AS KONTAK_ACMA,
                       (SELECT TARIH FROM konumlar WHERE CIHAZID = k1.CIHAZID AND TARIH > k1.TARIH AND KONTAK = 0
                        ORDER BY TARIH LIMIT 1) AS KONTAK_KAPATMA
                FROM konumlar k1
                WHERE k1.TARIH BETWEEN @t1::timestamp AND @t2::timestamp
                  AND k1.CIHAZID IN (SELECT CIHAZID FROM clients
                                     WHERE (@cihazId::text = 'all' OR CIHAZID = @cihazId::text) AND status = 1
                                       AND ID IN (SELECT CLIENTID FROM userclients WHERE USERID = @kullaniciId::bigint))
                  AND k1.RAPORKODU = 'VI' AND (k1.SITUATIONS = @kimlikId::text OR @kimlikId::text = 'all')
            ) t
            WHERE t.KONTAK_KAPATMA IS NOT NULL
        ) t2
        GROUP BY TARIH, CIHAZID, SITUATIONS, SURUCU, PLAKA
        ORDER BY TARIH
        """;

    // reportTemp'in ham verisi: ayın günlerine göre eşik üstü ısı ortalaması ve kayıt (dakika) sayısı; pivot C# tarafında.
    public const string IsiGunluk = """
        SELECT extract(day FROM k.TARIH)::int AS gun, avg(k.ISI) AS ort, count(*) AS adet
        FROM konumlar k
        WHERE k.CIHAZID = (SELECT CIHAZID FROM clients WHERE ID = @aracId LIMIT 1)
          AND k.TARIH BETWEEN @t1::date AND @t2::date
          AND extract(hour FROM k.TARIH) BETWEEN @saat1 AND @saat2
          AND k.RAPORKODU = 'AT' AND k.ISI >= @esik AND k.ISI <> 999
        GROUP BY 1
        """;
}
