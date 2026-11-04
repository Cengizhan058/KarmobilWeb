using System.Globalization;
using Karmobil.Api.Data;
using Karmobil.Api.Raporlar;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Yönetici paneli salt okunur raporları (eski admins/ Raporlar menüsü): cihaz eşleşme (envanter.asp), kullanıcı geçmişi
/// (log.asp), abone durumu (cihazServerTarihi.asp), GSM-GPS zamanı (raporSonKonumAd.asp), GPS anten hatası (raporgpsariza.asp),
/// firma dağılımı (firma-mt-dagilimi.asp). Müşteri temsilcisi (MT) kolonları alınmadı: MT yetkili hesap yok.
/// Farklar: GPS anten raporu GPSHATA &lt;&gt; '0' (eskisi &lt;&gt; '-' arıyordu, tabloda '-' olmadığı için tüm araçları listeliyordu);
/// GSM-GPS zamanı konumlar tablosuna gitmeden clients'taki son konum alanlarından okunur.
/// </summary>
public static class YoneticiRaporEndpoints
{
    public sealed record Kolon(string Ad, string Baslik, string Tur = "metin");
    public sealed record Secenek(string Deger, string Ad);
    public sealed record Parametre(string Ad, string Baslik, string Tur, Secenek[]? Secenekler = null, string? Varsayilan = null);
    public sealed record Tanim(string Kod, string Baslik, string Aciklama, Parametre[] Parametreler, Kolon[] Kolonlar, string Sql, int AzamiGun = 0);

    // Ana hesabın (GROUPID = 0) firma kodu: aracın sahibi firma.
    private const string SahipFirma = "(SELECT TOP 1 u.FIRMAKODU FROM users u WITH (NOLOCK) JOIN userclients uc WITH (NOLOCK) ON uc.USERID = u.ID WHERE uc.CLIENTID = c.ID AND u.GROUPID = 0 AND u.USERLEVEL <> 'a' ORDER BY u.ID)";
    private const string Kullanicilar = "STUFF((SELECT ', ' + u.USERNAME FROM users u WITH (NOLOCK) JOIN userclients uc WITH (NOLOCK) ON uc.USERID = u.ID WHERE uc.CLIENTID = c.ID ORDER BY u.USERNAME FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, '')";

    private static readonly Parametre KullaniciParam = new("kullanici", "Kullanıcı", "kullanici");

    public static readonly Tanim[] Tanimlar =
    [
        new("cihaz-eslesme", "Cihaz eşleşme raporu", "Araç - cihaz - SIM - kullanıcı eşleşmesi. Kullanıcı seçilmezse tüm araçlar.",
            [KullaniciParam],
            [new("id", "No", "sayi"), new("cihazId", "Cihaz ID"), new("plaka", "Plaka"), new("gsm", "GSM"), new("imei", "IMEI"),
             new("abone", "Abone"), new("hizmetBitis", "Hizmet bitişi", "gun"), new("kullanicilar", "Kullanıcılar")],
            $"""
            SELECT c.ID AS id, c.CIHAZID AS cihazId, c.PLAKA AS plaka, c.GSM AS gsm, c.IMEINO AS imei,
                   CASE WHEN c.STATUS = 1 THEN 'Evet' ELSE 'Hayır' END AS abone, c.SERVER2 AS hizmetBitis, {Kullanicilar} AS kullanicilar
            FROM clients c WITH (NOLOCK)
            WHERE @kullanici IS NULL OR c.ID IN (SELECT CLIENTID FROM userclients WITH (NOLOCK) WHERE USERID = @kullanici)
            ORDER BY c.ID
            """),
        new("kullanici-gecmisi", "Kullanıcı geçmişi", "Kullanıcıların açtığı sayfalar ve yaptığı işlemler (logs); yeni panelin yönetici işlemleri de burada. En fazla 31 gün, en çok 10.000 satır.",
            [new("t1", "Başlangıç", "tarih"), new("t2", "Bitiş", "tarih"), KullaniciParam,
             new("otomatik", "Kayıtlar", "secim", [new("0", "Otomatik yenilemeler hariç"), new("1", "Tümü")], "0")],
            [new("tarih", "Tarih", "tarih"), new("kullanici", "Kullanıcı"), new("islem", "İşlem"), new("ip", "IP")],
            """
            SELECT TOP 10000 l.DATE AS tarih, u.USERNAME AS kullanici, l.ACTION AS islem, l.IPNO AS ip
            FROM logs l WITH (NOLOCK) LEFT JOIN users u WITH (NOLOCK) ON u.ID = l.USERID
            WHERE l.DATE >= @t1 AND l.DATE < DATEADD(day, 1, @t2) AND (@kullanici IS NULL OR l.USERID = @kullanici)
              -- Eski haritanın 5 sn'de bir çağırdığı alarm sorgusu kayıtların %95'inden fazlası.
              AND (@otomatik = '1' OR l.ACTION NOT LIKE '%/data/[_]raporSonAlarm.asp')
            ORDER BY l.DATE DESC
            """, AzamiGun: 31),
        new("abone-durumu", "Abone durumu", "Abone araçların hizmet bitiş tarihine göre durumu.",
            [new("durum", "Durum", "secim", [new("1", "32 gün içinde bitecek"), new("2", "Süresi geçmiş"), new("3", "Tarihi girilmemiş")], "1")],
            [new("cihazId", "Cihaz ID"), new("plaka", "Plaka"), new("firma", "Firma"), new("hizmetBitis", "Hizmet bitişi", "gun"), new("gun", "Kalan gün", "sayi")],
            $"""
            SELECT c.CIHAZID AS cihazId, c.PLAKA AS plaka, {SahipFirma} AS firma, c.SERVER2 AS hizmetBitis, DATEDIFF(day, GETDATE(), c.SERVER2) AS gun
            FROM clients c WITH (NOLOCK)
            WHERE c.STATUS = 1 AND (
                (@durum = '1' AND DATEDIFF(day, GETDATE(), c.SERVER2) BETWEEN 0 AND 32)
             OR (@durum = '2' AND c.SERVER2 > '2000-01-01' AND DATEDIFF(day, GETDATE(), c.SERVER2) < 0)
             OR (@durum = '3' AND (c.SERVER2 IS NULL OR c.SERVER2 < '2000-01-01')))
            ORDER BY gun
            """),
        new("gsm-gps", "GSM - GPS zamanı listesi", "Her aracın son GSM bağlantısı ile son geçerli GPS konumu zamanı. Aradaki fark büyükse cihaz bağlı ama konum alamıyor.",
            [],
            [new("id", "No", "sayi"), new("plaka", "Plaka"), new("cihazId", "Cihaz ID"), new("gsmTarih", "GSM tarihi", "tarih"), new("gpsTarih", "GPS tarihi", "tarih"),
             new("farkSaat", "Fark (saat)", "sayi"), new("hiz", "Hız", "sayi"), new("kontak", "Kontak"), new("konum", "Konum")],
            """
            SELECT c.ID AS id, c.PLAKA AS plaka, c.CIHAZID AS cihazId, c.KONTROLTARIH AS gsmTarih, c.SKTARIH AS gpsTarih,
                   DATEDIFF(hour, c.SKTARIH, c.KONTROLTARIH) AS farkSaat, c.CURRENTSPEED AS hiz,
                   CASE c.KONTAK WHEN '1' THEN 'Açık' WHEN '0' THEN 'Kapalı' ELSE 'Yok' END AS kontak, c.SKKONUM AS konum
            FROM clients c WITH (NOLOCK) WHERE c.STATUS = 1 AND c.SKID > 0
            ORDER BY farkSaat DESC
            """),
        new("gps-anten", "GPS anten hata raporu", "Cihazın bildirdiği GPS hata kodu olan araçlar.",
            [],
            [new("id", "No", "sayi"), new("cihazId", "Cihaz ID"), new("plaka", "Plaka"), new("gpsTarih", "GPS tarihi", "tarih"), new("gsmTarih", "GSM tarihi", "tarih"),
             new("kod", "Kod"), new("hata", "Açıklama"), new("firma", "Firma")],
            $"""
            SELECT c.ID AS id, c.CIHAZID AS cihazId, c.PLAKA AS plaka, c.SKTARIH AS gpsTarih, c.KONTROLTARIH AS gsmTarih, c.GPSHATA AS kod,
                   CASE c.GPSHATA WHEN '1' THEN 'Geçersiz veri alınıyor' WHEN '2' THEN 'Uydu sayısı yetersiz' WHEN '3' THEN 'GPS anten bağlantı hatası'
                        WHEN '4' THEN 'Hiç GPS verisi alınamıyor (modül hatası)' WHEN '5' THEN 'Sürekli aynı veri alınıyor (modül hatası)'
                        WHEN '6' THEN 'Geçersiz veri alınıyor' ELSE 'Bilinmeyen kod' END AS hata,
                   {SahipFirma} AS firma
            FROM clients c WITH (NOLOCK) WHERE c.STATUS = 1 AND ISNULL(c.GPSHATA, '0') NOT IN ('0', '-', '')
            ORDER BY c.ID
            """),
        new("firma-dagilimi", "Firma dağılımı", "Aktif firmaların abone araç sayısı ve ana hesabın son girişi.",
            [],
            [new("firmaKodu", "Firma kodu"), new("unvan", "Ünvan"), new("sehir", "Şehir"), new("vergiNo", "Vergi no"), new("bayi", "Bayi"),
             new("aracSayisi", "Araç", "sayi"), new("borc", "Borç", "sayi"), new("sonGiris", "Son giriş", "tarih")],
            """
            SELECT f.FIRMAKODU AS firmaKodu, f.UNVAN AS unvan, f.SEHIR AS sehir, f.VERGINO AS vergiNo, f.BID AS bayi, f.BORC AS borc,
                   (SELECT COUNT(DISTINCT c.ID) FROM users u WITH (NOLOCK) JOIN userclients uc WITH (NOLOCK) ON uc.USERID = u.ID
                    JOIN clients c WITH (NOLOCK) ON c.ID = uc.CLIENTID AND c.STATUS = 1
                    WHERE u.FIRMAKODU = f.FIRMAKODU AND u.GROUPID = 0) AS aracSayisi,
                   (SELECT MAX(NULLIF(u.ACTIONDATE, '1980-01-01')) FROM users u WITH (NOLOCK) WHERE u.FIRMAKODU = f.FIRMAKODU AND u.GROUPID = 0) AS sonGiris
            FROM firmalar f WITH (NOLOCK) WHERE f.STATUS = 1
            ORDER BY aracSayisi DESC, f.FIRMAKODU
            """),
    ];

    public static void MapYoneticiRapor(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/yonetici/raporlar").WithTags("Yönetici").RequireAuthorization();

        g.MapGet("", (HttpContext h, Auth.OturumServisi o, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, null, _ =>
            Task.FromResult(Results.Ok(Tanimlar.Select(t => new { t.Kod, t.Baslik, t.Aciklama, t.Parametreler, t.Kolonlar, t.AzamiGun })))));

        g.MapGet("/{kod}", (string kod, HttpContext h, Auth.OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, null, async _ =>
        {
            var t = Tanimlar.FirstOrDefault(x => x.Kod == kod);
            if (t is null) return Results.NotFound(new { error = "Rapor bulunamadı." });
            var q = h.Request.Query;
            var p = new Dictionary<string, object?>();
            foreach (var prm in t.Parametreler)
            {
                var v = q[prm.Ad].ToString();
                switch (prm.Tur)
                {
                    case "kullanici":
                        p[prm.Ad] = int.TryParse(v, out var id) && id > 0 ? id : null;
                        break;
                    case "tarih":
                        if (!DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                            return Results.BadRequest(new { error = $"{prm.Baslik} tarihini giriniz." });
                        p[prm.Ad] = d;
                        break;
                    case "secim":
                        if (prm.Secenekler!.All(s => s.Deger != v)) v = prm.Varsayilan ?? prm.Secenekler![0].Deger;
                        p[prm.Ad] = v;
                        break;
                }
            }
            if (t.AzamiGun > 0 && p["t1"] is DateTime t1 && p["t2"] is DateTime t2)
            {
                if (t2 < t1) return Results.BadRequest(new { error = "Bitiş başlangıçtan önce olamaz." });
                if ((t2 - t1).TotalDays > t.AzamiGun) return Results.BadRequest(new { error = $"En fazla {t.AzamiGun} günlük aralık seçilebilir." });
            }

            var satirlar = (await db.SorguAsync(t.Sql, p, ct)).Select(s => t.Kolonlar.ToDictionary(k => k.Ad, k => Deger(s[k.Ad], k.Tur)));
            return Results.Ok(new { t.Kod, t.Baslik, t.Kolonlar, satirlar });
        }));
    }

    private static object? Deger(object? v, string tur) => tur switch
    {
        "gun" => v is DateTime d ? d.ToString("yyyy-MM-dd") : null,
        "tarih" => v is DateTime d && d.Year > 1980 ? d : null,
        "sayi" => v,
        _ => RaporYardimci.Metin(v),
    };
}
