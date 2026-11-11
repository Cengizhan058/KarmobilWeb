using System.Text;

namespace Karmobil.Gateway.Protokol;

/// <summary>
/// Bayt akışından paketleri ayırır. UDP'de her datagram tek pakettir; TCP'de paketler bölünüp birleşebilir ve
/// modem artığı ("AT+CIPSEND=...") araya karışabilir: STX (02) aranır, uzunluk alanıyla paket sonu bulunur.
/// TCP bağlantısı başına bir örnek kullanılır (iş parçacığı güvenli değil).
/// </summary>
public sealed class Cerceveleyici
{
    private const byte Stx = 0x02, Soh = 0x01, Lf = 0x0A, Gs = 0x1D;
    private const int EnBuyukUzunluk = 4096;
    private static readonly Encoding Metin = Encoding.Latin1;

    private byte[] _tampon = new byte[1024];
    private int _dolu;

    /// <summary>Atılan (paket olmayan) bayt sayısı; izleme için.</summary>
    public long AtilanBayt { get; private set; }

    public IEnumerable<Paket> Ekle(ReadOnlySpan<byte> veri)
    {
        if (_dolu + veri.Length > _tampon.Length) Array.Resize(ref _tampon, Math.Max(_tampon.Length * 2, _dolu + veri.Length));
        veri.CopyTo(_tampon.AsSpan(_dolu));
        _dolu += veri.Length;

        var paketler = new List<Paket>();
        var i = 0;
        while (true)
        {
            var stx = Array.IndexOf(_tampon, Stx, i, _dolu - i);
            if (stx < 0) { AtilanBayt += _dolu - i; i = _dolu; break; }
            AtilanBayt += stx - i;
            i = stx;
            if (_dolu - i < 6) break; // başlık tamamlanmadı, sonraki veriyi bekle
            if (!Uzunluk(_tampon.AsSpan(i + 1, 4), out var uzunluk) || _tampon[i + 5] != Soh || uzunluk > EnBuyukUzunluk)
            {
                i++; AtilanBayt++; continue; // sahte STX
            }
            var toplam = 5 + uzunluk;
            if (_dolu - i < toplam) break; // paketin devamı gelmedi
            var p = Coz(_tampon.AsSpan(i, toplam));
            if (p is not null) paketler.Add(p); else AtilanBayt += toplam;
            i += toplam;
        }

        if (i > 0)
        {
            Buffer.BlockCopy(_tampon, i, _tampon, 0, _dolu - i);
            _dolu -= i;
        }
        // Çöp birikmesin: bekleyen veri makul bir paket boyunu aşarsa at.
        if (_dolu > EnBuyukUzunluk + 5) { AtilanBayt += _dolu; _dolu = 0; }
        return paketler;
    }

    /// <summary>Tek ve tam bir paketi çözer (UDP datagramı ya da geri oynatma). Geçersizse null.</summary>
    public static Paket? Coz(ReadOnlySpan<byte> p)
    {
        if (p.Length < 8 || p[0] != Stx || p[5] != Soh) return null;
        var govde = p[6..];
        // Sondaki ayırıcı (0D / '!') ve olası boşluklar atılır.
        while (govde.Length > 0 && govde[^1] is 0x0D or 0x0A or (byte)'!' or 0x00) govde = govde[..^1];

        var metin = Metin.GetString(govde);
        var parca = metin.Split((char)Lf);
        // KOD | SIRA | (boş) | CIHAZID | alanlar
        if (parca.Length < 4) return null;
        var kod = parca[0].Trim();
        int? sira = int.TryParse(parca[1].Trim(), out var s) ? s : null;
        var cihaz = parca[3].Trim();
        var alanlar = parca.Length > 4 ? string.Join((char)Lf, parca[4..]).Split((char)Gs) : [];
        // Kayıt paketi (RI, yeniden bağlanınca) bir LF fazla: KOD | SIRA | (boş) | (boş) | CIHAZID 1D değer.
        if (cihaz.Length == 0 && alanlar.Length > 1) { cihaz = alanlar[0].Trim(); alanlar = alanlar[1..]; }
        if (kod.Length is < 1 or > 4 || cihaz.Length == 0) return null;
        return new Paket(kod, sira, cihaz, alanlar, Metin.GetString(p));
    }

    private static bool Uzunluk(ReadOnlySpan<byte> b, out int sonuc)
    {
        sonuc = 0;
        foreach (var c in b)
        {
            if (c is < (byte)'0' or > (byte)'9') return false;
            sonuc = sonuc * 10 + (c - '0');
        }
        return true;
    }
}
