using System.Globalization;
using Karmobil.Api.Data;

namespace Karmobil.Api.Raporlar;

/// <summary>
/// Aylık ısı aşım raporu (eski: data/_raporIsiAylik.asp, _forms_raporIsiAylik.asp, js report_temp_monthly).
/// reportTemp (araç ID, tarih1, tarih2, ısı eşiği, çalışma saati başlangıç/bitiş) her satırı için
/// PLAKA, CIHAZID, TUR ve gün numarası adlı ("1".."31") kolonlar döndürür. Gün kolonları, eski kodda olduğu gibi
/// başlangıç gününden bitiş gününe kadar (yalnızca ayın günü kullanılır; başlangıç tarihi bu ay ise bugünü geçmez).
/// Tarihler yalnızca gün olarak (yyyy-MM-dd) gider. En fazla 31 gün (istemci: fark &gt; 31).
/// reportTemp'in üç satırı (eşik üstü ısı ortalaması, eşik üstü süre saat = kayıt / 60, % uygunluk = 100 × (1 - kayıt / 1440))
/// günlük ham veriden burada kurulur; eşik üstü kayıt yoksa eskisi gibi satır dönmez.
/// </summary>
public sealed class IsiAylikRaporu : IRapor
{

    public string Kod => "report_temp_monthly";
    public string Baslik => "Aylık Isı Aşım Raporu";
    public AracSecimi Arac => AracSecimi.Tek;
    public TarihSecimi Tarih => TarihSecimi.Aralik;
    public int AzamiGun => 31;

    private static readonly IReadOnlyList<RaporSecenek> Saatler =
        [.. Enumerable.Range(0, 24).Select(i => new RaporSecenek(i.ToString(CultureInfo.InvariantCulture), $"{i:00}:00"))];

    public IReadOnlyList<RaporParametre> Parametreler { get; } =
    [
        new RaporParametre("saat1", "Çalışma saati başlangıç", "secim", "7", Saatler),
        new RaporParametre("saat2", "Çalışma saati bitiş", "secim", "15", Saatler),
        new RaporParametre("filter_val", "Isı >=", "sayi", "8"),
    ];

    public async Task<RaporSonuc> CalistirAsync(RaporIstegi istek, SqlDb db, CancellationToken ct)
    {
        var arac = istek.Araclar[0];
        var bas = istek.Baslangic!.Value.Date;
        var bit = istek.Bitis!.Value.Date;
        var saat1 = Math.Clamp(istek.Sayi("saat1", 7), 0, 23);
        var saat2 = Math.Clamp(istek.Sayi("saat2", 15), 0, 23);
        var esik = RaporYardimci.Ondalik(istek.Deger("filter_val")) ?? 0;

        // Gün kolonları: n1..n2 (ayın günü). Başlangıç tarihi içinde bulunulan ay ise n2 bugünü geçmez.
        var n1 = bas.Day;
        var n2 = bit.Day;
        var bugun = DateTime.Now;
        if (bugun.Year == bas.Year && bugun.Month == bas.Month && bugun.Day < n2) n2 = bugun.Day;

        var kolonlar = new List<RaporKolon>
        {
            new("plaka", "Plaka"),
            new("cihazid", "Cihaz ID"),
            new("aciklama", "Açıklama"),
        };
        for (var n = n1; n <= n2; n++) kolonlar.Add(new($"g{n}", n.ToString(CultureInfo.InvariantCulture), "sayi"));

        var gunluk = await db.SorguAsync(EskiRaporSql.IsiGunluk, new Dictionary<string, object?>
        {
            ["aracId"] = arac.Id,
            ["t1"] = bas.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["t2"] = bit.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["esik"] = esik,
            ["saat1"] = saat1,
            ["saat2"] = saat2,
        }, ct);
        var kayitlar = IsiSatirlari(gunluk, arac, esik);

        var satirlar = new List<Dictionary<string, object?>>();
        foreach (var k in kayitlar)
        {
            var satir = new Dictionary<string, object?>
            {
                ["plaka"] = RaporYardimci.Metin(k["PLAKA"]) ?? arac.Plaka,
                ["cihazid"] = RaporYardimci.Metin(k["CIHAZID"]),
                ["aciklama"] = RaporYardimci.Metin(k["TUR"]),
            };
            for (var n = n1; n <= n2; n++)
            {
                // FormatNumber(val, 1): bir ondalık. "% Uygunluk" satırında eski kod sona "%" ekliyordu;
                // burada değer sayı olarak kalır, birim Açıklama kolonundadır.
                var deger = k.TryGetValue(n.ToString(CultureInfo.InvariantCulture), out var v) ? RaporYardimci.Ondalik(v) : null;
                satir[$"g{n}"] = deger is { } d ? Math.Round(d, 1, MidpointRounding.AwayFromZero) : null;
            }
            satirlar.Add(satir);
        }

        return new RaporSonuc(
            kolonlar,
            satirlar,
            $"{arac.Plaka}: {bas:dd.MM.yyyy} - {bit:dd.MM.yyyy}, çalışma saatleri {saat1:00}:00-{saat2:00}:00, ısı >= {esik.ToString(CultureInfo.InvariantCulture)}");
    }

    /// <summary>reportTemp satırları: ortalama (yalnız kaydı olan günler), süre ve uygunluk (kaydı olmayan gün 0 / %100).</summary>
    private static List<Dictionary<string, object?>> IsiSatirlari(List<Dictionary<string, object?>> gunluk, RaporAraci arac, double esik)
    {
        if (gunluk.Count == 0) return [];
        var gunler = gunluk.ToDictionary(g => Convert.ToInt32(g["gun"], CultureInfo.InvariantCulture));
        // Eski convert(nvarchar(4), @value): en fazla 4 karakter.
        var deger = esik.ToString(CultureInfo.InvariantCulture);
        if (deger.Length > 4) deger = deger[..4];

        Dictionary<string, object?> Satir(string tur, Func<Dictionary<string, object?>?, double?> hesap)
        {
            var satir = new Dictionary<string, object?> { ["PLAKA"] = arac.Plaka, ["CIHAZID"] = arac.CihazId, ["TUR"] = tur };
            for (var n = 1; n <= 31; n++) satir[n.ToString(CultureInfo.InvariantCulture)] = hesap(gunler.GetValueOrDefault(n));
            return satir;
        }
        double Adet(Dictionary<string, object?>? g) => g is null ? 0 : Convert.ToDouble(g["adet"], CultureInfo.InvariantCulture);

        return
        [
            Satir($">= {deger}°C sıcaklık ort.", g => g is null ? null : Convert.ToDouble(g["ort"], CultureInfo.InvariantCulture)),
            Satir($">= {deger}°C sıcaklık süresi(saat)", g => Adet(g) / 60),
            Satir("% Uygunluk", g => 100 * (1 - Adet(g) / 1440)),
        ];
    }
}
