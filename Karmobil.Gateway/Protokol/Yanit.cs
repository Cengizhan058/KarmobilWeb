using System.Globalization;
using System.Text;

namespace Karmobil.Gateway.Protokol;

/// <summary>
/// Sunucudan cihaza giden paketler (Delphi'nin gönderdikleri, 2026-11-11 pasif dinlemeyle yakalandı):
/// 02 | NNNN | 01 | gövde 0D; NNNN = 01 ile gövdenin bayt sayısı (ör. PI 35 bayt → "0030").
/// </summary>
public static class Yanit
{
    private const char Lf = '\n', Gs = (char)0x1D;

    /// <summary>VC (bağlantı kontrolü) paketine yanıt: UDP'de "c", TCP'de "c\r\n" (çerçevesiz).</summary>
    public static readonly byte[] VcUdp = "c"u8.ToArray(), VcTcp = "c\r\n"u8.ToArray();

    public static byte[] Cerceve(string govde)
    {
        var g = Encoding.Latin1.GetBytes(govde + "\r");
        var p = new byte[6 + g.Length];
        p[0] = 0x02;
        Encoding.ASCII.GetBytes((g.Length + 1).ToString("D4"), p.AsSpan(1));
        p[5] = 0x01;
        g.CopyTo(p, 6);
        return p;
    }

    /// <summary>RI (kayıt; yeniden bağlanınca, değer REGISTERNO / REGISTEROK / cihaz no) → PI, cihaz OI ile onaylar.</summary>
    public static byte[] Kayit(string cihaz) => Cerceve($"PI{Lf}0{Lf}{Lf}{Lf}{cihaz}{Gs}{cihaz}");

    /// <summary>OI'den sonra PC 90; cihaz OC 90 ile yanıtlar (anlamı bilinmiyor, Delphi'deki gibi gönderilir).</summary>
    public static byte[] Pc(string cihaz) => Cerceve($"PC{Lf}1{Lf}{Lf}{cihaz}{Lf}90");

    /// <summary>
    /// cihazkomut satırının cihaza giden hali; biçimi henüz yakalanmamış komutlarda null (gönderilmez, beklemede kalır).
    /// SK (anlık konum / uyandırma; `fix` işi ve sitedeki düğme): alansız.
    /// Cihaz programlama (2026-11-20, test aracına siteden gönderilip Delphi'nin paketi yakalandı): alanlar 1D ile ayrılır.
    ///   PZ (hareketliyken gönderim sn) / PM (mesafe km): NUM1 (açık/kapalı) 1D NUM2 (değer), ör. "PZ 1 boş CIHAZ 1␝5".
    ///   PH (hız limiti): NUM1 1D NUM2 (sınır) 1D NUM3 (30) 1D NUM4 (5), ör. "PH 1 boş CIHAZ 0␝120␝30␝5".
    /// PD (dururken gönderim), CIKIS4 (motor blokajı; Traccar cihazlarında dbo.trcRequest ile ayrıca gider) ve TCP henüz yakalanmadı.
    /// </summary>
    public static byte[]? Komut(string komut, string cihaz, double num1 = 0, double num2 = 0, double num3 = 0, double num4 = 0) => komut switch
    {
        "SK" => Cerceve($"SK{Lf}1{Lf}{Lf}{cihaz}{Lf}"),
        "PZ" or "PM" => Cerceve($"{komut}{Lf}1{Lf}{Lf}{cihaz}{Lf}{Sayi(num1)}{Gs}{Sayi(num2)}"),
        "PH" => Cerceve($"PH{Lf}1{Lf}{Lf}{cihaz}{Lf}{Sayi(num1)}{Gs}{Sayi(num2)}{Gs}{Sayi(num3)}{Gs}{Sayi(num4)}"),
        _ => null,
    };

    private static string Sayi(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Gelen pakete Delphi'nin verdiği yanıt; yoksa null.</summary>
    public static byte[]? Ne(Paket p, string proto) => p.Kod switch
    {
        "VC" => proto == "TCP" ? VcTcp : VcUdp,
        "RI" => Kayit(p.CihazId),
        "OI" => Pc(p.CihazId),
        _ => null,
    };
}
