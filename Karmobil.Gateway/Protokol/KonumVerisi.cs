using System.Globalization;

namespace Karmobil.Gateway.Protokol;

/// <summary>
/// Konum paketinin 9 alanı: boylam | enlem | hız (knot) | tarih (ggAAyySSddss, UTC) | yön | uydu | km sayacı | yükseklik | kontak.
/// Doğrulama: konumlar satırlarıyla karşılaştırıldı (docs/gateway-envanter.md).
/// </summary>
public sealed record KonumVerisi(
    double Boylam, double Enlem, double HizKnot, DateTime TarihUtc, double Yon, int Uydu, double Km, double? Yukseklik, bool Kontak)
{
    public const double KnotKmS = 1.852;

    // Eski gateway yuvarlıyordu (canlı karşılaştırmada fark çoğunlukla 1 km/s çıktı).
    public int HizKmS => (int)Math.Round(HizKnot * KnotKmS, MidpointRounding.AwayFromZero);

    /// <summary>0-359 arası tam derece (359.6 → 0).</summary>
    public short YonDerece => (short)(((int)Math.Round(Yon) % 360 + 360) % 360);

    /// <summary>Alanlar konum biçiminde değilse null. Koordinatı 0 olan (uydu yok) paket de null.</summary>
    public static KonumVerisi? Coz(string[] a)
    {
        if (a.Length < 9) return null;
        if (!Koordinat(a[0], 3, out var boylam) || !Koordinat(a[1], 2, out var enlem)) return null;
        if (boylam == 0 || enlem == 0) return null;
        if (!DateTime.TryParseExact(a[3], "ddMMyyHHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var tarih)) return null;
        return new KonumVerisi(
            boylam, enlem,
            Sayi(a[2]) ?? 0,
            DateTime.SpecifyKind(tarih, DateTimeKind.Utc),
            Sayi(a[4]) ?? 0,
            (int)(Sayi(a[5]) ?? 0),
            Sayi(a[6]) ?? 0,
            Sayi(a[7]),
            a[8].Trim() == "1");
    }

    /// <summary>"04039.8123E" (DDDMM.MMMM) ya da "3750.6702N" (DDMM.MMMM) → ondalık derece; W/S eksi.</summary>
    internal static bool Koordinat(string s, int dereceHane, out double sonuc)
    {
        sonuc = 0;
        s = s.Trim();
        if (s.Length < dereceHane + 3) return false;
        var yon = char.ToUpperInvariant(s[^1]);
        if (yon is not ('E' or 'W' or 'N' or 'S')) return false;
        var govde = s[..^1];
        if (!int.TryParse(govde[..dereceHane], NumberStyles.None, CultureInfo.InvariantCulture, out var derece)) return false;
        if (!double.TryParse(govde[dereceHane..], NumberStyles.Float, CultureInfo.InvariantCulture, out var dakika)) return false;
        sonuc = derece + dakika / 60.0;
        if (yon is 'W' or 'S') sonuc = -sonuc;
        return true;
    }

    internal static double? Sayi(string s) =>
        double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
