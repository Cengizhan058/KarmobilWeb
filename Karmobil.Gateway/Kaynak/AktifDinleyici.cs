using System.Net;
using System.Net.Sockets;
using Karmobil.Gateway.Protokol;
using Microsoft.Extensions.Options;

namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// Delphi gateway kapatıldıktan sonra cihaz portunu (6080, UDP + TCP) kendisi dinler (Gateway:Kaynak = "Aktif").
/// Paketler pasif dinlemedeki gibi işlenir; ayrıca Delphi'nin yanıtları verilir (VC → "c", RI → PI, OI → PC, bkz. Yanit)
/// ve cihazın son kanalı komut göndermek için Oturumlar'a yazılır. Port doluysa (Delphi çalışıyor) aralıklarla yeniden dener.
/// </summary>
public sealed class AktifDinleyici(IOptions<GatewayAyarlari> ayar, PaketIsleyici isleyici, Oturumlar oturumlar, ILogger<AktifDinleyici> log) : BackgroundService
{
    // Bu sürede veri gelmeyen TCP bağlantısı kapatılır (cihazlar ~1,5 dk'da bir VC gönderir).
    private static readonly TimeSpan TcpBosluk = TimeSpan.FromMinutes(15);
    private const int EnFazlaTcp = 2000;
    private int _tcpSayisi;

    public int TcpBaglanti => Volatile.Read(ref _tcpSayisi);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var a = ayar.Value;
        if (!string.Equals(a.Kaynak, "Aktif", StringComparison.OrdinalIgnoreCase)) return;
        var yerel = new IPEndPoint(string.IsNullOrWhiteSpace(a.ArayuzIp) ? IPAddress.Any : IPAddress.Parse(a.ArayuzIp), a.Port);
        await isleyici.SonKonumlariYukle(ct);
        await Task.WhenAll(Udp(yerel, ct), Tcp(yerel, ct));
    }

    private async Task Udp(IPEndPoint yerel, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var soket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ExclusiveAddressUse = true };
                // Ulaşılamayan cihaza gönderimden dönen ICMP, sonraki ReceiveFrom'u hata ile kesmesin (SIO_UDP_CONNRESET kapalı).
                if (OperatingSystem.IsWindows()) soket.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null);
                soket.ReceiveBufferSize = 4 * 1024 * 1024;
                soket.Bind(yerel);
                log.LogInformation("Aktif UDP dinleme başladı: {Adres}", yerel);

                var tampon = new byte[65535];
                EndPoint uzak = new IPEndPoint(IPAddress.Any, 0);
                while (!ct.IsCancellationRequested)
                {
                    var r = await soket.ReceiveFromAsync(tampon, SocketFlags.None, uzak, ct);
                    if (r.ReceivedBytes == 0 || r.RemoteEndPoint is not IPEndPoint kaynak) continue;
                    var alindi = DateTime.UtcNow;
                    var kanal = new Oturumlar.Kanal("UDP", kaynak, kaynak, (v, c) => GonderUdp(soket, v, kaynak, c));
                    var bulundu = false;
                    foreach (var p in new Cerceveleyici().Ekle(tampon.AsSpan(0, r.ReceivedBytes)))
                    {
                        bulundu = true;
                        await Isle(p, kanal, alindi, ct);
                    }
                    if (!bulundu) isleyici.Gecersiz(tampon.AsSpan(0, r.ReceivedBytes), kaynak.ToString(), alindi);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                log.LogError(e, "Aktif UDP dinleme hatası ({Adres}), 15 sn sonra yeniden denenecek.", yerel);
                await Task.Delay(15000, ct);
            }
        }
    }

    private static async ValueTask GonderUdp(Socket soket, ReadOnlyMemory<byte> veri, IPEndPoint hedef, CancellationToken ct) =>
        await soket.SendToAsync(veri, SocketFlags.None, hedef, ct);

    private async Task Tcp(IPEndPoint yerel, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var dinleyici = new TcpListener(yerel) { ExclusiveAddressUse = true };
                dinleyici.Start(256);
                log.LogInformation("Aktif TCP dinleme başladı: {Adres}", yerel);
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        var istemci = await dinleyici.AcceptTcpClientAsync(ct);
                        if (Interlocked.Increment(ref _tcpSayisi) > EnFazlaTcp)
                        {
                            Interlocked.Decrement(ref _tcpSayisi);
                            istemci.Dispose();
                            continue;
                        }
                        _ = Baglanti(istemci, ct);
                    }
                }
                finally { dinleyici.Stop(); }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                log.LogError(e, "Aktif TCP dinleme hatası ({Adres}), 15 sn sonra yeniden denenecek.", yerel);
                await Task.Delay(15000, ct);
            }
        }
    }

    private async Task Baglanti(TcpClient istemci, CancellationToken ct)
    {
        var kimlik = new object();
        try
        {
            using var _ = istemci;
            istemci.NoDelay = true;
            var akis = istemci.GetStream();
            var kaynak = (IPEndPoint)istemci.Client.RemoteEndPoint!;
            var yazmaKilidi = new SemaphoreSlim(1, 1);
            var kanal = new Oturumlar.Kanal("TCP", kaynak, kimlik, async (v, c) =>
            {
                await yazmaKilidi.WaitAsync(c);
                try { await akis.WriteAsync(v, c); }
                finally { yazmaKilidi.Release(); }
            });
            var cerceve = new Cerceveleyici();
            var tampon = new byte[8192];
            while (!ct.IsCancellationRequested)
            {
                using var zaman = CancellationTokenSource.CreateLinkedTokenSource(ct);
                zaman.CancelAfter(TcpBosluk);
                var n = await akis.ReadAsync(tampon, zaman.Token);
                if (n == 0) break;
                var alindi = DateTime.UtcNow;
                foreach (var p in cerceve.Ekle(tampon.AsSpan(0, n))) await Isle(p, kanal, alindi, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or SocketException) { }
        catch (Exception e) { log.LogWarning(e, "TCP bağlantı hatası."); }
        finally
        {
            oturumlar.Kapandi(kimlik);
            Interlocked.Decrement(ref _tcpSayisi);
        }
    }

    private async ValueTask Isle(Paket p, Oturumlar.Kanal kanal, DateTime alindi, CancellationToken ct)
    {
        isleyici.Isle(p, alindi, kanal.Proto, kanal.Adres.Address, kanal.Adres.Port);
        oturumlar.Gordu(p.CihazId, kanal, alindi);
        if (Yanit.Ne(p, kanal.Proto) is { } y) await oturumlar.Gonder(kanal, y, ct);
    }
}
