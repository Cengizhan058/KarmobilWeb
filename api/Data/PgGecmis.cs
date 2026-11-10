using System.Globalization;
using NpgsqlTypes;
using Karmobil.Api.Endpoints;

namespace Karmobil.Api.Data;

/// <summary>
/// Geçmiş izleme noktaları yeni gateway'in konum tablosundan: GPS saati doğru, park halindeki paketler de var.
/// Adres (eski gateway'in yerel haritasından), sürücü kartı, ısı ve kadran km henüz yalnız eski kayıtlarda olduğu için
/// her nokta saklı yordamın döndürdüğü eski satırla eşleştirilir. Çıktı yordam satırlarıyla aynı biçimdedir.
/// </summary>
public static class PgGecmis
{
    // Yordamın döndürdüğü konum kodları (VK, AT hariç); yeni gateway bunların hepsini konum tablosuna yazar.
    private static readonly string[] KonumKodlari = ["VZ", "VD", "VR", "VM", "VH", "VS", "G1", "G2", "AH", "AV", "E0", "E1"];

    private const string Sorgu = """
        SELECT id, tarih AT TIME ZONE 'Europe/Istanbul' AS tarih, enlem, boylam, hiz, yon, kontak, rapor_kodu, alarm, durum, km
        FROM konum
        WHERE cihaz_id = @cihaz
          AND tarih > (@t1 AT TIME ZONE 'Europe/Istanbul') AND tarih < (@t2 AT TIME ZONE 'Europe/Istanbul')
          AND rapor_kodu = ANY(@kodlar)
        ORDER BY tarih, id
        """;

    // Eski gateway TARIH'e işleme saatini yazar: aynı kayıt GPS saatinden biraz önce (saat farkı) ile birkaç dakika sonra arasında görünür.
    private static readonly TimeSpan EslesmeOnce = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan EslesmeSonra = TimeSpan.FromMinutes(5);
    private const double EslesmeMetre = 30;
    // Eşi bulunmayan nokta (eski gateway'in yazmadığı park paketleri) en yakın eski kaydın adresini alır.
    private static readonly TimeSpan AdresPencere = TimeSpan.FromMinutes(10);
    private const double AdresMetre = 300;

    /// <summary>Eski satırlar bitişten <see cref="EslesmeSonra"/> sonrasına kadar okunmuş olmalı. PostgreSQL'e ulaşılamazsa null.</summary>
    public static async Task<List<Dictionary<string, object?>>?> OkuAsync(
        PgDb pg, string cihazId, DateTime t1, DateTime t2, List<Dictionary<string, object?>> eski, CancellationToken ct)
    {
        var yeni = await pg.SorguAsync(Sorgu, p =>
        {
            p.AddWithValue("cihaz", cihazId);
            p.AddWithValue("t1", NpgsqlDbType.Timestamp, DateTime.SpecifyKind(t1, DateTimeKind.Unspecified));
            p.AddWithValue("t2", NpgsqlDbType.Timestamp, DateTime.SpecifyKind(t2, DateTimeKind.Unspecified));
            p.AddWithValue("kodlar", KonumKodlari);
        }, ct);
        if (yeni is null) return null;

        // Cihaz aynı paketi iki kez gönderebiliyor (UDP yeniden gönderim).
        yeni = yeni.DistinctBy(s => ((DateTime)s["tarih"]!, (string)s["rapor_kodu"]!, Convert.ToDouble(s["enlem"]), Convert.ToDouble(s["boylam"]))).ToList();

        var es = eski.OrderBy(s => (DateTime)s["TARIH"]!).ToList();
        var esZaman = es.Select(s => (DateTime)s["TARIH"]!).ToArray();
        var kullanildi = new bool[es.Count];

        var sonuc = new List<Dictionary<string, object?>>(yeni.Count + 16);
        var kadranFarklari = new List<double>();
        foreach (var y in yeni)
        {
            var zaman = (DateTime)y["tarih"]!;
            var lat = Convert.ToDouble(y["enlem"]);
            var lon = Convert.ToDouble(y["boylam"]);
            var kod = (string)y["rapor_kodu"]!;

            // Aynı kodlu, aynı yerde ve zaman penceresindeki en yakın zamanlı eski kayıt.
            int eslesen = -1;
            var enIyi = TimeSpan.MaxValue;
            for (var k = AltSinir(esZaman, zaman - EslesmeOnce); k < es.Count && esZaman[k] <= zaman + EslesmeSonra; k++)
            {
                if (kullanildi[k] || (es[k]["RAPORKODU"] as string ?? "").Trim() != kod) continue;
                if (GecmisEndpoints.Mesafe(lat, lon, Ondalik(es[k]["Y"]), Ondalik(es[k]["X"])) > EslesmeMetre) continue;
                var fark = (esZaman[k] - zaman).Duration();
                if (fark < enIyi) { enIyi = fark; eslesen = k; }
            }
            Dictionary<string, object?>? m = null;
            if (eslesen >= 0) { kullanildi[eslesen] = true; m = es[eslesen]; }

            var km = y["km"] is null ? (double?)null : Convert.ToDouble(y["km"]);
            if (m?["kadranm"] is { } kd && km is { } k1) kadranFarklari.Add(Convert.ToDouble(kd, CultureInfo.InvariantCulture) - k1);

            sonuc.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ID"] = y["id"],
                ["TARIH"] = zaman,
                ["Y"] = lat,
                ["X"] = lon,
                ["HIZ"] = Convert.ToInt32(y["hiz"]),
                ["YON"] = Convert.ToDouble(y["yon"]),
                ["KONTAK"] = y["kontak"] is true ? 1 : 0,
                ["RAPORKODU"] = kod,
                ["alarm"] = y["alarm"] ?? m?["alarm"],
                ["SITUATIONS"] = m?["SITUATIONS"] ?? y["durum"],
                ["ISI"] = m?["ISI"],
                ["konumx"] = m?["konumx"] ?? YakinAdres(es, esZaman, zaman, lat, lon),
                ["kadranm"] = m?["kadranm"],
                ["_km"] = km,
            });
        }

        // Kadran km: eşleşen kayıtlardan cihaz sayacı ile kadran arasındaki fark bulunur, eşsiz noktalara da uygulanır.
        if (kadranFarklari.Count > 0)
        {
            kadranFarklari.Sort();
            var fark = kadranFarklari[kadranFarklari.Count / 2];
            foreach (var s in sonuc)
                if (s["kadranm"] is null && s["_km"] is double km) s["kadranm"] = Math.Round(km + fark);
        }
        foreach (var s in sonuc) s.Remove("_km");

        // Uzun parkta eski gateway saatlerce kayıt yazmaz: adressiz nokta, yakınındaki (300 m) önceki ya da sonraki adresli noktanın adresini alır.
        var adresli = sonuc.Where(s => s["konumx"] is string a && !string.IsNullOrWhiteSpace(a)).ToHashSet();
        AdresDoldur(sonuc, adresli);
        sonuc.Reverse();
        AdresDoldur(sonuc, adresli);
        sonuc.Reverse();

        // Yeni gateway'in konum olarak saklamadığı eski kayıtlar (ör. VI sürücü kartı, XH) olduğu gibi eklenir.
        foreach (var s in es)
        {
            var kod = (s["RAPORKODU"] as string ?? "").Trim();
            if (!KonumKodlari.Contains(kod) && (DateTime)s["TARIH"]! < t2) sonuc.Add(s);
        }
        return sonuc;
    }

    // Yalnız kendi adresi olan noktadan doldurulur; doldurulan nokta zincirleme kaynak olmaz (hareket halinde kaymasın).
    private static void AdresDoldur(List<Dictionary<string, object?>> satirlar, HashSet<Dictionary<string, object?>> adresli)
    {
        Dictionary<string, object?>? son = null;
        foreach (var s in satirlar)
        {
            if (adresli.Contains(s)) { son = s; continue; }
            if (s["konumx"] is string a && !string.IsNullOrWhiteSpace(a)) continue;
            if (son is not null && GecmisEndpoints.Mesafe((double)s["Y"]!, (double)s["X"]!, (double)son["Y"]!, (double)son["X"]!) <= AdresMetre)
                s["konumx"] = son["konumx"];
        }
    }

    private static string? YakinAdres(List<Dictionary<string, object?>> es, DateTime[] esZaman, DateTime zaman, double lat, double lon)
    {
        string? adres = null;
        var enYakin = AdresMetre;
        for (var k = AltSinir(esZaman, zaman - AdresPencere); k < es.Count && esZaman[k] <= zaman + AdresPencere; k++)
        {
            if (es[k]["konumx"] is not string a || string.IsNullOrWhiteSpace(a)) continue;
            var d = GecmisEndpoints.Mesafe(lat, lon, Ondalik(es[k]["Y"]), Ondalik(es[k]["X"]));
            if (d <= enYakin) { enYakin = d; adres = a; }
        }
        return adres;
    }

    private static int AltSinir(DateTime[] dizi, DateTime deger)
    {
        int lo = 0, hi = dizi.Length;
        while (lo < hi) { var m = (lo + hi) / 2; if (dizi[m] < deger) lo = m + 1; else hi = m; }
        return lo;
    }

    private static double Ondalik(object? v) => Convert.ToDouble(v, CultureInfo.InvariantCulture);
}
