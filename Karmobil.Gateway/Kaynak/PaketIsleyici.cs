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
    // AT paketinden konum satırı türetmek için her cihazın son bilinen konumu (açılışta cihaz_durum'dan yüklenir).
    private readonly ConcurrentDictionary<string, KonumVerisi> _sonKonum = new();
    private long _paket, _gecersiz;

    public void SonKonumEkle(string cihaz, KonumVerisi k) => _sonKonum.AddOrUpdate(cihaz, k, (_, eski) => k.TarihUtc >= eski.TarihUtc ? k : eski);

    public long PaketSayisi => Interlocked.Read(ref _paket);
    public long GecersizSayisi => Interlocked.Read(ref _gecersiz);
    public int AcikAkis => _akislar.Count;

    public void Isle(in IpParcasi p, DateTime alindiUtc)
    {
        if (p.Proto == "UDP")
        {
            if (p.Yuk.IsEmpty) return;
            // Datagramın başında modem artığı ("AT+CIPSEND=...") ya da içinde birden çok paket olabilir: STX aranarak ayrılır.
            var bulundu = false;
            foreach (var paket in new Cerceveleyici().Ekle(p.Yuk.Span)) { Gonder(paket, alindiUtc, p); bulundu = true; }
            if (!bulundu)
            {
                Interlocked.Increment(ref _gecersiz);
                izleyici.GecersizKaydet(p.Yuk.Span, $"{p.Kaynak}:{p.KaynakPort}", alindiUtc);
            }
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

        if (paket.Konum is { } k) SonKonumEkle(paket.CihazId, k);
        else if (paket.AtTuret(_sonKonum.GetValueOrDefault(paket.CihazId), alindiUtc) is { } turetilen)
            depo.Ekle(g with { Paket = turetilen });
    }
}
