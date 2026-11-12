using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace Karmobil.Gateway.Adres;

/// <summary>
/// Eski gateway'in adres haritası (Map/default.map, 2017): konuma en yakın yolun hazır adres metni
/// ("Esnaf Cad., Bismil, Diyarbakır, Türkiye"), eski konumlar.KONUM ile aynı kaynak.
/// Dosya biçimi (çözümlenen): yol katmanında her kayıt 01 00 00 00 01 00 00 00 00 00 'E' 'W' ile başlar, ardından n nokta
/// (boylam, enlem; float32), yolun adı (string[100], Delphi kısa dizgisi, cp1254) ve adres (string[254]). Nokta sayısı
/// kayıtta yazmaz, kayıt uzunluğundan çıkar (12 + 8n + 356). Son iki nokta sonraki kaydın ilk iki noktasının kopyası,
/// çizgiye katılmaz. Bazı kayıtlar önceki kaydın noktalarını taşıdığı için eşit uzaklıkta dosyada önce gelen seçilir.
/// 10 Kasım'da 10 aracın 5.890 noktasında eski adresle birebir aynı %69; farkların çoğu birkaç metre içindeki
/// iki yoldan hangisinin seçildiği (eski program kayıtların bir kısmında başka seçim yapıyor, kuralı bilinmiyor).
/// </summary>
public sealed class AdresHaritasi
{
    private static readonly byte[] Baslik = [1, 0, 0, 0, 1, 0, 0, 0, 0, 0, (byte)'E', (byte)'W'];
    private const int SabitKuyruk = 356, AdAlani = 101, EnFazlaNokta = 5000;
    private const float Hucre = 0.01f;
    // Bundan uzun parça bozuk sayılır; ~11 km.
    private const float EnUzunParca = 0.1f;
    // Izgara Türkiye ve çevresi; dışındaki noktası olan kayıtlar alınmaz.
    private const float Bati = 24, Dogu = 46, Guney = 34, Kuzey = 44;

    private readonly float[] _nokta;       // boylam, enlem, boylam, enlem ...
    private readonly int[] _kayitBas;      // kayıt i'nin noktaları: _kayitBas[i] .. _kayitBas[i + 1]
    private readonly int[] _kayitAdres;    // _adresler sırası
    private readonly string[] _adresler;
    private readonly int _x0, _y0, _gen, _yuk;
    // Hücre → parçalar. Parça = başlangıç noktasının sırası j (j → j + 1); tek noktalı kayıtta ~j.
    private readonly int[] _hucreBas, _hucreParca;

    public int KayitSayisi => _kayitAdres.Length;
    public int AdresSayisi => _adresler.Length;

    private AdresHaritasi(float[] nokta, int[] kayitBas, int[] kayitAdres, string[] adresler)
    {
        _nokta = nokta; _kayitBas = kayitBas; _kayitAdres = kayitAdres; _adresler = adresler;
        var parcalar = new List<int>(nokta.Length / 2);
        for (var r = 0; r < kayitAdres.Length; r++)
        {
            int b = kayitBas[r], s = kayitBas[r + 1];
            if (s - b == 1) { parcalar.Add(~b); continue; }
            for (var j = b; j + 1 < s; j++)
                if (MathF.Abs(nokta[2 * j + 2] - nokta[2 * j]) <= EnUzunParca && MathF.Abs(nokta[2 * j + 3] - nokta[2 * j + 1]) <= EnUzunParca)
                    parcalar.Add(j);
        }
        _x0 = Hc(Bati); _y0 = Hc(Guney); _gen = Hc(Dogu) - _x0 + 1; _yuk = Hc(Kuzey) - _y0 + 1;
        // Önce hücre başına say, sonra doldur.
        _hucreBas = new int[_gen * _yuk + 1];
        foreach (var p in parcalar) Hucreler(p, h => _hucreBas[h + 1]++);
        for (var i = 1; i < _hucreBas.Length; i++) _hucreBas[i] += _hucreBas[i - 1];
        _hucreParca = new int[_hucreBas[^1]];
        var dol = (int[])_hucreBas.Clone();
        foreach (var p in parcalar) Hucreler(p, h => _hucreParca[dol[h]++] = p);
    }

    private static int Hc(float v) => (int)MathF.Floor(v / Hucre);

    private void Hucreler(int p, Action<int> isle)
    {
        int j = p < 0 ? ~p : p, k = p < 0 ? j : j + 1;
        int x1 = Hc(MathF.Min(_nokta[2 * j], _nokta[2 * k])) - _x0, x2 = Hc(MathF.Max(_nokta[2 * j], _nokta[2 * k])) - _x0;
        int y1 = Hc(MathF.Min(_nokta[2 * j + 1], _nokta[2 * k + 1])) - _y0, y2 = Hc(MathF.Max(_nokta[2 * j + 1], _nokta[2 * k + 1])) - _y0;
        for (var cx = Math.Max(x1, 0); cx <= Math.Min(x2, _gen - 1); cx++)
            for (var cy = Math.Max(y1, 0); cy <= Math.Min(y2, _yuk - 1); cy++) isle(cx * _yuk + cy);
    }

    public static unsafe AdresHaritasi Yukle(string yol)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var tr = Encoding.GetEncoding(1254);
        using var mm = MemoryMappedFile.CreateFromFile(yol, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        using var g = mm.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        var uzunluk = checked((int)new FileInfo(yol).Length);
        byte* bas = null;
        g.SafeMemoryMappedViewHandle.AcquirePointer(ref bas);
        try
        {
            var v = new ReadOnlySpan<byte>(bas + g.PointerOffset, uzunluk);
            var baslar = new List<int>(2_200_000);
            for (var i = v.IndexOf(Baslik); i >= 0;)
            {
                baslar.Add(i);
                var s = v[(i + Baslik.Length)..].IndexOf(Baslik);
                i = s < 0 ? -1 : i + Baslik.Length + s;
            }
            baslar.Add(uzunluk);

            var nokta = new List<float>(16_000_000);
            var kayitBas = new List<int>(baslar.Count) { 0 };
            var kayitAdres = new List<int>(baslar.Count);
            var adresIndeks = new Dictionary<string, int>();
            var adresler = new List<string>();
            for (var k = 0; k + 1 < baslar.Count; k++)
            {
                int a = baslar[k], n = (baslar[k + 1] - a - Baslik.Length - SabitKuyruk) / 8, c = n - 2;
                if (c < 1 || n > EnFazlaNokta || !Gecerli(v.Slice(a + Baslik.Length, 8 * c))) continue;
                for (var j = 0; j < 2 * c; j++) nokta.Add(BinaryPrimitives.ReadSingleLittleEndian(v[(a + Baslik.Length + 4 * j)..]));
                int t = a + Baslik.Length + 8 * n + AdAlani, al = v[t];
                var adres = tr.GetString(v.Slice(t + 1, Math.Min(al, 254)));
                if (!adresIndeks.TryGetValue(adres, out var ai)) { ai = adresler.Count; adresIndeks[adres] = ai; adresler.Add(adres); }
                kayitAdres.Add(ai);
                kayitBas.Add(nokta.Count / 2);
            }
            return new AdresHaritasi(nokta.ToArray(), kayitBas.ToArray(), kayitAdres.ToArray(), adresler.ToArray());
        }
        finally { g.SafeMemoryMappedViewHandle.ReleasePointer(); }
    }

    private static bool Gecerli(ReadOnlySpan<byte> p)
    {
        for (var j = 0; j < p.Length; j += 8)
        {
            float x = BinaryPrimitives.ReadSingleLittleEndian(p[j..]), y = BinaryPrimitives.ReadSingleLittleEndian(p[(j + 4)..]);
            if (!(x >= Bati && x <= Dogu) || !(y >= Guney && y <= Kuzey)) return false;
        }
        return true;
    }

    /// <summary>En yakın yolun adresi ve uzaklığı (metre); çevrede (≈1 km) yol yoksa null.</summary>
    public (string Adres, double Metre)? Bul(double enlem, double boylam)
    {
        int cx = Hc((float)boylam) - _x0, cy = Hc((float)enlem) - _y0;
        var k = Math.Cos(enlem * Math.PI / 180);
        double enIyi = double.MaxValue; int enIyiParca = 0; var bulundu = false;
        for (var i = cx - 1; i <= cx + 1; i++)
        {
            if (i < 0 || i >= _gen) continue;
            for (var j = cy - 1; j <= cy + 1; j++)
            {
                if (j < 0 || j >= _yuk) continue;
                var h = i * _yuk + j;
                for (var s = _hucreBas[h]; s < _hucreBas[h + 1]; s++)
                {
                    var p = _hucreParca[s];
                    var d = ParcaUzaklik(p, boylam, enlem, k);
                    if (d < enIyi || d == enIyi && Sira(p) < Sira(enIyiParca)) { enIyi = d; enIyiParca = p; bulundu = true; }
                }
            }
        }
        if (!bulundu) return null;
        var r = Array.BinarySearch(_kayitBas, Sira(enIyiParca));
        if (r < 0) r = ~r - 1;
        return (_adresler[_kayitAdres[r]], Math.Sqrt(enIyi) * 111320);
    }

    private static int Sira(int p) => p < 0 ? ~p : p;

    // Parçaya uzaklığın karesi (derece², boylam cos(enlem) ile ölçeklenmiş).
    private double ParcaUzaklik(int p, double px, double py, double k)
    {
        int j = Sira(p), e = p < 0 ? j : j + 1;
        double ax = (_nokta[2 * j] - px) * k, ay = _nokta[2 * j + 1] - py;
        double bx = (_nokta[2 * e] - px) * k, by = _nokta[2 * e + 1] - py;
        double dx = bx - ax, dy = by - ay, l = dx * dx + dy * dy;
        var t = l == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / l, 0, 1);
        double qx = ax + t * dx, qy = ay + t * dy;
        return qx * qx + qy * qy;
    }
}
