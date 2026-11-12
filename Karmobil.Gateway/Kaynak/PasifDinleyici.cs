using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace Karmobil.Gateway.Kaynak;

public sealed class GatewayAyarlari
{
    /// <summary>
    /// Pasif (trafiğin kopyasını okur, Delphi gateway çalışırken), Aktif (portu kendisi dinler ve cihazlara yanıt / komut
    /// gönderir; Delphi kapatılınca) ya da Kapali.
    /// </summary>
    public string Kaynak { get; set; } = "Pasif";
    /// <summary>Cihazların geldiği port.</summary>
    public int Port { get; set; } = 6080;
    /// <summary>Dinlenecek ağ arayüzünün IP adresi (sunucunun iç IP'si).</summary>
    public string ArayuzIp { get; set; } = "";
    /// <summary>Eski gateway'in adres haritası (default.map); göreli yol uygulama klasörüne göre.</summary>
    public string AdresHaritasi { get; set; } = @"Map\default.map";
}

/// <summary>
/// Windows ham soketi (SIO_RCVALL) ile arayüze gelen IP paketlerinin kopyasını okur; hedef portu ayarlardaki porta
/// eşit TCP/UDP paketlerini işler. Portu dinlemez, Delphi gateway'in işine karışmaz. Yönetici yetkisi gerekir.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class PasifDinleyici(IOptions<GatewayAyarlari> ayar, PaketIsleyici isleyici, Izleme.Izleyici izleyici, ILogger<PasifDinleyici> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var a = ayar.Value;
        if (!string.Equals(a.Kaynak, "Pasif", StringComparison.OrdinalIgnoreCase)) return;
        var arayuz = IPAddress.Parse(a.ArayuzIp);

        await isleyici.SonKonumlariYukle(ct);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var soket = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.IP);
                soket.Bind(new IPEndPoint(arayuz, 0));
                soket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.HeaderIncluded, true);
                soket.ReceiveBufferSize = 16 * 1024 * 1024;
                soket.IOControl(IOControlCode.ReceiveAll, BitConverter.GetBytes(1), new byte[4]);
                log.LogInformation("Pasif dinleme başladı: {Ip}, port {Port}", arayuz, a.Port);

                var tampon = new byte[65535];
                var sonTemizlik = DateTime.UtcNow;
                while (!ct.IsCancellationRequested)
                {
                    var n = await soket.ReceiveAsync(tampon, SocketFlags.None, ct);
                    if (!IpParcasi.Coz(tampon.AsMemory(0, n), out var p)) continue;
                    // Sunucudan cihaza giden (Delphi'nin gönderdiği komutlar): yalnız örnek olarak saklanır.
                    if (p.KaynakPort == a.Port && p.Yuk.Length > 0) { izleyici.GidenKaydet(p.Yuk.Span, p.Proto, $"{p.Hedef}:{p.HedefPort}", DateTime.UtcNow); continue; }
                    if (p.HedefPort != a.Port) continue;
                    // Yük tampona işaret ediyor; işleyici kopyalayarak saklar (çerçeveleyici / depo).
                    isleyici.Isle(p, DateTime.UtcNow);

                    if (DateTime.UtcNow - sonTemizlik > TimeSpan.FromMinutes(5))
                    {
                        isleyici.Temizle(TimeSpan.FromMinutes(30));
                        sonTemizlik = DateTime.UtcNow;
                        log.LogInformation("Durum: paket {Paket}, geçersiz UDP {Gecersiz}, açık TCP akışı {Akis}",
                            isleyici.PaketSayisi, isleyici.GecersizSayisi, isleyici.AcikAkis);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                log.LogError(e, "Pasif dinleme hatası, 5 sn sonra yeniden başlatılacak.");
                await Task.Delay(5000, ct);
            }
        }
    }
}
