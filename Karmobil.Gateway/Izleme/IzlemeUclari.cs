using System.Net;
using Karmobil.Gateway.Alarm;
using Karmobil.Gateway.Depo;
using Karmobil.Gateway.Kaynak;
using Microsoft.Extensions.Options;

namespace Karmobil.Gateway.Izleme;

/// <summary>İzleme sayfası (GET /) ve durum verisi (GET /api/durum). Yalnız iç ağ adreslerinden erişilir.</summary>
public static class IzlemeUclari
{
    public static void MapIzleme(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            if (!IcAg(ctx.Connection.RemoteIpAddress)) { ctx.Response.StatusCode = 403; return; }
            await next();
        });

        app.MapGet("/", () =>
        {
            using var akis = typeof(IzlemeUclari).Assembly.GetManifestResourceStream("Karmobil.Gateway.Izleme.izleme.html")!;
            using var okuyucu = new StreamReader(akis);
            return Results.Content(okuyucu.ReadToEnd(), "text/html; charset=utf-8");
        });

        app.MapGet("/api/gecersiz", (Izleyici iz) => Results.Ok(iz.GecersizOrnekler()));
        app.MapGet("/api/giden", (Izleyici iz) => Results.Ok(iz.GidenOrnekler()));

        app.MapGet("/api/durum", (string? cihaz, Izleyici iz, PaketIsleyici isleyici, PgDepo depo, AlarmIzleyici alarm, IOptions<GatewayAyarlari> ayar,
            Oturumlar oturumlar, KomutGonderici komut, Adres.Adresci adresci) =>
        {
            var aktif = iz.AktifCihaz(TimeSpan.FromMinutes(5));
            var paketler = iz.SonPaketler(100, string.IsNullOrWhiteSpace(cihaz) ? null : cihaz.Trim());
            return Results.Ok(new
            {
                kaynak = ayar.Value.Kaynak,
                port = ayar.Value.Port,
                baslangic = iz.Baslangic,
                paket = isleyici.PaketSayisi,
                gecersiz = isleyici.GecersizSayisi,
                paketDakika = iz.SonSaniyelerde(60),
                paket10sn = iz.SonSaniyelerde(10),
                aktif = new { udp = aktif.Udp, tcp = aktif.Tcp },
                tcpAkis = isleyici.AcikAkis,
                giden = new { komut = iz.GidenKomut, vcYanitUdp = iz.VcYanitUdp, vcYanitTcp = iz.VcYanitTcp },
                // Aktif dinlemede: cihaz oturumları ve cihazkomut kuyruğu.
                oturum = oturumlar.Sayi,
                adres = new { hazir = adresci.Hazir, yaziliyor = depo.AdresYaziliyor, yolParcasi = adresci.KayitSayisi, dosya = adresci.Dosya, hata = adresci.Hata },
                komutKuyrugu = new
                {
                    etkin = komut.Etkin,
                    gonderilen = komut.Gonderilen,
                    uyandirilan = komut.Uyandirilan,
                    sonUyandir = komut.SonUyandirUtc,
                    bilinmeyen = komut.Bilinmeyen,
                    hata = komut.SonHata is { } kh ? new { zaman = kh.Zaman, mesaj = kh.Mesaj } : null,
                },
                bilinenCihaz = iz.BilinenCihaz,
                sonPaket = iz.SonPaketler(1, null).FirstOrDefault()?.Zaman,
                veritabani = new
                {
                    yazilan = depo.Yazilan,
                    bekleyen = depo.Bekleyen,
                    sonYazma = depo.SonYazma,
                    hata = depo.SonHata is { } h ? new { zaman = h.Zaman, mesaj = h.Mesaj } : null,
                },
                alarm = new
                {
                    etkin = alarm.Etkin,
                    arac = alarm.AracSayisi,
                    uretilen = alarm.Uretilen,
                    bildirim = alarm.Bildirim,
                    bildirilen = alarm.Bildirilen,
                    bekleyen = alarm.BekleyenZamanlayici,
                    sonTur = alarm.SonTur,
                    hata = alarm.SonHata is { } ah ? new { zaman = ah.Zaman, mesaj = ah.Mesaj } : null,
                },
                paketler = paketler.Select(p => new { zaman = p.Zaman, proto = p.Proto, kaynak = p.Kaynak, cihaz = p.Cihaz, kod = p.Kod, sira = p.Sira, metin = p.Metin }),
            });
        });
    }

    private static bool IcAg(IPAddress? ip)
    {
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168));
    }
}
