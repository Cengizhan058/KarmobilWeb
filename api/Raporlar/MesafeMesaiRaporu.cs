using Karmobil.Api.Data;

namespace Karmobil.Api.Raporlar;

/// <summary>
/// Mesai KM raporu (eski: data/_raporMesafeMesai.asp, _forms_raporMesafeMesai.asp; istemci report_workhours).
/// Seçilen günler için mesafe tablosundan araç başına toplam (MAXM-MINM) ve mesai içi (MESAI) metre toplanır,
/// km'ye çevrilip yuvarlanır; mesai dışı = toplam - mesai içi. En fazla 31 gün.
/// </summary>
public sealed class MesafeMesaiRaporu : IRapor
{
    public string Kod => "report_workhours";
    public string Baslik => "Mesai KM Raporu";
    public AracSecimi Arac => AracSecimi.Cok;
    public TarihSecimi Tarih => TarihSecimi.Aralik;
    public int AzamiGun => 31;

    public IReadOnlyList<RaporParametre> Parametreler { get; } = [];

    public async Task<RaporSonuc> CalistirAsync(RaporIstegi istek, SqlDb db, CancellationToken ct)
    {
        var bas = istek.Baslangic!.Value.Date;
        var bit = istek.Bitis!.Value.Date;

        var satirlar = new List<Dictionary<string, object?>>();
        foreach (var arac in await RaporAracKunyesi.GetirAsync(istek, db, ct))
        {
            // Eski sorgu: SUM(MAXM - MINM), SUM(MESAI).
            var gunler = await PgOzet.GunlukMesafeAsync(istek.Pg, db, arac.CihazId, bas, bit, ct);

            // VBScript round() ile aynı: banker yuvarlaması (Math.Round varsayılanı ToEven).
            double toplamKm = 0, miciKm = 0;
            if (gunler.Count > 0)
            {
                toplamKm = Math.Round(gunler.Sum(g => (RaporYardimci.Ondalik(g["MAXM"]) ?? 0) - (RaporYardimci.Ondalik(g["MINM"]) ?? 0)) / 1000);
                miciKm = Math.Round(gunler.Sum(g => RaporYardimci.Ondalik(g["MESAI"]) ?? 0) / 1000);
            }

            satirlar.Add(new()
            {
                ["plaka"] = arac.Plaka,
                ["surucu"] = arac.Surucu,
                ["aciklama"] = arac.Aciklama,
                ["aractipi"] = arac.AracTipi,
                ["filo"] = arac.Filo,
                ["mici"] = miciKm,
                ["mdisi"] = toplamKm - miciKm,
                ["toplam"] = toplamKm,
            });
        }

        return new RaporSonuc(
            [
                new("plaka", "Plaka"),
                new("surucu", "Sürücü"),
                new("aciklama", "Açıklama"),
                new("aractipi", "Araç Tipi"),
                new("filo", "Filo"),
                new("mici", "Mesai İçi Km", "km"),
                new("mdisi", "Mesai Dışı Km", "km"),
                new("toplam", "Toplam Km", "km"),
            ],
            satirlar);
    }
}
