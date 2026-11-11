using Karmobil.Api.Auth;
using Karmobil.Api.Data;
using Karmobil.Api.Raporlar;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Göstergeler (eski: dashboard.asp + data/_dashboard.asp), mesajlar (data/_messages.asp, _prcMessageReaded.asp,
/// _prcMessageDelete.asp), DVR listesi (eski menüdeki "DVR-Kamera") ve destek bilgisi (_destek.asp).
/// Fark: eski dashboard.asp her açılışta kullanıcının araçlarında cihazkomut 'SK' kayıtlarını STATUS=0 yapıyordu;
/// bu yan etki cihaz komut tablosuna yazdığı için burada yok.
/// </summary>
public static class GenelEndpoints
{
    private const string Araclarim = "SELECT CLIENTID FROM userclients WITH (NOLOCK) WHERE USERID = @kullaniciId";

    // Genel durum (eski genelDurum): son 25 dakikada sinyal verenler hız / kontağa göre, kalanlar "veri yok". Araç başına
    // satır; sinyal / hız / kontak yeni gateway'in cihaz_durum'u daha yeniyse oradan (bkz. CanliDurum).
    private const string GenelDurum = $"""
        SELECT c.CIHAZID, c.KONTROLTARIH, c.SKTARIH, c.CURRENTSPEED, c.KONTAK
        FROM clients c WITH (NOLOCK)
        WHERE c.STATUS = 1 AND c.ID IN ({Araclarim})
        """;

    // Bugünkü hız ihlali, rota dışı, bölge ihlali sayıları (eski alarmTablosu).
    private const string Alarmlar = $"""
        DECLARE @g1 datetime = CONVERT(date, GETDATE()), @g2 datetime = DATEADD(day, 1, CONVERT(date, GETDATE()));
        SELECT rt.RAPORKODU, rt.RAPORADI,
               (SELECT COUNT(*) FROM konumlar k WITH (NOLOCK)
                WHERE k.CIHAZID IN (SELECT CIHAZID FROM clients WITH (NOLOCK) WHERE STATUS = 1 AND ID IN ({Araclarim}))
                  AND k.TARIH >= @g1 AND k.TARIH < @g2 AND k.RAPORKODU = rt.RAPORKODU) AS ADET
        FROM raportanim rt WITH (NOLOCK)
        WHERE rt.RAPORKODU IN ('AH', 'XR', 'BA')
        ORDER BY rt.RAPORADI
        """;

    // Bugünkü mesafe (eski mesafe tablosu, metre): araç başına; mesai içi MESAI (-1 = mesai tanımsız → 0). Araç listesi clients'tan
    // (mesafe satırını eski gateway'in tetikleyicisi yazar); mesai saatleri yeni gateway hesabı için.
    private const string Mesafeler = $"""
        SELECT c.ID, c.CIHAZID, c.PLAKA, m.MAXM - m.MINM AS MESAFE, CASE WHEN m.MESAI = -1 THEN 0 ELSE m.MESAI END AS MESAI,
               c.M1_1, c.M1_2, c.M2_1, c.M2_2, c.M3_1, c.M3_2, c.M4_1, c.M4_2, c.M5_1, c.M5_2, c.M6_1, c.M6_2, c.M7_1, c.M7_2
        FROM clients c WITH (NOLOCK)
        LEFT JOIN mesafe m WITH (NOLOCK) ON m.CIHAZID = c.CIHAZID AND m.TARIH = CONVERT(date, GETDATE())
        WHERE c.STATUS = 1 AND c.ID IN ({Araclarim})
        """;

    // Bugünkü hızlar: araç başına en yüksek (hareket kayıtları VZ, hız ≥ 5), filo ortalaması (eski hizTablosu).
    private const string Hizlar = $"""
        DECLARE @g1 datetime = CONVERT(date, GETDATE()), @g2 datetime = DATEADD(day, 1, CONVERT(date, GETDATE()));
        SELECT c.ID, c.PLAKA, MAX(k.HIZ) AS MAKS, SUM(CAST(k.HIZ AS bigint)) AS TOPLAM, COUNT(*) AS ADET
        FROM clients c WITH (NOLOCK)
        JOIN konumlar k WITH (NOLOCK) ON k.CIHAZID = c.CIHAZID AND k.TARIH >= @g1 AND k.TARIH < @g2 AND k.RAPORKODU = 'VZ' AND k.HIZ >= 5
        WHERE c.STATUS = 1 AND c.ID IN ({Araclarim})
        GROUP BY c.ID, c.PLAKA
        """;

    private const string MesajListesi = """
        SELECT m.ID, m.TARIH, u.ADI_SOYADI, u.USERNAME, m.BASLIK, m.MESAJ, m.DURUM
        FROM mesajlar m WITH (NOLOCK) LEFT JOIN users u WITH (NOLOCK) ON u.ID = m.KIMDEN
        WHERE m.KIME = @kullaniciId
        ORDER BY m.TARIH DESC
        """;

    private const string MesajOkundu = "UPDATE mesajlar SET DURUM = 1 WHERE ID = @id AND KIME = @kullaniciId";
    private const string MesajSil = "DELETE FROM mesajlar WHERE ID = @id AND KIME = @kullaniciId";

    private const string DvrAraclari = $"""
        SELECT c.ID, c.PLAKA, LTRIM(RTRIM(c.DVRIPNO)) AS DVR
        FROM clients c WITH (NOLOCK)
        WHERE c.STATUS = 1 AND c.ID IN ({Araclarim}) AND ISNULL(LTRIM(RTRIM(c.DVRIPNO)), '') NOT IN ('', '1.1.1.1')
        ORDER BY c.PLAKA
        """;

    // Eski conn3.asp bayi kodunu sabit 'karmobil' alıyordu.
    private const string Bayi = "SELECT TOP 1 TITLE, DESTEKTEL, DESTEKWEB FROM bayiler WITH (NOLOCK) WHERE STATUS = '1' AND BID = 'karmobil'";

    public static void MapGenel(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api").RequireAuthorization();

        g.MapGet("/gostergeler", (HttpContext h, OturumServisi o, SqlDb db, PgDb pg, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            var p = P(k);
            var durumT = db.SorguAsync(GenelDurum, p, ct);
            var alarmT = db.SorguAsync(Alarmlar, p, ct);
            var mesafeT = db.SorguAsync(Mesafeler, p, ct);
            await Task.WhenAll(durumT, alarmT, mesafeT);

            var cihazlar = mesafeT.Result.Select(s => (s["CIHAZID"] as string ?? "").Trim()).ToList();
            var canli = await CanliDurum.OkuAsync(pg, cihazlar, ct);
            var simdi = DateTime.Now;
            int hareketli = 0, rolanti = 0, park = 0, veriYok = 0;
            foreach (var s in durumT.Result)
            {
                var sinyal = s["KONTROLTARIH"] as DateTime?;
                var hizDeger = Convert.ToDouble(s["CURRENTSPEED"] ?? 0);
                var kontak = (s["KONTAK"]?.ToString() ?? "").Trim() == "1";
                if (canli?.GetValueOrDefault((s["CIHAZID"] as string ?? "").Trim()) is { } c)
                {
                    if (c["son_sinyal"] is DateTime yeniSinyal && (sinyal is null || yeniSinyal > sinyal)) sinyal = yeniSinyal;
                    if (c["konum_tarih"] is DateTime kt && (s["SKTARIH"] is not DateTime sk || kt >= sk - CanliDurum.EskiGecikmePayi))
                    {
                        hizDeger = c["hiz"] is null ? 0 : Convert.ToDouble(c["hiz"]);
                        if (c["kontak"] is bool k2) kontak = k2;
                    }
                }
                if (sinyal is not { } t || Math.Abs((simdi - t).TotalMinutes) >= 25) veriYok++;
                else if (kontak && hizDeger >= 5) hareketli++;
                else if (kontak) rolanti++;
                else if (hizDeger < 5) park++;
            }

            // Hızlar ve hız ihlali sayısı: bugünü yeni gateway kapsıyorsa PostgreSQL'den, değilse eski konumlar'dan.
            var pgHiz = await PgOzet.BugunHizlariAsync(pg, cihazlar, ct);
            var hizSatirlari = pgHiz is null ? await db.SorguAsync(Hizlar, p, ct)
                : mesafeT.Result.Where(s => pgHiz.TryGetValue((s["CIHAZID"] as string ?? "").Trim(), out var x) && x.Adet > 0)
                    .Select(s =>
                    {
                        var x = pgHiz[(s["CIHAZID"] as string ?? "").Trim()];
                        return new Dictionary<string, object?> { ["ID"] = s["ID"], ["PLAKA"] = s["PLAKA"], ["MAKS"] = x.Maks, ["TOPLAM"] = x.Toplam, ["ADET"] = x.Adet };
                    }).ToList();

            // Bugünü yeni gateway kapsıyorsa toplam ve mesai içi km PostgreSQL'den (mesai: clients M{gün}_1/_2).
            var pgMesafe = await PgOzet.BugunMesafeleriAsync(pg, mesafeT.Result.Select(s => (s["CIHAZID"] as string ?? "").Trim()), ct);
            var pgMesai = pgMesafe is null ? null : await PgOzet.BugunMesaiMesafeleriAsync(pg, mesafeT.Result, ct);
            // Sayaç sıfırlanmış / bozuk günlerde fark eksi olabilir; 0 sayılır.
            var mesafe = mesafeT.Result.Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                plaka = RaporYardimci.Metin(s["PLAKA"]),
                veri = pgMesafe is null ? s["MESAFE"] is not null : pgMesafe.ContainsKey((s["CIHAZID"] as string ?? "").Trim()),
                km = Math.Max(0, (pgMesafe is null ? RaporYardimci.Ondalik(s["MESAFE"]) ?? 0
                    : pgMesafe.GetValueOrDefault((s["CIHAZID"] as string ?? "").Trim())) / 1000),
                mesaiKm = Math.Max(0, (pgMesai is null ? RaporYardimci.Ondalik(s["MESAI"]) ?? 0
                    : pgMesai.GetValueOrDefault((s["CIHAZID"] as string ?? "").Trim())) / 1000),
            }).ToList();
            var hiz = hizSatirlari.Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                plaka = RaporYardimci.Metin(s["PLAKA"]),
                maks = Convert.ToInt32(s["MAKS"]),
                toplam = Convert.ToInt64(s["TOPLAM"]),
                adet = Convert.ToInt64(s["ADET"]),
            }).ToList();
            var toplamKm = mesafe.Sum(m => m.km);
            var mesaiIci = Math.Min(toplamKm, mesafe.Sum(m => Math.Min(m.mesaiKm, m.km)));

            return Results.Ok(new
            {
                durum = new { hareketli, rolanti, park, veriYok, toplam = durumT.Result.Count },
                // Hız ihlali (AH) cihazın kendi paketi: yeni gateway kapsıyorsa PostgreSQL'den; XR / BA alarm servisine geçilene kadar eski tablodan.
                alarmlar = alarmT.Result.Select(s => new
                {
                    kod = (s["RAPORKODU"] as string ?? "").Trim(),
                    ad = RaporYardimci.Metin(s["RAPORADI"]),
                    adet = pgHiz is not null && (s["RAPORKODU"] as string ?? "").Trim() == "AH" ? (int)pgHiz.Values.Sum(x => x.Ihlal) : Convert.ToInt32(s["ADET"]),
                }),
                mesafe = new
                {
                    toplamKm = Math.Round(toplamKm, 1),
                    // Eskisi gibi bugün kaydı olan araçların ortalaması.
                    ortalamaKm = mesafe.Count(m => m.veri) is > 0 and var veriliArac ? Math.Round(toplamKm / veriliArac, 1) : 0,
                    mesaiIciKm = Math.Round(mesaiIci, 1),
                    mesaiDisiKm = Math.Round(toplamKm - mesaiIci, 1),
                    enCok = mesafe.Where(m => m.km > 0).OrderByDescending(m => m.km).Take(5).Select(m => new { m.id, m.plaka, deger = Math.Round(m.km, 1) }),
                },
                hiz = new
                {
                    maks = hiz.Count > 0 ? hiz.Max(x => x.maks) : 0,
                    ortalama = hiz.Sum(x => x.adet) is > 0 and var n ? Math.Round((double)hiz.Sum(x => x.toplam) / n) : 0,
                    enCok = hiz.OrderByDescending(x => x.maks).Take(5).Select(x => new { x.id, x.plaka, deger = x.maks }),
                },
            });
        }));

        g.MapGet("/mesajlar", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
            Results.Ok((await db.SorguAsync(MesajListesi, P(k), ct)).Select(s => new
            {
                id = Convert.ToInt64(s["ID"]),
                tarih = s["TARIH"],
                kimden = RaporYardimci.Metin(s["ADI_SOYADI"]) ?? RaporYardimci.Metin(s["USERNAME"]),
                baslik = RaporYardimci.Metin(s["BASLIK"]),
                mesaj = RaporYardimci.Metin(s["MESAJ"]),
                okundu = s["DURUM"] is not null && Convert.ToInt32(s["DURUM"]) == 1,
            }))));

        g.MapPost("/mesajlar/{id:long}/okundu", (long id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
            await db.CalistirAsync(MesajOkundu, new Dictionary<string, object?>(P(k)) { ["id"] = id }, ct) > 0
                ? Results.Ok(new { mesaj = "Okundu." }) : Results.NotFound(new { error = "Mesaj bulunamadı." })));

        g.MapDelete("/mesajlar/{id:long}", (long id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
            await db.CalistirAsync(MesajSil, new Dictionary<string, object?>(P(k)) { ["id"] = id }, ct) > 0
                ? Results.Ok(new { mesaj = "Mesaj silindi." }) : Results.NotFound(new { error = "Mesaj bulunamadı." })));

        g.MapGet("/dvr", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
            Results.Ok((await db.SorguAsync(DvrAraclari, P(k), ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                plaka = RaporYardimci.Metin(s["PLAKA"]),
                adres = s["DVR"] as string,
            }))));

        g.MapGet("/destek", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            var b = await db.TekSatirAsync(Bayi, null, ct);
            return Results.Ok(new
            {
                unvan = RaporYardimci.Metin(b?["TITLE"]),
                telefon = RaporYardimci.Metin(b?["DESTEKTEL"]),
                web = RaporYardimci.Metin(b?["DESTEKWEB"]),
                // Eski _destek.asp'de sabit yazılıydı.
                whatsapp = "0 506 600 32 02",
            });
        }));
    }

    private static Dictionary<string, object?> P(OturumKullanici k) => new() { ["kullaniciId"] = k.Id };

    private static async Task<IResult> Kullanici(HttpContext h, OturumServisi o, CancellationToken ct, Func<OturumKullanici, Task<IResult>> is_)
    {
        var k = await o.KullaniciAlAsync(h.User, ct);
        return k is null ? Results.Unauthorized() : await is_(k);
    }
}
