using System.Globalization;
using Karmobil.Api.Data;

namespace Karmobil.Api.Raporlar;

/// <summary>
/// Konum satırı işleyen raporların (park, rölanti, kontak...) ortak okuması. Yeni gateway'in kapsadığı aralık
/// PostgreSQL'den gelir (GPS saati, park paketleri dahil; bkz. <see cref="PgGecmis"/>), öncesi ve PostgreSQL'e
/// ulaşılamazsa tamamı eski yordamdan. Satırlar yordamla aynı kolonlarda, TARIH'e göre artan sırada döner.
/// </summary>
public static class RaporKonumlari
{
    /// <summary>
    /// <paramref name="sorgu"/> artan sıralı bir konum yordamıdır (@t1/@t2 metin tarih parametreleriyle);
    /// <paramref name="p"/> onun parametreleri.
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> OkuAsync(
        RaporIstegi istek, SqlDb db, string sorgu, Dictionary<string, object?> p, string cihazId, CancellationToken ct)
    {
        var t1 = istek.Baslangic!.Value;
        var t2 = istek.Bitis!.Value;
        var pg = istek.Pg;
        if (pg?.Baslangic is { } yeniBaslangic && t2 > yeniBaslangic && pg.Kullanilabilir)
        {
            // Eski satırlar eşleştirme için bitişten 5 dk sonrasına kadar okunur.
            var eski = await db.SorguAsync(sorgu, new Dictionary<string, object?>(p) { ["t2"] = RaporIstegi.SqlTarih(t2.AddMinutes(5)) }, ct);
            var pgBaslangic = t1 > yeniBaslangic ? t1 : yeniBaslangic;
            var once = eski.Where(s => (DateTime)s["TARIH"]! < pgBaslangic);
            var sonra = eski.Where(s => (DateTime)s["TARIH"]! >= pgBaslangic).ToList();
            if (await PgGecmis.OkuAsync(pg, cihazId, pgBaslangic, t2, sonra, ct, atDahil: true) is { } yeni)
                return once.Concat(yeni)
                    .OrderBy(s => (DateTime)s["TARIH"]!).ThenBy(s => Convert.ToInt64(s["ID"], CultureInfo.InvariantCulture)).ToList();
        }
        return await db.SorguAsync(sorgu, p, ct);
    }
}
