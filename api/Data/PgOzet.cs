using System.Globalization;
using NpgsqlTypes;

namespace Karmobil.Api.Data;

/// <summary>
/// Eski tetikleyicinin (sk_guncelleee) doldurduğu mesafe tablosu ve reportActivity yordamının PostgreSQL karşılığı:
/// yeni gateway'in konum tablosundan istek anında hesaplanır (bir günün tüm araçları ~0,1 sn). Yeni gateway'in tam
/// kapsadığı günler/aralıklar PostgreSQL'den, öncesi ve PostgreSQL'e ulaşılamazsa tamamı eski tablodan.
/// Satırlar eski kolon adlarıyla döner; mesafeler metre (eski MESAFE gibi), km sayacı cihazın gönderdiği.
/// </summary>
public static class PgOzet
{
    private const string EskiMesafe = """
        SELECT TARIH, MINM, MAXM, MESAI, MAXHIZ, HIZIHLALSAY, ILKKONTAKAC, SONKONTAKKAPAT
        FROM mesafe WITH (NOLOCK)
        WHERE CIHAZID = @cihazId AND TARIH BETWEEN @t1 AND @t2
        """;

    private const string EskiAktivite = "EXEC reportActivity @cihazId, @t1, @t2";

    private const string MesaiSaatleri = """
        SELECT TOP 1 M1_1, M1_2, M2_1, M2_2, M3_1, M3_2, M4_1, M4_2, M5_1, M5_2, M6_1, M6_2, M7_1, M7_2
        FROM clients WITH (NOLOCK) WHERE CIHAZID = @cihazId
        """;

    private const string Gunluk = """
        SELECT (tarih AT TIME ZONE 'Europe/Istanbul')::date AS gun,
               min(km) FILTER (WHERE km > 0) AS min_km, max(km) FILTER (WHERE km > 0) AS max_km,
               max(hiz) FILTER (WHERE kontak) AS azami_hiz,
               count(*) FILTER (WHERE rapor_kodu = 'AH' AND kontak) AS ihlal,
               min(tarih) FILTER (WHERE rapor_kodu = 'G2') AT TIME ZONE 'Europe/Istanbul' AS ilk_kontak,
               max(tarih) FILTER (WHERE rapor_kodu = 'G1') AT TIME ZONE 'Europe/Istanbul' AS son_kontak
        FROM konum
        WHERE cihaz_id = @cihaz
          AND tarih >= (@g1 AT TIME ZONE 'Europe/Istanbul') AND tarih < (@g2 AT TIME ZONE 'Europe/Istanbul')
        GROUP BY 1
        """;

    // Mesai penceresinde ilk ve son km (eski fixMesaiMesafeTablo2: pencerenin ilk ve son MESAFE'si).
    private const string PencereKm = """
        SELECT w.i,
               (SELECT km FROM konum WHERE cihaz_id = @cihaz AND km > 0
                  AND tarih BETWEEN (w.a AT TIME ZONE 'Europe/Istanbul') AND (w.b AT TIME ZONE 'Europe/Istanbul')
                ORDER BY tarih LIMIT 1) AS ilk,
               (SELECT km FROM konum WHERE cihaz_id = @cihaz AND km > 0
                  AND tarih BETWEEN (w.a AT TIME ZONE 'Europe/Istanbul') AND (w.b AT TIME ZONE 'Europe/Istanbul')
                ORDER BY tarih DESC LIMIT 1) AS son
        FROM unnest(@a, @b) WITH ORDINALITY AS w(a, b, i)
        """;

    // Çok cihazın birer penceresindeki ilk ve son km (cihaz başına bir pencere).
    private const string CokluPencereKm = """
        SELECT w.c AS cihaz_id,
               (SELECT km FROM konum WHERE cihaz_id = w.c AND km > 0
                  AND tarih BETWEEN (w.a AT TIME ZONE 'Europe/Istanbul') AND (w.b AT TIME ZONE 'Europe/Istanbul')
                ORDER BY tarih LIMIT 1) AS ilk,
               (SELECT km FROM konum WHERE cihaz_id = w.c AND km > 0
                  AND tarih BETWEEN (w.a AT TIME ZONE 'Europe/Istanbul') AND (w.b AT TIME ZONE 'Europe/Istanbul')
                ORDER BY tarih DESC LIMIT 1) AS son
        FROM unnest(@c, @a, @b) AS w(c, a, b)
        """;

    // Bugünkü hareket hızları (eski hizTablosu: VZ, hız ≥ 5) ve hız ihlali (AH), kontak açık satırlar (eski gateway kontak kapalıları yazmazdı).
    private const string CokluGunHiz = """
        SELECT cihaz_id,
               max(hiz) FILTER (WHERE rapor_kodu = 'VZ' AND hiz >= 5 AND kontak) AS maks,
               sum(hiz) FILTER (WHERE rapor_kodu = 'VZ' AND hiz >= 5 AND kontak) AS toplam,
               count(*) FILTER (WHERE rapor_kodu = 'VZ' AND hiz >= 5 AND kontak) AS adet,
               count(*) FILTER (WHERE rapor_kodu = 'AH' AND kontak) AS ihlal
        FROM konum
        WHERE cihaz_id = ANY(@cihazlar)
          AND tarih >= (@g1 AT TIME ZONE 'Europe/Istanbul') AND tarih < (@g2 AT TIME ZONE 'Europe/Istanbul')
        GROUP BY cihaz_id
        """;

    private const string AralikSatirlari = """
        SELECT tarih AT TIME ZONE 'Europe/Istanbul' AS tarih, hiz, kontak, rapor_kodu, km
        FROM konum
        WHERE cihaz_id = @cihaz
          AND tarih BETWEEN (@t1 AT TIME ZONE 'Europe/Istanbul') AND (@t2 AT TIME ZONE 'Europe/Istanbul')
        ORDER BY tarih, id
        """;

    private const string CokluKonum = """
        SELECT cihaz_id, tarih AT TIME ZONE 'Europe/Istanbul' AS tarih, enlem, boylam
        FROM konum
        WHERE cihaz_id = ANY(@cihazlar)
          AND tarih BETWEEN (@t1 AT TIME ZONE 'Europe/Istanbul') AND (@t2 AT TIME ZONE 'Europe/Istanbul')
        ORDER BY tarih, id
        """;

    private const string AralikKm = """
        SELECT (SELECT km FROM konum WHERE cihaz_id = @cihaz AND km > 0
                  AND tarih BETWEEN (@t1 AT TIME ZONE 'Europe/Istanbul') AND (@t2 AT TIME ZONE 'Europe/Istanbul')
                ORDER BY tarih LIMIT 1) AS ilk,
               (SELECT km FROM konum WHERE cihaz_id = @cihaz AND km > 0
                  AND tarih BETWEEN (@t1 AT TIME ZONE 'Europe/Istanbul') AND (@t2 AT TIME ZONE 'Europe/Istanbul')
                ORDER BY tarih DESC LIMIT 1) AS son
        """;

    private const string CokluGunKm = """
        SELECT cihaz_id, min(km) AS min_km, max(km) AS max_km
        FROM konum
        WHERE cihaz_id = ANY(@cihazlar) AND km > 0
          AND tarih >= (@g1 AT TIME ZONE 'Europe/Istanbul') AND tarih < (@g2 AT TIME ZONE 'Europe/Istanbul')
        GROUP BY cihaz_id
        """;

    // Eski tetikleyici: günlük fark bundan büyükse sayaç sıçramış sayılır (MAXM = MINM).
    private const double AzamiGunlukMetre = 21_610_000;

    /// <summary>Yeni gateway'in baştan sona kapsadığı ilk gün (başlangıç gece yarısı değilse ertesi gün).</summary>
    private static DateTime? PgIlkGun(PgDb? pg) =>
        pg?.Baslangic is { } b ? (b.TimeOfDay == TimeSpan.Zero ? b.Date : b.Date.AddDays(1)) : null;

    /// <summary>
    /// Mesafe tablosu satırları [gun1, gun2] (gün): TARIH, MINM, MAXM, MESAI, MAXHIZ, HIZIHLALSAY, ILKKONTAKAC, SONKONTAKKAPAT.
    /// Kaydı olmayan gün satır döndürmez (eski tablo gibi).
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> GunlukMesafeAsync(
        PgDb? pg, SqlDb db, string cihazId, DateTime gun1, DateTime gun2, CancellationToken ct)
    {
        gun1 = gun1.Date; gun2 = gun2.Date;
        var ilkGun = PgIlkGun(pg);
        if (pg is null || ilkGun is null || gun2 < ilkGun || !pg.Kullanilabilir) return await EskiGunlukAsync(db, cihazId, gun1, gun2, ct);

        var pgBas = gun1 > ilkGun.Value ? gun1 : ilkGun.Value;
        var yeni = await PgGunlukAsync(pg, db, cihazId, pgBas, gun2, ct);
        if (yeni is null) return await EskiGunlukAsync(db, cihazId, gun1, gun2, ct);
        if (gun1 < pgBas) yeni.InsertRange(0, await EskiGunlukAsync(db, cihazId, gun1, pgBas.AddDays(-1), ct));
        return yeni;
    }

    private static Task<List<Dictionary<string, object?>>> EskiGunlukAsync(SqlDb db, string cihazId, DateTime gun1, DateTime gun2, CancellationToken ct) =>
        db.SorguAsync(EskiMesafe, new Dictionary<string, object?> { ["cihazId"] = cihazId, ["t1"] = gun1, ["t2"] = gun2 }, ct);

    private static async Task<List<Dictionary<string, object?>>?> PgGunlukAsync(
        PgDb pg, SqlDb db, string cihazId, DateTime gun1, DateTime gun2, CancellationToken ct)
    {
        var gunler = await pg.SorguAsync(Gunluk, p =>
        {
            p.AddWithValue("cihaz", cihazId);
            p.AddWithValue("g1", NpgsqlDbType.Timestamp, Yerel(gun1));
            p.AddWithValue("g2", NpgsqlDbType.Timestamp, Yerel(gun2.AddDays(1)));
        }, ct);
        if (gunler is null) return null;
        gunler = gunler.OrderBy(g => (DateTime)g["gun"]!).ToList();

        // Mesai içi km: aracın o gündeki mesai saatleri (clients M{gün}_1 / _2, Pazartesi = 1) arasındaki ilk-son km farkı.
        var saatler = await db.TekSatirAsync(MesaiSaatleri, new Dictionary<string, object?> { ["cihazId"] = cihazId }, ct);
        var pencereler = new List<(int Sira, DateTime A, DateTime B)>();
        for (var i = 0; i < gunler.Count; i++)
        {
            var gun = (DateTime)gunler[i]["gun"]!;
            var g = ((int)gun.DayOfWeek + 6) % 7 + 1;
            if (saatler is not null && Saat(saatler[$"M{g}_1"]) is { } s1 && Saat(saatler[$"M{g}_2"]) is { } s2 && s2 > s1)
                pencereler.Add((i, gun + s1, gun + s2));
        }
        var mesai = new double[gunler.Count];
        if (pencereler.Count > 0)
        {
            var km = await pg.SorguAsync(PencereKm, p =>
            {
                p.AddWithValue("cihaz", cihazId);
                p.AddWithValue("a", NpgsqlDbType.Array | NpgsqlDbType.Timestamp, pencereler.Select(w => Yerel(w.A)).ToArray());
                p.AddWithValue("b", NpgsqlDbType.Array | NpgsqlDbType.Timestamp, pencereler.Select(w => Yerel(w.B)).ToArray());
            }, ct);
            if (km is null) return null;
            foreach (var k in km)
            {
                if (k["ilk"] is null || k["son"] is null) continue;
                var fark = (Convert.ToDouble(k["son"]) - Convert.ToDouble(k["ilk"])) * 1000;
                mesai[pencereler[Convert.ToInt32(k["i"]) - 1].Sira] = Math.Max(0, fark);
            }
        }

        var sonuc = new List<Dictionary<string, object?>>(gunler.Count);
        for (var i = 0; i < gunler.Count; i++)
        {
            var g = gunler[i];
            var minM = g["min_km"] is null ? 0 : Math.Round(Convert.ToDouble(g["min_km"]) * 1000);
            var maxM = g["max_km"] is null ? 0 : Math.Round(Convert.ToDouble(g["max_km"]) * 1000);
            if (maxM < minM || maxM - minM > AzamiGunlukMetre) maxM = minM;
            sonuc.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["TARIH"] = (DateTime)g["gun"]!,
                ["MINM"] = minM,
                ["MAXM"] = maxM,
                ["MESAI"] = Math.Min(Math.Round(mesai[i]), maxM - minM),
                ["MAXHIZ"] = g["azami_hiz"] is null ? 0 : Convert.ToInt32(g["azami_hiz"]),
                ["HIZIHLALSAY"] = Convert.ToInt32(g["ihlal"]),
                ["ILKKONTAKAC"] = g["ilk_kontak"],
                ["SONKONTAKKAPAT"] = g["son_kontak"],
            });
        }
        return sonuc;
    }

    /// <summary>
    /// reportActivity karşılığı: kontak açık kayıt yoksa satır yok; varsa CIHAZID, ilkhareket, sonhareket, mesafe (km),
    /// maxhiz, ihlalsay, ROLANTI_SURE, HAREKET_SURE (dk). Aralık yeni gateway başlangıcından önce başlıyorsa eski yordam.
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> AktiviteAsync(
        PgDb? pg, SqlDb db, string cihazId, DateTime t1, DateTime t2, CancellationToken ct)
    {
        if (pg?.Baslangic is { } b && t1 >= b && pg.Kullanilabilir)
        {
            var satirlar = await pg.SorguAsync(AralikSatirlari, p =>
            {
                p.AddWithValue("cihaz", cihazId);
                p.AddWithValue("t1", NpgsqlDbType.Timestamp, Yerel(t1));
                p.AddWithValue("t2", NpgsqlDbType.Timestamp, Yerel(t2));
            }, ct);
            if (satirlar is not null) return Aktivite(cihazId, satirlar);
        }
        return await db.SorguAsync(EskiAktivite, new Dictionary<string, object?>
        {
            ["cihazId"] = cihazId, ["t1"] = SqlTarih(t1), ["t2"] = SqlTarih(t2),
        }, ct);
    }

    private static List<Dictionary<string, object?>> Aktivite(string cihazId, List<Dictionary<string, object?>> ham)
    {
        // Cihaz aynı paketi iki kez gönderebiliyor (UDP yeniden gönderim). Enerji olayları (E0/E1) sunucu saatiyle ve
        // cihazın son bilinen hız/kontağıyla yazılır; sessiz kalan cihazda gece boyu sahte rölanti üretmesinler.
        var satirlar = ham.Where(s => (string)s["rapor_kodu"]! is not ("E0" or "E1"))
            .DistinctBy(s => ((DateTime)s["tarih"]!, (string)s["rapor_kodu"]!))
            .Select(s => (Tarih: (DateTime)s["tarih"]!, Hiz: Convert.ToInt32(s["hiz"]), Kontak: s["kontak"] is true,
                          Kod: (string)s["rapor_kodu"]!, Km: s["km"] is null ? (double?)null : Convert.ToDouble(s["km"])))
            .ToList();
        var kontakli = satirlar.Where(s => s.Kontak).ToList();
        if (kontakli.Count == 0) return [];

        // mesafehesapla: aralığın ilk ve son sayacı farkı, tam km.
        var kmler = satirlar.Where(s => s.Km > 0).Select(s => s.Km!.Value).ToList();
        var mesafe = kmler.Count > 1 ? Math.Max(0, Math.Truncate(kmler[^1] - kmler[0])) : 0;

        return
        [
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["CIHAZID"] = cihazId,
                ["ilkhareket"] = kontakli[0].Tarih,
                ["sonhareket"] = kontakli[^1].Tarih,
                ["mesafe"] = mesafe,
                ["maxhiz"] = kontakli.Max(s => s.Hiz),
                ["ihlalsay"] = satirlar.Count(s => s.Kod == "AH" && s.Kontak),
                ["ROLANTI_SURE"] = RolantiSuresi(satirlar.Select(s => (s.Tarih, s.Hiz, s.Kontak))),
                ["HAREKET_SURE"] = HareketSuresi(satirlar.Select(s => (s.Tarih, s.Hiz, s.Kontak))),
            },
        ];
    }

    /// <summary>dbo.rolantiSuresi: kontak açık ve duran (hız &lt; 5) aralıklar; 5 dk ve üzeri olanların toplamı (dk).</summary>
    private static double RolantiSuresi(IEnumerable<(DateTime Tarih, int Hiz, bool Kontak)> satirlar)
    {
        var basladi = false;
        DateTime bas = default;
        int? oncekiHiz = null;
        bool? oncekiKontak = null;
        double toplam = 0;
        foreach (var (tarih, h, kontak) in satirlar)
        {
            var hiz = h < 5 ? 0 : h;
            if (kontak && hiz == 0 && (oncekiHiz is null or > 0 || oncekiKontak is null or false) && !basladi)
            {
                basladi = true;
                bas = tarih;
            }
            if (((kontak && hiz > 0 && oncekiHiz == 0) || !kontak) && basladi)
            {
                basladi = false;
                var dk = Math.Truncate((tarih - bas).TotalSeconds) / 60.0;
                if (dk >= 5) toplam += dk;
            }
            oncekiHiz = hiz;
            oncekiKontak = kontak;
        }
        return Math.Round(toplam, 1);
    }

    /// <summary>dbo.hareketSuresi: kontak açıkken harekete başlama ile durma arası sürelerin toplamı (dk).</summary>
    private static double HareketSuresi(IEnumerable<(DateTime Tarih, int Hiz, bool Kontak)> satirlar)
    {
        var basladi = false;
        DateTime bas = default;
        int? oncekiHiz = null;
        double toplam = 0;
        foreach (var (tarih, h, kontak) in satirlar)
        {
            var hiz = h < 5 ? 0 : h;
            if (kontak && hiz > 0 && oncekiHiz is null or 0 && !basladi)
            {
                basladi = true;
                bas = tarih;
            }
            if (hiz == 0 && oncekiHiz > 0 && basladi)
            {
                basladi = false;
                toplam += Math.Truncate((tarih - bas).TotalSeconds) / 60.0;
            }
            oncekiHiz = hiz;
        }
        return Math.Round(toplam, 1);
    }

    /// <summary>
    /// dbo.mesafeHesapla karşılığı (metre): aralığın ilk ve son sayacı farkı, tam km. Aralık yeni gateway başlangıcından
    /// önce başlıyorsa ya da PostgreSQL'e ulaşılamazsa null; çağıran eski fonksiyona döner.
    /// </summary>
    public static async Task<double?> AralikMesafeAsync(PgDb? pg, string cihazId, DateTime t1, DateTime t2, CancellationToken ct)
    {
        if (pg?.Baslangic is not { } b || t1 < b || !pg.Kullanilabilir) return null;
        var s = await pg.SorguAsync(AralikKm, p =>
        {
            p.AddWithValue("cihaz", cihazId);
            p.AddWithValue("t1", NpgsqlDbType.Timestamp, Yerel(t1));
            p.AddWithValue("t2", NpgsqlDbType.Timestamp, Yerel(t2));
        }, ct);
        if (s is null) return null;
        if (s.Count == 0 || s[0]["ilk"] is null || s[0]["son"] is null) return 0;
        return Math.Max(0, Math.Truncate(Convert.ToDouble(s[0]["son"]) - Convert.ToDouble(s[0]["ilk"]))) * 1000;
    }

    /// <summary>
    /// Bugünkü mesafe (metre, MAXM - MINM karşılığı) cihaz başına; kaydı olmayan cihaz sözlükte yoktur.
    /// Bugün yeni gateway'in tam kapsadığı bir gün değilse ya da PostgreSQL'e ulaşılamazsa null.
    /// </summary>
    public static async Task<Dictionary<string, double>?> BugunMesafeleriAsync(PgDb? pg, IEnumerable<string> cihazlar, CancellationToken ct)
    {
        var bugun = DateTime.Today;
        if (pg is null || PgIlkGun(pg) is not { } ilkGun || bugun < ilkGun || !pg.Kullanilabilir) return null;
        var s = await pg.SorguAsync(CokluGunKm, p =>
        {
            p.AddWithValue("cihazlar", cihazlar.Distinct().ToArray());
            p.AddWithValue("g1", NpgsqlDbType.Timestamp, Yerel(bugun));
            p.AddWithValue("g2", NpgsqlDbType.Timestamp, Yerel(bugun.AddDays(1)));
        }, ct);
        return s?.ToDictionary(r => (string)r["cihaz_id"]!, r =>
        {
            var m = (Convert.ToDouble(r["max_km"]) - Convert.ToDouble(r["min_km"])) * 1000;
            return m is < 0 or > AzamiGunlukMetre ? 0 : Math.Round(m);
        });
    }

    /// <summary>
    /// Bugünkü hareket hızları ve hız ihlali sayısı cihaz başına (Maks, Toplam, Adet: VZ ve hız ≥ 5; Ihlal: AH paketi).
    /// Kaydı olmayan cihaz sözlükte yoktur. Bugün yeni gateway'in tam kapsadığı bir gün değilse ya da ulaşılamazsa null.
    /// </summary>
    public static async Task<Dictionary<string, (int Maks, long Toplam, long Adet, long Ihlal)>?> BugunHizlariAsync(
        PgDb? pg, IEnumerable<string> cihazlar, CancellationToken ct)
    {
        var bugun = DateTime.Today;
        if (pg is null || PgIlkGun(pg) is not { } ilkGun || bugun < ilkGun || !pg.Kullanilabilir) return null;
        var s = await pg.SorguAsync(CokluGunHiz, p =>
        {
            p.AddWithValue("cihazlar", cihazlar.Distinct().ToArray());
            p.AddWithValue("g1", NpgsqlDbType.Timestamp, Yerel(bugun));
            p.AddWithValue("g2", NpgsqlDbType.Timestamp, Yerel(bugun.AddDays(1)));
        }, ct);
        return s?.ToDictionary(r => (string)r["cihaz_id"]!, r => (
            r["maks"] is null ? 0 : Convert.ToInt32(r["maks"]), r["toplam"] is null ? 0L : Convert.ToInt64(r["toplam"]),
            Convert.ToInt64(r["adet"]), Convert.ToInt64(r["ihlal"])));
    }

    /// <summary>
    /// Bugünkü mesai içi mesafe (metre) cihaz başına. <paramref name="araclar"/> satırlarında CIHAZID ve clients M{gün}_1/_2
    /// (Pazartesi = 1) kolonları olmalı; bugün mesaisi tanımsız araç sözlükte yoktur. Bugün yeni gateway'in tam kapsadığı
    /// bir gün değilse ya da PostgreSQL'e ulaşılamazsa null.
    /// </summary>
    public static async Task<Dictionary<string, double>?> BugunMesaiMesafeleriAsync(
        PgDb? pg, IEnumerable<Dictionary<string, object?>> araclar, CancellationToken ct)
    {
        var bugun = DateTime.Today;
        if (pg is null || PgIlkGun(pg) is not { } ilkGun || bugun < ilkGun || !pg.Kullanilabilir) return null;
        var g = ((int)bugun.DayOfWeek + 6) % 7 + 1;
        var pencereler = new List<(string Cihaz, DateTime A, DateTime B)>();
        foreach (var a in araclar)
            if (Saat(a.GetValueOrDefault($"M{g}_1")) is { } s1 && Saat(a.GetValueOrDefault($"M{g}_2")) is { } s2 && s2 > s1)
                pencereler.Add(((a["CIHAZID"] as string ?? "").Trim(), bugun + s1, bugun + s2));
        if (pencereler.Count == 0) return [];
        var km = await pg.SorguAsync(CokluPencereKm, p =>
        {
            p.AddWithValue("c", pencereler.Select(w => w.Cihaz).ToArray());
            p.AddWithValue("a", NpgsqlDbType.Array | NpgsqlDbType.Timestamp, pencereler.Select(w => Yerel(w.A)).ToArray());
            p.AddWithValue("b", NpgsqlDbType.Array | NpgsqlDbType.Timestamp, pencereler.Select(w => Yerel(w.B)).ToArray());
        }, ct);
        if (km is null) return null;
        var sonuc = new Dictionary<string, double>();
        foreach (var k in km)
        {
            if (k["ilk"] is null || k["son"] is null) continue;
            var m = (Convert.ToDouble(k["son"]) - Convert.ToDouble(k["ilk"])) * 1000;
            sonuc[(string)k["cihaz_id"]!] = m is < 0 or > AzamiGunlukMetre ? 0 : Math.Round(m);
        }
        return sonuc;
    }

    /// <summary>
    /// Birden çok cihazın yalnız konum noktaları (cihaz_id, tarih, enlem, boylam), tarih sırasıyla.
    /// PostgreSQL'e ulaşılamazsa null; çağıran eski tabloya döner.
    /// </summary>
    public static Task<List<Dictionary<string, object?>>?> KonumlarAsync(
        PgDb pg, IReadOnlyCollection<string> cihazlar, DateTime t1, DateTime t2, CancellationToken ct) =>
        pg.SorguAsync(CokluKonum, p =>
        {
            p.AddWithValue("cihazlar", cihazlar.ToArray());
            p.AddWithValue("t1", NpgsqlDbType.Timestamp, Yerel(t1));
            p.AddWithValue("t2", NpgsqlDbType.Timestamp, Yerel(t2));
        }, ct);

    private static TimeSpan? Saat(object? v) =>
        v is string s && TimeSpan.TryParseExact(s.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var t) ? t : null;

    private static DateTime Yerel(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Unspecified);

    private static string SqlTarih(DateTime d) => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
