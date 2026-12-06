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
    private readonly ConcurrentDictionary<string, bool> _sonKontak = new();
    private long _paket, _gecersiz;

    public void SonKonumEkle(string cihaz, KonumVerisi k) => _sonKonum.AddOrUpdate(cihaz, k, (_, eski) => k.TarihUtc >= eski.TarihUtc ? k : eski);

    /// <summary>Son paketinde kontağı açık cihazlar ve son konumlarının GPS zamanı (konumu yoksa null).</summary>
    public IEnumerable<(string Cihaz, DateTime? KonumUtc)> KontagiAcik() =>
        _sonKontak.Where(x => x.Value).Select(x => (x.Key, _sonKonum.TryGetValue(x.Key, out var k) ? k.TarihUtc : (DateTime?)null));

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
            foreach (var paket in new Cerceveleyici().Ekle(p.Yuk.Span)) { Isle(paket, alindiUtc, p.Proto, p.Kaynak, p.KaynakPort); bulundu = true; }
            if (!bulundu) Gecersiz(p.Yuk.Span, $"{p.Kaynak}:{p.KaynakPort}", alindiUtc);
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
            foreach (var paket in akis.Cerceve.Ekle(yuk)) Isle(paket, alindiUtc, p.Proto, p.Kaynak, p.KaynakPort);
        }
    }

    /// <summary>Uzun süredir sessiz TCP akışlarını bırakır (bağlantı kapanışı kaçırılmışsa).</summary>
    public void Temizle(TimeSpan sure)
    {
        var sinir = DateTime.UtcNow - sure;
        foreach (var (k, a) in _akislar) if (a.Son < sinir) _akislar.TryRemove(k, out _);
    }

    /// <summary>Çerçevesi bulunamayan UDP datagramı (pasif ve aktif dinleme).</summary>
    public void Gecersiz(ReadOnlySpan<byte> yuk, string kaynak, DateTime alindiUtc)
    {
        Interlocked.Increment(ref _gecersiz);
        izleyici.GecersizKaydet(yuk, kaynak, alindiUtc);
    }

    /// <summary>AT paketlerinden konum satırı türetebilmek için son konumlar (veritabanı yoksa boş başlar, paketlerle dolar).</summary>
    public async Task SonKonumlariYukle(CancellationToken ct)
    {
        try
        {
            var son = await depo.SonKonumlar(ct);
            foreach (var (cihaz, konum) in son) SonKonumEkle(cihaz, konum);
            log.LogInformation("Son konum yüklendi: {Adet} cihaz", son.Count);
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Son konumlar yüklenemedi."); }
    }

    /// <summary>Çözülmüş tek paket: izleme, PostgreSQL, AT türetmesi.</summary>
    public void Isle(Paket paket, DateTime alindiUtc, string proto, IPAddress ip, int port)
    {
        Interlocked.Increment(ref _paket);
        // Veritabanına cihaz numarasıyla yazılır (TCP'nin 17 haneli kimliği → clients.CIHAZID); bellekteki son
        // konum/kontak ve oturumlar ham kimlikle kalır (uyandırma SK'si cihaza eskisi gibi ham kimlikle gider).
        var kayitId = CihazKimligi.Kayit(paket.CihazId);
        var g = new GelenPaket(kayitId == paket.CihazId ? paket : paket with { CihazId = kayitId }, alindiUtc, proto, ip, port);
        izleyici.Kaydet(g);
        depo.Ekle(g);

        if (paket.Konum is { } k)
        {
            // Türetilen satır eski gateway gibi park yerindeki konumu alsın (kontak kapalı kayma son konumu ilerletmez).
            var once = _sonKontak.TryGetValue(paket.CihazId, out var sk) ? sk : (bool?)null;
            _sonKontak[paket.CihazId] = k.Kontak;
            if (!KontakSuzgeci.Suzulur(paket.Kod, k.Kontak, once)) SonKonumEkle(paket.CihazId, k);
        }
        else if (paket.AtTuret(_sonKonum.GetValueOrDefault(paket.CihazId) ?? _sonKonum.GetValueOrDefault(kayitId), alindiUtc) is { } turetilen)
            depo.Ekle(g with { Paket = turetilen with { CihazId = kayitId } });
    }
}
