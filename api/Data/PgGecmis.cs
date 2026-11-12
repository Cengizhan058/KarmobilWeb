using System.Globalization;
using NpgsqlTypes;
using Karmobil.Api.Endpoints;

namespace Karmobil.Api.Data;

/// <summary>
/// Geçmiş izleme ve rapor noktaları yeni gateway'in konum tablosundan: GPS saati doğru, park halindeki paketler de var.
/// Adres eşleşen eski kayıttan (eski gateway'in seçimi), eşi yoksa yeni gateway'in aynı haritadan bulduğu adresten.
/// Sürücü kartı, ısı ve kadran km henüz yalnız eski kayıtlarda olduğu için
/// her nokta saklı yordamın döndürdüğü eski satırla eşleştirilir. Çıktı yordam satırlarıyla aynı biçimdedir
/// (eşleşen satırın tüm kolonları korunur; eşsiz noktada yordamın kolonları boş gelir).
/// </summary>
public static class PgGecmis
{
    // Geçmiş yordamının döndürdüğü konum kodları (VK, AT hariç); bunların dışındaki eski kayıtlar (VI, XH...) olduğu gibi eklenir.
    private static readonly string[] KonumKodlari = ["VZ", "VD", "VR", "VM", "VH", "VS", "G1", "G2", "AH", "AV", "E0", "E1"];
    // Adres kolonları: geçmiş yordamı konumx, rapor yordamları KONUM (POI'li park yordamı ayrıca KONUMX) döndürür.
    private static readonly string[] AdresKolonlari = ["konumx", "KONUM"];
    // Eşsiz noktada da korunan araç kolonları.
    private static readonly string[] AracKolonlari = ["PLAKA", "CLID", "CIHAZID", "CLIENTID", "SOFOR"];

    private const string Sorgu = """
        SELECT id, tarih AT TIME ZONE 'Europe/Istanbul' AS tarih, enlem, boylam, hiz, yon, kontak, rapor_kodu, alarm, durum, km,
               to_jsonb(k) ->> 'adres' AS adres -- kolon eklenmemişse boş
        FROM konum k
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

    // Eski gateway'in kontak süzgeci (KONTAKFILTRE): kontak kapalıyken konum paketlerini yazmaz, yalnız kontak kapandıktan
    // sonraki ilkini yazar. Park halindeki GPS kayması anlamsız hız taşır (10 Kasım'da kontak kapalı 5.697 satır hız ≥ 5,
    // en yüksek 488 km/s); 10 Kasım karşılaştırmasında eski kayıtla aynı sonuç. G1/G2/AT/E0/E1 süzülmez.
    private static readonly string[] SuzulenKodlar = ["VZ", "VD", "VR", "VM", "VH", "VS", "AH", "AV"];

    public static List<Dictionary<string, object?>> KontakFiltresi(List<Dictionary<string, object?>> satirlar)
    {
        var sonuc = new List<Dictionary<string, object?>>(satirlar.Count);
        bool? onceki = null;
        foreach (var s in satirlar)
        {
            var kontak = s["kontak"] is true;
            if (kontak || onceki != false || !SuzulenKodlar.Contains((string)s["rapor_kodu"]!)) sonuc.Add(s);
            onceki = kontak;
        }
        return sonuc;
    }

    /// <summary>
    /// Eski satırlar bitişten <see cref="EslesmeSonra"/> sonrasına kadar okunmuş olmalı. PostgreSQL'e ulaşılamazsa null.
    /// <paramref name="atDahil"/>: eski yordam AT kayıtlarını da döndürüyorsa (rapor yordamları).
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>?> OkuAsync(
        PgDb pg, string cihazId, DateTime t1, DateTime t2, List<Dictionary<string, object?>> eski, CancellationToken ct, bool atDahil = false)
    {
        // Rapor yordamları AT (cihaz bilgi paketi) kayıtlarını da döndürür; yeni gateway onlardan da konum satırı türetir.
        string[] kodlar = atDahil ? [.. KonumKodlari, "AT"] : KonumKodlari;
        var yeni = await pg.SorguAsync(Sorgu, p =>
        {
            p.AddWithValue("cihaz", cihazId);
            p.AddWithValue("t1", NpgsqlDbType.Timestamp, DateTime.SpecifyKind(t1, DateTimeKind.Unspecified));
            p.AddWithValue("t2", NpgsqlDbType.Timestamp, DateTime.SpecifyKind(t2, DateTimeKind.Unspecified));
            p.AddWithValue("kodlar", kodlar);
        }, ct);
        if (yeni is null) return null;

        // Cihaz aynı paketi iki kez gönderebiliyor (UDP yeniden gönderim).
        yeni = yeni.DistinctBy(s => ((DateTime)s["tarih"]!, (string)s["rapor_kodu"]!, Convert.ToDouble(s["enlem"]), Convert.ToDouble(s["boylam"]))).ToList();
        yeni = KontakFiltresi(yeni);

        var es = eski.OrderBy(s => (DateTime)s["TARIH"]!).ToList();
        var esZaman = es.Select(s => (DateTime)s["TARIH"]!).ToArray();
        var kullanildi = new bool[es.Count];

        // Eşsiz nokta için yordamın kolonları (değerler boş, araç kolonları dolu).
        var sablon = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (es.Count > 0)
            foreach (var (ad, deger) in es[0]) sablon[ad] = AracKolonlari.Contains(ad, StringComparer.OrdinalIgnoreCase) ? deger : null;

        var sonuc = new List<Dictionary<string, object?>>(yeni.Count + 16);
        var kadranFarklari = new List<double>();
        var mesafeFarklari = new List<double>();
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
            if (m?.GetValueOrDefault("kadranm") is { } kd && km is { } k1) kadranFarklari.Add(Ondalik(kd) - k1);
            if (m?.GetValueOrDefault("MESAFE") is { } ms && km is { } k2) mesafeFarklari.Add(Ondalik(ms) - k2 * 1000);

            var satir = new Dictionary<string, object?>(m ?? sablon, StringComparer.OrdinalIgnoreCase)
            {
                ["ID"] = y["id"],
                ["TARIH"] = zaman,
                ["Y"] = lat,
                ["X"] = lon,
                ["HIZ"] = Convert.ToInt32(y["hiz"]),
                ["YON"] = Convert.ToDouble(y["yon"]),
                ["KONTAK"] = y["kontak"] is true ? 1 : 0,
                ["RAPORKODU"] = kod,
                ["alarm"] = y["alarm"] ?? m?.GetValueOrDefault("alarm"),
                ["SITUATIONS"] = m?.GetValueOrDefault("SITUATIONS") ?? y["durum"],
                ["ISI"] = m?.GetValueOrDefault("ISI"),
                ["kadranm"] = m?.GetValueOrDefault("kadranm"),
                ["MESAFE"] = m?.GetValueOrDefault("MESAFE"),
                ["_km"] = km,
            };
            foreach (var a in AdresKolonlari)
                satir[a] = m?.GetValueOrDefault(a) is string adres && !string.IsNullOrWhiteSpace(adres) ? adres
                    : y["adres"] as string ?? YakinAdres(es, esZaman, zaman, lat, lon, a);
            sonuc.Add(satir);
        }

        // Kadran ve mesafe: eşleşen kayıtlardan cihaz sayacıyla aradaki fark bulunur, eşsiz noktalara da uygulanır.
        SayacUygula(sonuc, "kadranm", kadranFarklari, 1);
        SayacUygula(sonuc, "MESAFE", mesafeFarklari, 1000);
        foreach (var s in sonuc) s.Remove("_km");

        // Uzun parkta eski gateway saatlerce kayıt yazmaz: adressiz nokta, yakınındaki (300 m) önceki ya da sonraki adresli noktanın adresini alır.
        foreach (var a in AdresKolonlari)
        {
            var adresli = sonuc.Where(s => s[a] is string x && !string.IsNullOrWhiteSpace(x)).ToHashSet();
            AdresDoldur(sonuc, adresli, a);
            sonuc.Reverse();
            AdresDoldur(sonuc, adresli, a);
            sonuc.Reverse();
        }

        // Yeni gateway'in konum olarak saklamadığı eski kayıtlar (ör. VI sürücü kartı, XH) olduğu gibi eklenir.
        foreach (var s in es)
        {
            var kod = (s["RAPORKODU"] as string ?? "").Trim();
            if (!kodlar.Contains(kod) && (DateTime)s["TARIH"]! < t2) sonuc.Add(s);
        }
        return sonuc;
    }

    // Sayaç (cihaz km'si) ile eski kolon arasındaki ortanca fark, kolonu boş noktalara uygulanır.
    private static void SayacUygula(List<Dictionary<string, object?>> satirlar, string kolon, List<double> farklar, double carpan)
    {
        if (farklar.Count == 0) return;
        farklar.Sort();
        var fark = farklar[farklar.Count / 2];
        foreach (var s in satirlar)
            if (s[kolon] is null && s["_km"] is double km) s[kolon] = Math.Round(km * carpan + fark);
    }

    // Yalnız kendi adresi olan noktadan doldurulur; doldurulan nokta zincirleme kaynak olmaz (hareket halinde kaymasın).
    private static void AdresDoldur(List<Dictionary<string, object?>> satirlar, HashSet<Dictionary<string, object?>> adresli, string kolon)
    {
        Dictionary<string, object?>? son = null;
        foreach (var s in satirlar)
        {
            if (adresli.Contains(s)) { son = s; continue; }
            if (s[kolon] is string a && !string.IsNullOrWhiteSpace(a)) continue;
            if (son is not null && GecmisEndpoints.Mesafe((double)s["Y"]!, (double)s["X"]!, (double)son["Y"]!, (double)son["X"]!) <= AdresMetre)
                s[kolon] = son[kolon];
        }
    }

    private static string? YakinAdres(List<Dictionary<string, object?>> es, DateTime[] esZaman, DateTime zaman, double lat, double lon, string kolon)
    {
        string? adres = null;
        var enYakin = AdresMetre;
        for (var k = AltSinir(esZaman, zaman - AdresPencere); k < es.Count && esZaman[k] <= zaman + AdresPencere; k++)
        {
            if (es[k].GetValueOrDefault(kolon) is not string a || string.IsNullOrWhiteSpace(a)) continue;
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
