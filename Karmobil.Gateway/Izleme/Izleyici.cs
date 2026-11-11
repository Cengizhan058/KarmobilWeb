using System.Collections.Concurrent;
using Karmobil.Gateway.Depo;

namespace Karmobil.Gateway.Izleme;

/// <summary>
/// İzleme sayfası için bellekte tutulan anlık bilgiler: son paketler, cihazların son görülmesi, saniyelik paket sayısı.
/// Eski Delphi penceresindeki "Conf/Conn", cihaz sayısı ve paket akışının karşılığı.
/// </summary>
public sealed class Izleyici
{
    public sealed record PaketOzeti(DateTime Zaman, string Proto, string Kaynak, string Cihaz, string Kod, string? Sira, string Metin);
    private sealed record CihazGorulme(DateTime Son, string Proto);

    private const int SonPaketSayisi = 300;
    private readonly PaketOzeti?[] _son = new PaketOzeti?[SonPaketSayisi];
    private int _sonIndeks;
    private readonly ConcurrentDictionary<string, CihazGorulme> _cihazlar = new();
    private readonly long[] _saniye = new long[120];
    private long _saniyeAnahtar;

    public DateTime Baslangic { get; } = DateTime.UtcNow;

    // Çerçeve bulunamayan UDP datagramları: ne geldiğini görmek için son örnekler (ham hali, onaltılık + okunur metin).
    public sealed record GecersizOrnek(DateTime Zaman, string Kaynak, int Uzunluk, string Hex, string Metin);
    private const int GecersizOrnekSayisi = 50;
    private readonly GecersizOrnek?[] _gecersiz = new GecersizOrnek?[GecersizOrnekSayisi];
    private int _gecersizIndeks;

    // Sunucudan cihaza giden paketler (Delphi'nin komutları): biçimi çıkarmak için son örnekler, tam yük.
    // Cihazın VC (bağlantı kontrolü) paketine yanıt "c" (TCP'de "c\r\n") yalnız sayılır, örnekleri boğmasın.
    public sealed record GidenOrnek(DateTime Zaman, string Proto, string Hedef, int Uzunluk, string Hex, string Metin);
    private const int GidenOrnekSayisi = 1000;
    private readonly GidenOrnek?[] _giden = new GidenOrnek?[GidenOrnekSayisi];
    private int _gidenIndeks;
    private long _vcYanitUdp, _vcYanitTcp, _gidenKomut;

    public long VcYanitUdp => Interlocked.Read(ref _vcYanitUdp);
    public long VcYanitTcp => Interlocked.Read(ref _vcYanitTcp);
    public long GidenKomut => Interlocked.Read(ref _gidenKomut);

    public void GidenKaydet(ReadOnlySpan<byte> yuk, string proto, string hedef, DateTime zamanUtc)
    {
        if (yuk.SequenceEqual("c"u8) || yuk.SequenceEqual("c\r\n"u8))
        {
            Interlocked.Increment(ref proto == "TCP" ? ref _vcYanitTcp : ref _vcYanitUdp);
            return;
        }
        Interlocked.Increment(ref _gidenKomut);
        var parca = yuk[..Math.Min(yuk.Length, 512)];
        var metin = new string(parca.ToArray().Select(b => b is >= 32 and < 127 ? (char)b : '.').ToArray());
        var ornek = new GidenOrnek(zamanUtc, proto, hedef, yuk.Length, Convert.ToHexString(parca), metin);
        lock (_giden)
        {
            _giden[_gidenIndeks] = ornek;
            _gidenIndeks = (_gidenIndeks + 1) % GidenOrnekSayisi;
        }
    }

    public List<GidenOrnek> GidenOrnekler()
    {
        lock (_giden)
            return Enumerable.Range(1, GidenOrnekSayisi).Select(i => _giden[(_gidenIndeks - i + GidenOrnekSayisi) % GidenOrnekSayisi])
                .TakeWhile(o => o is not null).Select(o => o!).ToList();
    }

    public void GecersizKaydet(ReadOnlySpan<byte> yuk, string kaynak, DateTime alindiUtc)
    {
        var parca = yuk[..Math.Min(yuk.Length, 120)];
        var metin = new string(parca.ToArray().Select(b => b is >= 32 and < 127 ? (char)b : '.').ToArray());
        var ornek = new GecersizOrnek(alindiUtc, kaynak, yuk.Length, Convert.ToHexString(parca), metin);
        lock (_gecersiz)
        {
            _gecersiz[_gecersizIndeks] = ornek;
            _gecersizIndeks = (_gecersizIndeks + 1) % GecersizOrnekSayisi;
        }
    }

    public List<GecersizOrnek> GecersizOrnekler()
    {
        lock (_gecersiz)
            return Enumerable.Range(1, GecersizOrnekSayisi).Select(i => _gecersiz[(_gecersizIndeks - i + GecersizOrnekSayisi) % GecersizOrnekSayisi])
                .TakeWhile(o => o is not null).Select(o => o!).ToList();
    }

    public void Kaydet(GelenPaket g)
    {
        var p = g.Paket;
        var metin = p.Konum is { } k
            ? $"{k.Enlem:F5}, {k.Boylam:F5}  {k.HizKmS} km/s  yön {k.YonDerece}  kontak {(k.Kontak ? "açık" : "kapalı")}  GPS {k.TarihUtc.ToLocalTime():HH:mm:ss}"
            : string.Join(" | ", p.Alanlar);
        var ozet = new PaketOzeti(g.AlindiUtc, g.Proto, $"{g.Ip}:{g.Port}", p.CihazId, p.Kod, p.Sira?.ToString(), metin.Length > 160 ? metin[..160] : metin);
        lock (_son)
        {
            _son[_sonIndeks] = ozet;
            _sonIndeks = (_sonIndeks + 1) % SonPaketSayisi;
        }
        _cihazlar[p.CihazId] = new CihazGorulme(g.AlindiUtc, g.Proto);

        var sn = g.AlindiUtc.Ticks / TimeSpan.TicksPerSecond;
        lock (_saniye)
        {
            // Atlanan saniyelerin sayaçlarını sıfırla.
            if (_saniyeAnahtar == 0) _saniyeAnahtar = sn;
            for (var s = _saniyeAnahtar + 1; s <= sn && s - _saniyeAnahtar <= _saniye.Length; s++) _saniye[s % _saniye.Length] = 0;
            if (sn > _saniyeAnahtar) _saniyeAnahtar = sn;
            if (_saniyeAnahtar - sn < _saniye.Length) _saniye[sn % _saniye.Length]++;
        }
    }

    /// <summary>Son n saniyedeki paket sayısı.</summary>
    public long SonSaniyelerde(int n)
    {
        var simdi = DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;
        lock (_saniye)
        {
            long toplam = 0;
            for (var s = simdi - n + 1; s <= simdi; s++)
                if (s <= _saniyeAnahtar && _saniyeAnahtar - s < _saniye.Length) toplam += _saniye[s % _saniye.Length];
            return toplam;
        }
    }

    /// <summary>Son 'sure' içinde paket gönderen cihaz sayısı, taşıma türüne göre.</summary>
    public (int Udp, int Tcp) AktifCihaz(TimeSpan sure)
    {
        var sinir = DateTime.UtcNow - sure;
        int udp = 0, tcp = 0;
        foreach (var (_, c) in _cihazlar)
            if (c.Son >= sinir) { if (c.Proto == "TCP") tcp++; else udp++; }
        return (udp, tcp);
    }

    public int BilinenCihaz => _cihazlar.Count;

    public List<PaketOzeti> SonPaketler(int adet, string? cihaz)
    {
        var liste = new List<PaketOzeti>(adet);
        lock (_son)
        {
            for (var i = 1; i <= SonPaketSayisi && liste.Count < adet; i++)
            {
                var p = _son[(_sonIndeks - i + SonPaketSayisi) % SonPaketSayisi];
                if (p is null) break;
                if (cihaz is null || p.Cihaz.Contains(cihaz, StringComparison.Ordinal)) liste.Add(p);
            }
        }
        return liste;
    }
}
