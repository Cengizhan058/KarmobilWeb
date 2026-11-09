namespace Karmobil.Gateway.Protokol;

/// <summary>
/// Cihazdan gelen tek paket. Biçim (docs/gateway-envanter.md):
/// 02 | NNNN | 01 | KOD 0A SIRA 0A 0A CIHAZID 0A alan1 1D alan2 ... | son (UDP 0D, TCP '!').
/// </summary>
public sealed record Paket(string Kod, int? Sira, string CihazId, string[] Alanlar, string Ham)
{
    /// <summary>Konum paketi ise (VZ, VD, VM, VR, VH, VS, G1, G2, AV, AH, VK...) çözülmüş konum; değilse null.</summary>
    public KonumVerisi? Konum { get; init; } = KonumVerisi.Coz(Alanlar);

    /// <summary>Eski SITUATIONS / ALARM karşılıkları (AT türetmelerinde dolu).</summary>
    public string? Durum { get; init; }
    public string? Alarm { get; init; }

    /// <summary>Cihazdan gelmeyip başka paketten türetilen konum satırı (ham arşive yazılmaz).</summary>
    public bool Turetilmis { get; init; }

    /// <summary>
    /// AT paketi (alanlar: ?, olay, ?, değer) eski gateway'deki gibi son bilinen konumla bir konum satırına çevrilir:
    /// 0A + değer 0 → E0 "ENERJI VAR", 0A + 1 → E1 "AKU ENERJISI KESILDI", 06 → G1, diğerleri → AT. Durum = "AT" + olay + değer.
    /// </summary>
    public Paket? AtTuret(KonumVerisi? sonKonum, DateTime alindiUtc)
    {
        if (Kod != "AT" || Alanlar.Length < 4 || sonKonum is null) return null;
        var olay = Alanlar[1].Trim();
        var deger = Alanlar[3].Trim();
        var (kod, alarm) = (olay, deger) switch
        {
            ("0A", "0") => ("E0", "ENERJI VAR"),
            ("0A", "1") => ("E1", "AKU ENERJISI KESILDI"),
            ("06", _) => ("G1", null),
            _ => ("AT", (string?)null),
        };
        return this with
        {
            Kod = kod,
            Sira = 0,
            Konum = sonKonum with { TarihUtc = alindiUtc },
            Durum = "AT" + olay + deger,
            Alarm = alarm,
            Turetilmis = true,
        };
    }
}
