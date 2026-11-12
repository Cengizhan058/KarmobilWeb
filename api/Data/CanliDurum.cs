using Karmobil.Api.Models;
using NpgsqlTypes;

namespace Karmobil.Api.Data;

/// <summary>
/// Haritadaki son konum: araç listesi, yetki ve diğer alanlar MSSQL'den (clients), konum / hız / yön / kontak /
/// sinyal zamanı yeni gateway'in cihaz_durum tablosundan. Eski gateway yoğunlukta kayıtları dakikalarca geç
/// işlediği için clients'taki son konum geride kalabiliyor; yeni gateway paketi geldiği an yazar.
/// </summary>
public static class CanliDurum
{
    private const string Sorgu = """
        SELECT cihaz_id,
               son_sinyal AT TIME ZONE 'Europe/Istanbul'  AS son_sinyal,
               konum_tarih AT TIME ZONE 'Europe/Istanbul' AS konum_tarih,
               enlem, boylam, hiz, yon, kontak, km,
               to_jsonb(d) ->> 'adres' AS adres -- kolon eklenmemişse boş
        FROM cihaz_durum d WHERE cihaz_id = ANY(@idler)
        """;

    // Eski gateway TARIH'e kendi işleme saatini yazar (gerçek andan geç); bu payın içindeki eski konum yeniyi geçemez.
    public static readonly TimeSpan EskiGecikmePayi = TimeSpan.FromMinutes(10);
    // Sql.AracKonumlari'ndaki DURUM kuralı: 24 dakikadır sinyal yoksa "Veri yok".
    private static readonly TimeSpan VeriYokSuresi = TimeSpan.FromMinutes(24);

    /// <summary>
    /// Cihazların cihaz_durum satırları (son_sinyal, konum_tarih yerel saat; enlem, boylam, hiz, yon, kontak, km, adres),
    /// cihaz kimliğine göre. Tanımlı değilse ya da ulaşılamazsa null.
    /// </summary>
    public static async Task<Dictionary<string, Dictionary<string, object?>>?> OkuAsync(PgDb pg, IEnumerable<string> cihazlar, CancellationToken ct)
    {
        var idler = cihazlar.Distinct().ToArray();
        if (idler.Length == 0 || !pg.Kullanilabilir) return null;
        var satirlar = await pg.SorguAsync(Sorgu, p => p.AddWithValue("idler", NpgsqlDbType.Array | NpgsqlDbType.Text, idler), ct);
        return satirlar?.ToDictionary(s => (string)s["cihaz_id"]!);
    }

    public static async Task<List<AracKonumDto>> UygulaAsync(List<AracKonumDto> araclar, PgDb pg, CancellationToken ct)
    {
        if (araclar.Count == 0) return araclar;
        if (await OkuAsync(pg, araclar.Select(a => a.CihazId), ct) is not { } durumlar) return araclar;
        var simdi = DateTime.Now;
        return araclar.Select(a =>
        {
            if (!durumlar.TryGetValue(a.CihazId, out var d)) return a;
            var sinyal = Enbuyuk(a.SinyalTarihi, d["son_sinyal"] as DateTime?);
            var y = a with
            {
                SinyalTarihi = sinyal,
                SinyalYasiSaat = sinyal is { } t ? (int)(simdi - t).TotalHours : a.SinyalYasiSaat,
            };
            if (d["konum_tarih"] is DateTime konumTarihi && (a.GpsTarihi is null || konumTarihi >= a.GpsTarihi.Value - EskiGecikmePayi))
            {
                y = y with
                {
                    GpsTarihi = konumTarihi,
                    Lat = Convert.ToDouble(d["enlem"]),
                    Lon = Convert.ToDouble(d["boylam"]),
                    Hiz = d["hiz"] is null ? 0 : Convert.ToDouble(d["hiz"]),
                    Yon = d["yon"] is null ? 0 : Convert.ToDouble(d["yon"]),
                    Kontak = d["kontak"] as bool? ?? a.Kontak,
                    Adres = d["adres"] as string ?? a.Adres,
                };
            }
            return y with { Durum = Durum(y, simdi) };
        }).ToList();
    }

    private static string Durum(AracKonumDto a, DateTime simdi) =>
        a.SinyalTarihi is not { } t || (simdi - t).Duration() > VeriYokSuresi ? "VeriYok"
        : a.Hiz < 5 ? (a.Kontak ? "Rolanti" : "Park")
        : "Hareketli";

    private static DateTime? Enbuyuk(DateTime? a, DateTime? b) => a is null ? b : b is null ? a : a > b ? a : b;
}
