namespace Karmobil.Gateway.Protokol;

/// <summary>
/// Cihazdan gelen tek paket. Biçim (docs/gateway-envanter.md):
/// 02 | NNNN | 01 | KOD 0A SIRA 0A 0A CIHAZID 0A alan1 1D alan2 ... | son (UDP 0D, TCP '!').
/// </summary>
public sealed record Paket(string Kod, int? Sira, string CihazId, string[] Alanlar, string Ham)
{
    /// <summary>Konum paketi ise (VZ, VD, VM, VR, VH, VS, G1, G2, AV, AH, VK, E0...) çözülmüş konum; değilse null.</summary>
    public KonumVerisi? Konum { get; } = KonumVerisi.Coz(Alanlar);
}
