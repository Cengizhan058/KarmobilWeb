using Karmobil.Api.Data;
using NpgsqlTypes;

namespace Karmobil.Api.Raporlar;

/// <summary>
/// Alarm/İhlal raporu (eski: data/_raporAlarm.asp, _forms_raporAlarm.asp, report_alarm()).
/// reportAlarm yordamının kayıtları listelenir; hız 6'nın altındaysa 0 yazılır, ısı 999 ise boş bırakılır,
/// G1/G2 rapor kodları "Kontak Kapandı"/"Kontak Açıldı" olarak adlandırılır. En fazla 31 gün.
/// Eski formda araç ya tek araç ya da "Hepsi" seçilebiliyordu; burada yordam seçilen her araç için
/// cihaz kimliğiyle ayrı çağrılır (yordam 'all' ile kayıt döndürmüyor).
/// Yeni gateway aralığında (YeniVeri:Baslangic sonrası) cihazın kendi alarm/kontak kodları PostgreSQL konum'dan (GPS saatiyle,
/// eski gateway'in kaybettiği kayıtlar dahil), sunucu alarmları (hareket, duraklama, rölanti, enerji, bölge) gateway'in alarm
/// tablosundan okunur; eski checkalarms işi ve Delphi kapanınca da rapor dolu kalır. Yeni sistemin üretmediği kodlar
/// (ısı, rota/görev ihlali...) eski kayıttan gelir. Seçim eski yordamdaki gibi: Hepsi = raportanim kodları + G*, GX = G*.
/// </summary>
public sealed class AlarmRaporu : IRapor
{
    private const string Sorgu =
        "EXEC reportAlarm @userid = @kullaniciId, @cihazid = @cihazId, @raporkodu = @raporKodu, @tarih1 = @t1, @tarih2 = @t2";

    public string Kod => "report_alarms";
    public string Baslik => "Alarm/İhlal Raporu";
    public AracSecimi Arac => AracSecimi.Cok;
    public TarihSecimi Tarih => TarihSecimi.Aralik;
    public int AzamiGun => 31;

    // Eski formda seçenekler raportanim tablosundan (RAPORKODU/RAPORADI) doluyordu; "all" = Hepsi.
    public IReadOnlyList<RaporParametre> Parametreler { get; } =
        [new RaporParametre("alarms", "Alarm / ihlal türü", "secim", "all", [new RaporSecenek("all", "Hepsi")], Kaynak: "alarmTurleri")];

    // Yeni gateway'de konum satırı olarak gelen cihaz kodları ve alarm servisinin ürettikleri (AH ikisinde de var; cihazınki alınır).
    private static readonly string[] KonumKodlari = ["G1", "G2", "AH", "AV", "AA", "AC", "AD", "E1", "D0", "D1", "F0", "F1"];
    private static readonly string[] AlarmKodlari = ["XH", "XD", "XR", "XE", "BA"];

    private const string PgSorgu = """
        SELECT tarih AT TIME ZONE 'Europe/Istanbul' AS tarih, rapor_kodu AS kod, enlem, boylam, hiz, kontak,
               CASE WHEN rapor_kodu = 'AH' THEN coalesce(alarm, 'HIZ ALARMI') ELSE alarm END AS alarm, adres
        FROM konum
        WHERE cihaz_id = @cihaz AND tarih >= (@t1 AT TIME ZONE 'Europe/Istanbul') AND tarih <= (@t2 AT TIME ZONE 'Europe/Istanbul')
          AND rapor_kodu = ANY(@konumKodlari)
        UNION ALL
        SELECT a.tarih AT TIME ZONE 'Europe/Istanbul', a.kod, a.enlem, a.boylam, a.hiz, a.kontak, a.baslik,
               (SELECT k.adres FROM konum k WHERE k.cihaz_id = a.cihaz_id AND k.tarih <= a.tarih AND k.tarih > a.tarih - interval '1 hour'
                  AND k.adres IS NOT NULL ORDER BY k.tarih DESC LIMIT 1)
        FROM alarm a
        WHERE a.cihaz_id = @cihaz AND a.tarih >= (@t1 AT TIME ZONE 'Europe/Istanbul') AND a.tarih <= (@t2 AT TIME ZONE 'Europe/Istanbul')
          AND a.kod = ANY(@alarmKodlari)
        """;

    public async Task<RaporSonuc> CalistirAsync(RaporIstegi istek, SqlDb db, CancellationToken ct)
    {
        var raporKodu = istek.Deger("alarms") ?? "all";
        var cokArac = istek.Araclar.Count > 1;

        if (cokArac && raporKodu.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            // Eski istemcideki kısıt: tüm araçlar + tüm alarm türleri birlikte sorgulanamaz.
            return new RaporSonuc(Kolonlar, [],
                "Birden çok araç için yalnızca bir alarm türüne göre sorgulama yapabilirsiniz.");
        }

        // Yordam 'all' ile çağrılınca kayıt dönmüyor (demo hesabıyla denendi); her araç için ayrı çağrılıp tarihe göre birleştirilir.
        var t1 = istek.Baslangic!.Value;
        var t2 = istek.Bitis!.Value;
        var pg = istek.Pg;
        DateTime? pgBaslangic = pg?.Baslangic is { } yb && t2 > yb && pg.Kullanilabilir ? (t1 > yb ? t1 : yb) : null;
        HashSet<string>? secili = null;
        if (pgBaslangic is not null)
        {
            var tanimli = (await db.SorguAsync("SELECT RTRIM(RAPORKODU) AS RAPORKODU FROM raportanim WITH (NOLOCK)", null, ct))
                .Select(s => s["RAPORKODU"] as string ?? "").ToHashSet();
            secili = raporKodu.ToUpperInvariant() switch
            {
                "ALL" => [.. tanimli, "G1", "G2"],
                "GX" => ["G1", "G2"],
                _ => [raporKodu],
            };
        }

        var kayitlar = new List<Dictionary<string, object?>>();
        foreach (var arac in istek.Araclar)
        {
            var eski = await db.SorguAsync(Sorgu, new Dictionary<string, object?>
            {
                ["kullaniciId"] = istek.Kullanici.Id,
                ["cihazId"] = arac.CihazId,
                ["raporKodu"] = raporKodu,
                ["t1"] = RaporIstegi.SqlTarih(t1),
                ["t2"] = RaporIstegi.SqlTarih(t2),
            }, ct);
            if (pgBaslangic is { } pb && await YeniKayitlar(pg!, arac, pb, t2, secili!, ct) is { } yeni)
            {
                // Yeni aralıkta PostgreSQL'den gelen kodların eski satırları atılır.
                eski = eski.Where(k => k.GetValueOrDefault("TARIH") is not DateTime t || t < pb ||
                                       !(KonumKodlari.Contains(SatirKodu(k)) || AlarmKodlari.Contains(SatirKodu(k)))).ToList();
                eski.AddRange(yeni);
                eski = eski.OrderByDescending(k => k.GetValueOrDefault("TARIH") as DateTime? ?? DateTime.MinValue).ToList();
            }
            kayitlar.AddRange(eski);
        }
        if (cokArac) kayitlar = kayitlar.OrderBy(k => k.GetValueOrDefault("TARIH") as DateTime? ?? DateTime.MinValue).ToList();

        var plakalar = istek.Araclar.GroupBy(a => a.CihazId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Plaka, StringComparer.OrdinalIgnoreCase);

        var satirlar = new List<Dictionary<string, object?>>();
        foreach (var k in kayitlar)
        {
            var cihazId = (Convert.ToString(k.GetValueOrDefault("CIHAZID"), System.Globalization.CultureInfo.InvariantCulture) ?? "").Trim();

            var raporkodu = (k.GetValueOrDefault("RAPORKODU") as string ?? "").Trim();
            var alarm = raporkodu switch
            {
                "G1" => "Kontak Kapandı",
                "G2" => "Kontak Açıldı",
                _ => RaporYardimci.Metin(k.GetValueOrDefault("ALARM")),
            };

            var hiz = RaporYardimci.Ondalik(k.GetValueOrDefault("HIZ")) ?? 0;
            if (Math.Round(hiz, MidpointRounding.ToEven) < 6) hiz = 0;

            var isi = RaporYardimci.Ondalik(k.GetValueOrDefault("ISI"));
            if (isi == 999) isi = null;

            var kontak = k.GetValueOrDefault("KONTAK") switch
            {
                bool b => b,
                var v => RaporYardimci.Ondalik(v) == 1,
            };

            satirlar.Add(new()
            {
                ["tarih"] = k.GetValueOrDefault("TARIH") as DateTime?,
                ["plaka"] = RaporYardimci.Metin(k.GetValueOrDefault("PLAKA"))
                            ?? (plakalar.TryGetValue(cihazId, out var p) ? p : null),
                ["konum"] = RaporYardimci.Metin(k.GetValueOrDefault("KONUM")),
                ["kontak"] = kontak ? "AÇIK" : "KAPALI",
                ["hiz"] = hiz,
                ["isi"] = isi,
                ["alarm"] = alarm,
                ["raporkodu"] = raporkodu,
                ["koordinat"] = RaporYardimci.Koordinat(k.GetValueOrDefault("Y"), k.GetValueOrDefault("X")),
            });
        }

        return new RaporSonuc(Kolonlar, satirlar);
    }

    private static string SatirKodu(Dictionary<string, object?> k) => (k.GetValueOrDefault("RAPORKODU") as string ?? "").Trim();

    /// <summary>Yordam satırı biçiminde yeni gateway kayıtları; PostgreSQL'e ulaşılamazsa null.</summary>
    private static async Task<List<Dictionary<string, object?>>?> YeniKayitlar(
        PgDb pg, RaporAraci arac, DateTime t1, DateTime t2, HashSet<string> secili, CancellationToken ct)
    {
        var satirlar = await pg.SorguAsync(PgSorgu, p =>
        {
            p.AddWithValue("cihaz", arac.CihazId);
            p.AddWithValue("t1", NpgsqlDbType.Timestamp, DateTime.SpecifyKind(t1, DateTimeKind.Unspecified));
            p.AddWithValue("t2", NpgsqlDbType.Timestamp, DateTime.SpecifyKind(t2, DateTimeKind.Unspecified));
            p.AddWithValue("konumKodlari", KonumKodlari.Where(secili.Contains).ToArray());
            p.AddWithValue("alarmKodlari", AlarmKodlari.Where(secili.Contains).ToArray());
        }, ct);
        // Cihaz aynı paketi iki kez gönderebiliyor (UDP yeniden gönderim).
        return satirlar?
            .DistinctBy(s => ((DateTime)s["tarih"]!, (string)s["kod"]!, Convert.ToDouble(s["enlem"]), Convert.ToDouble(s["boylam"])))
            .Select(s => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["TARIH"] = s["tarih"],
                ["CIHAZID"] = arac.CihazId,
                ["PLAKA"] = arac.Plaka,
                ["RAPORKODU"] = s["kod"],
                ["Y"] = s["enlem"],
                ["X"] = s["boylam"],
                ["HIZ"] = s["hiz"],
                ["KONTAK"] = s["kontak"] is true ? 1 : 0,
                ["ALARM"] = s["alarm"],
                ["KONUM"] = s["adres"],
            }).ToList();
    }

    private static readonly IReadOnlyList<RaporKolon> Kolonlar =
    [
        new("tarih", "Tarih", "tarih"),
        new("plaka", "Plaka"),
        new("konum", "Konum"),
        new("kontak", "Kontak"),
        new("hiz", "Hız", "sayi"),
        new("isi", "Isı", "sayi"),
        new("alarm", "Alarm"),
        new("raporkodu", "Rapor Kodu"),
        new("koordinat", "Koordinat", "koordinat"),
    ];
}
