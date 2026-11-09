using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// Sunucuda <c>netsh trace start capture=yes</c> ile alınan .etl kaydını okuyup paketleri canlıdaki gibi işler
/// (geri oynatma testi). Olay: Microsoft-Windows-NDIS-PacketCapture 1001; yük = 12 bayt başlık + Ethernet çerçevesi.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class EtlOynatici
{
    [GeneratedRegex("<EventPayload>([0-9A-F]+)</EventPayload>")]
    private static partial Regex YukDeseni();

    public static (int Olay, int Islenen) Oynat(string dosya, int port, PaketIsleyici isleyici)
    {
        int olay = 0, islenen = 0;
        using var okuyucu = new EventLogReader(new EventLogQuery(dosya, PathType.FilePath));
        for (var e = okuyucu.ReadEvent(); e is not null; e = okuyucu.ReadEvent())
        {
            using (e)
            {
                olay++;
                if (e.Id != 1001) continue;
                var m = YukDeseni().Match(e.ToXml());
                if (!m.Success) continue;
                var b = Convert.FromHexString(m.Groups[1].Value);
                if (b.Length < 12 + 14) continue;
                var o = 12;
                var tur = b[o + 12] << 8 | b[o + 13];
                var ip = o + 14;
                if (tur == 0x8100) { tur = b[o + 16] << 8 | b[o + 17]; ip = o + 18; }
                if (tur != 0x0800) continue;
                if (!IpParcasi.Coz(b.AsMemory(ip), out var p) || p.HedefPort != port) continue;
                isleyici.Isle(p, (e.TimeCreated ?? DateTime.Now).ToUniversalTime());
                islenen++;
            }
        }
        return (olay, islenen);
    }

    internal static string Bicim(long n) => n.ToString("N0", CultureInfo.GetCultureInfo("tr-TR"));
}
