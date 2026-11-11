using System.Collections.Concurrent;
using System.Net;

namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// Aktif dinlemede cihaz → son geldiği kanal (UDP adresi ya da açık TCP bağlantısı). Cihaza yanıt ve komut bu kanaldan
/// gider; UDP'de cihaz NAT arkasında olduğundan yalnız son paketin geldiği adres:port ulaşılabilir.
/// </summary>
public sealed class Oturumlar(Izleme.Izleyici izleyici)
{
    /// <summary>Paketi cihaza ileten kanal. Kimlik: aynı TCP bağlantısı kapanınca oturumları silmek için.</summary>
    public sealed record Kanal(string Proto, IPEndPoint Adres, object Kimlik, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> Yaz);

    public sealed record Oturum(Kanal Kanal, DateTime SonUtc);

    private readonly ConcurrentDictionary<string, Oturum> _cihazlar = new();

    public void Gordu(string cihaz, Kanal kanal, DateTime alindiUtc) => _cihazlar[cihaz] = new Oturum(kanal, alindiUtc);

    public Oturum? Bul(string cihaz) => _cihazlar.GetValueOrDefault(cihaz);

    public int Sayi => _cihazlar.Count;

    /// <summary>Son 'enEski' içinde paket gelen cihazlar.</summary>
    public HashSet<string> Acik(TimeSpan enEski)
    {
        var sinir = DateTime.UtcNow - enEski;
        return _cihazlar.Where(x => x.Value.SonUtc >= sinir).Select(x => x.Key).ToHashSet();
    }

    /// <summary>TCP bağlantısı kapanınca ona bağlı oturumlar silinir.</summary>
    public void Kapandi(object kimlik)
    {
        foreach (var (cihaz, o) in _cihazlar)
            if (ReferenceEquals(o.Kanal.Kimlik, kimlik)) _cihazlar.TryRemove(new KeyValuePair<string, Oturum>(cihaz, o));
    }

    /// <summary>Kanala yazar ve izleme için giden örneklere ekler. Yazma hatası (kapanmış bağlantı) false döner.</summary>
    public async ValueTask<bool> Gonder(Kanal kanal, byte[] veri, CancellationToken ct)
    {
        try
        {
            await kanal.Yaz(veri, ct);
            izleyici.GidenKaydet(veri, kanal.Proto, kanal.Adres.ToString(), DateTime.UtcNow);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Cihazın son kanalına gönderir; oturum yoksa ya da eskiyse (cihaz başka adrese geçmiş olabilir) false.</summary>
    public ValueTask<bool> Gonder(string cihaz, byte[] veri, TimeSpan enEski, CancellationToken ct)
    {
        if (Bul(cihaz) is not { } o || DateTime.UtcNow - o.SonUtc > enEski) return ValueTask.FromResult(false);
        return Gonder(o.Kanal, veri, ct);
    }
}
