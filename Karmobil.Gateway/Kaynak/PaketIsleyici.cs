using System.Collections.Concurrent;
using System.Net;
using Karmobil.Gateway.Depo;
using Karmobil.Gateway.Protokol;

namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// IP düzeyindeki parçaları paketlere çevirir: UDP datagramı doğrudan, TCP için bağlantı başına sıra numarasıyla
/// sıralı akış (yeniden gönderimler atılır) + çerçeveleyici. Pasif dinleme ve geri oynatma ortak kullanır.
/// </summary>
public sealed class PaketIsleyici(PgDepo depo, Izleme.Izleyici izleyici, ILogger<PaketIsleyici> log)
{
    private sealed class Akis
    {
        public uint? Beklenen;
        public readonly Cerceveleyici Cerceve = new();
        public DateTime Son = DateTime.UtcNow;
    }

    private readonly ConcurrentDictionary<(IPAddress, int), Akis> _akislar = new();
    private long _paket, _gecersiz;

    public long PaketSayisi => Interlocked.Read(ref _paket);
    public long GecersizSayisi => Interlocked.Read(ref _gecersiz);
    public int AcikAkis => _akislar.Count;

    public void Isle(in IpParcasi p, DateTime alindiUtc)
    {
        if (p.Proto == "UDP")
        {
            if (p.Yuk.IsEmpty) return;
            var paket = Cerceveleyici.Coz(p.Yuk.Span);
            if (paket is null) { Interlocked.Increment(ref _gecersiz); return; }
            Gonder(paket, alindiUtc, p);
            return;
        }

        var anahtar = (p.Kaynak, p.KaynakPort);
        if (p.Rst || p.Fin) { _akislar.TryRemove(anahtar, out _); return; }
        var akis = _akislar.GetOrAdd(anahtar, _ => new Akis());
        lock (akis)
        {
            akis.Son = alindiUtc;
            if (p.Syn) { akis.Beklenen = p.Sira + 1; return; }
            if (p.Yuk.IsEmpty) return;
            var yuk = p.Yuk.Span;
            if (akis.Beklenen is { } beklenen)
            {
                var fark = (int)(p.Sira - beklenen);
                if (fark < 0)
                {
                    if (-fark >= yuk.Length) return;   // tamamen yeniden gönderim
                    yuk = yuk[(-fark)..];               // kısmen yeni
                }
                else if (fark > 0) log.LogDebug("TCP boşluk {Ip}:{Port} {Fark} bayt", p.Kaynak, p.KaynakPort, fark);
            }
            akis.Beklenen = p.Sira + (uint)p.Yuk.Length;
            foreach (var paket in akis.Cerceve.Ekle(yuk)) Gonder(paket, alindiUtc, p);
        }
    }

    /// <summary>Uzun süredir sessiz TCP akışlarını bırakır (bağlantı kapanışı kaçırılmışsa).</summary>
    public void Temizle(TimeSpan sure)
    {
        var sinir = DateTime.UtcNow - sure;
        foreach (var (k, a) in _akislar) if (a.Son < sinir) _akislar.TryRemove(k, out _);
    }

    private void Gonder(Paket paket, DateTime alindiUtc, in IpParcasi p)
    {
        Interlocked.Increment(ref _paket);
        var g = new GelenPaket(paket, alindiUtc, p.Proto, p.Kaynak, p.KaynakPort);
        izleyici.Kaydet(g);
        depo.Ekle(g);
    }
}
