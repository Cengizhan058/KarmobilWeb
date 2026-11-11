namespace Karmobil.Gateway.Alarm;

/// <summary>Alarm değerlendirmesine giren konum satırı (PostgreSQL konum tablosundan). Tarih UTC.</summary>
public sealed record AlarmKonum(long Id, string CihazId, DateTime Tarih, string Kod, double Enlem, double Boylam, int Hiz, bool Kontak, double? Km);

/// <summary>Üretilen alarm (alarm tablosuna yazılır). Kod eski konumlar.RAPORKODU, Baslik eski ALARM alanıdır.</summary>
public sealed record AlarmKaydi(string CihazId, DateTime Tarih, string Kod, string Baslik, AlarmKonum Konum);

/// <summary>Bir aracın alarm ayarları (eski cihazalarm / cihazsensor / cihazkomut satırları).</summary>
public sealed record AracAlarmlari(
    string Plaka,
    int? HizSiniri,                 // PH: NUM2 km/s
    SureliAlarm? Hareket,           // XH
    SureliAlarm? Duraklama,         // XD
    SureliAlarm? Rolanti,           // XR (saat aralığı yok)
    bool Enerji,                    // XE
    IReadOnlyList<BolgeAlarmi> Bolgeler);

/// <summary>Gecikme saniyesi ve saat aralığı (eski STR1/STR2 saat; "-" ya da boş = her saat).</summary>
public sealed record SureliAlarm(int GecikmeSn, int? Saat1, int? Saat2);

/// <summary>BA satırı: Tur 1 = giriş, 2 = çıkış, 3 = ikisi. Anahtar = NUM3 (kullanıcı) + bölge.</summary>
public sealed record BolgeAlarmi(string Anahtar, int Tur, string Ad, IReadOnlyList<(double Boylam, double Enlem)> Kose, int? Saat1, int? Saat2);

/// <summary>
/// Eski checkAlarmsMain + checkAlarms (MSSQL işi) mantığı, bu kez her konum paketi sırayla değerlendirilerek:
///   PH hız: kontak açık ve hız ≥ sınır olunca AH "HIZ ALARMI", hız sınırın altına inene kadar tekrar etmez.
///   XH hareket: kontak açık ve hız &gt; 5 olunca (saat aralığında) gecikme sonunda "HAREKET ALARMI"; kontak kapalı durunca sıfırlanır.
///   XD duraklama: kontak kapalı ve hız &lt; 6 olunca (saat aralığında) gecikme sonunda "DURAKLAMA ALARMI"; harekette sıfırlanır.
///   XR rölanti: kontak açık ve hız &lt; 6 olunca gecikme sonunda "RÖLANTİ ALARMI"; kontak kapanınca ya da harekette sıfırlanır.
///   XE enerji: E1 (akü enerjisi kesildi) paketi gelince "ENERJİ KESİLDİ".
///   BA bölge: bölgeye girişte / çıkışta "BÖLGE GİRİŞ (ÇIKIŞ) ALARMI (ad)".
/// Farklar: eski iş anlık son durumu birkaç saniyede bir okuyordu, arada kalan paketleri görmüyordu. Eski işte saat aralığı "-"
/// olan bölge alarmı dönüşüm hatası verip hiç çalışmıyordu (burada her saat geçerli). Yalnız giriş alarmlı bölgede eski durum
/// çıkışta sıfırlanmadığından alarm bir kez çalıyordu; burada her girişte çalar. Açılışta ve ayar eklenince ilk görülen durum
/// alarm üretmeden başlangıç kabul edilir (eski iş durumu tabloda saklıyordu); 10 dakikadan eski paketler yalnız durumu günceller.
/// Enerji olayları (E0/E1) sunucu saatiyle ve son bilinen hız/kontakla yazıldığından durum hesabına girmez; AT türetmedir.
/// </summary>
public sealed class AlarmMotoru
{
    public static readonly TimeSpan EskiPaket = TimeSpan.FromMinutes(10);

    private sealed class AracDurumu
    {
        public DateTime SonTarih = DateTime.MinValue;
        public bool? SonKontak;
        public bool? HizAsimi;
        public bool? HareketKuruldu, DuraklamaKuruldu, RolantiKuruldu;
        public readonly Dictionary<string, bool> BolgeIcinde = [];
        public readonly Dictionary<string, (DateTime Zaman, string Baslik, AlarmKonum Konum)> Zamanlayici = [];
    }

    private readonly Dictionary<string, AracDurumu> _durum = [];

    public int BekleyenZamanlayici => _durum.Values.Sum(d => d.Zamanlayici.Count);

    /// <summary>Bir konum satırını işler; hemen oluşan alarmları ekler. Satırlar cihaz başına geliş sırasıyla verilmeli.</summary>
    public void Isle(AlarmKonum k, AracAlarmlari a, DateTime simdi, List<AlarmKaydi> cikti)
    {
        if (!_durum.TryGetValue(k.CihazId, out var d)) _durum[k.CihazId] = d = new AracDurumu();
        var sessiz = simdi - k.Tarih > EskiPaket;

        if (k.Kod == "E1")
        {
            if (a.Enerji && !sessiz) cikti.Add(new(k.CihazId, k.Tarih, "XE", "ENERJİ KESİLDİ", k));
            return;
        }
        if (k.Kod is "E0" or "AT") return;
        // Geç gelen (cihazda bekletilmiş) eski paket son durumu geri almasın.
        if (k.Tarih < d.SonTarih) return;
        d.SonTarih = k.Tarih;
        // Eski alarm işi clients'taki son konumu okurdu: kontak kapalı park kayması ona hiç yansımazdı.
        var suzulur = Protokol.KontakSuzgeci.Suzulur(k.Kod, k.Kontak, d.SonKontak);
        d.SonKontak = k.Kontak;
        if (suzulur) return;

        var duruyor = k.Hiz < 6;
        var hareketli = k.Hiz > 5 && k.Kontak;

        // Hız: PH sınırı cihaza da gönderildiğinden cihaz sınırı aşınca kendisi AH paketi yollar (eski raporlardaki "HIZ ALARMI"
        // satırları bunlar, aşım boyunca birkaç saniyede bir). Aşım dönemi başına tek alarm: AH paketi ya da sınır aşımıyla başlar,
        // hız sınırın altına inince (sınır tanımlı değilse AH olmayan ilk paketle) biter.
        var asim = k.Kontak && (k.Kod == "AH" || (a.HizSiniri is { } sinir && k.Hiz >= sinir));
        if (asim && d.HizAsimi == false && !sessiz) cikti.Add(new(k.CihazId, k.Tarih, "AH", "HIZ ALARMI", k));
        if (asim) d.HizAsimi = true;
        else if (a.HizSiniri is null || k.Hiz < a.HizSiniri) d.HizAsimi = false;
        else d.HizAsimi ??= false;

        // Süreli alarmlar: ilk görülen durum (null) alarm kurmadan başlangıç kabul edilir.
        if (duruyor && !k.Kontak)
        {
            Kur(d, ref d.DuraklamaKuruldu, a.Duraklama, "XD", "DURAKLAMA ALARMI", k, sessiz);
            Sifirla(d, ref d.HareketKuruldu, a.Hareket, "XH");
            Sifirla(d, ref d.RolantiKuruldu, a.Rolanti, "XR");
        }
        if (duruyor && k.Kontak) Kur(d, ref d.RolantiKuruldu, a.Rolanti, "XR", "RÖLANTİ ALARMI", k, sessiz);
        if (hareketli)
        {
            Kur(d, ref d.HareketKuruldu, a.Hareket, "XH", "HAREKET ALARMI", k, sessiz);
            Sifirla(d, ref d.DuraklamaKuruldu, a.Duraklama, "XD");
            Sifirla(d, ref d.RolantiKuruldu, a.Rolanti, "XR");
        }

        // BA bölge alarmları
        var anahtarlar = new HashSet<string>();
        foreach (var b in a.Bolgeler)
        {
            anahtarlar.Add(b.Anahtar);
            var icinde = Poligon.Icinde(b.Kose, k.Boylam, k.Enlem);
            if (d.BolgeIcinde.TryGetValue(b.Anahtar, out var onceki) && onceki != icinde && !sessiz && SaatIcinde(k.Tarih, b.Saat1, b.Saat2))
            {
                if (icinde && b.Tur is 1 or 3) cikti.Add(new(k.CihazId, k.Tarih, "BA", $"BÖLGE GİRİŞ ALARMI ({b.Ad})", k));
                if (!icinde && b.Tur is 2 or 3) cikti.Add(new(k.CihazId, k.Tarih, "BA", $"BÖLGE ÇIKIŞ ALARMI ({b.Ad})", k));
            }
            d.BolgeIcinde[b.Anahtar] = icinde;
        }
        foreach (var eski in d.BolgeIcinde.Keys.Where(x => !anahtarlar.Contains(x)).ToList()) d.BolgeIcinde.Remove(eski);
    }

    /// <summary>Süresi dolan zamanlayıcıların alarmlarını ekler (eski checkAlarms).</summary>
    public void Tik(DateTime simdi, List<AlarmKaydi> cikti)
    {
        foreach (var (cihaz, d) in _durum)
            foreach (var (kod, z) in d.Zamanlayici.Where(x => x.Value.Zaman <= simdi).ToList())
            {
                d.Zamanlayici.Remove(kod);
                cikti.Add(new(cihaz, z.Konum.Tarih, kod, z.Baslik, z.Konum));
            }
    }

    private static void Kur(AracDurumu d, ref bool? kuruldu, SureliAlarm? ayar, string kod, string baslik, AlarmKonum k, bool sessiz)
    {
        if (ayar is null) { kuruldu = null; d.Zamanlayici.Remove(kod); return; }
        if (kuruldu is null) { kuruldu = true; return; }
        if (kuruldu == true || !SaatIcinde(k.Tarih, ayar.Saat1, ayar.Saat2)) return;
        kuruldu = true;
        if (!sessiz) d.Zamanlayici[kod] = (k.Tarih.AddSeconds(ayar.GecikmeSn), baslik, k);
    }

    private static void Sifirla(AracDurumu d, ref bool? kuruldu, SureliAlarm? ayar, string kod)
    {
        kuruldu = ayar is null ? null : false;
        d.Zamanlayici.Remove(kod);
    }

    /// <summary>
    /// Eski isAlarmTime: yerel saat [Saat1, Saat2] aralığında mı; Saat1 ≥ Saat2 ise gece yarısını aşan aralık.
    /// Eskisi gibi uçlar dahil ve Saat2 tam saat (ör. 0-7 → 00:00-07:00).
    /// </summary>
    public static bool SaatIcinde(DateTime tarihUtc, int? saat1, int? saat2)
    {
        if (saat1 is not { } s1 || saat2 is not { } s2) return true;
        var yerel = TimeZoneInfo.ConvertTimeFromUtc(tarihUtc, Istanbul);
        var dk = yerel.Hour * 60 + yerel.Minute + yerel.Second / 60.0;
        return s1 < s2 ? dk >= s1 * 60 && dk <= s2 * 60 : dk >= s1 * 60 || dk <= s2 * 60;
    }

    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Turkey Standard Time" : "Europe/Istanbul");
}

public static class Poligon
{
    /// <summary>Eski regions.NOKTALAR: "boylamxenlem_boylamxenlem_..." (son köşeden sonra da "_").</summary>
    public static List<(double Boylam, double Enlem)> Coz(string? noktalar)
    {
        var kose = new List<(double, double)>();
        foreach (var p in (noktalar ?? "").Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var xy = p.Split('x');
            if (xy.Length == 2 && double.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
                && double.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y))
                kose.Add((x, y));
        }
        return kose;
    }

    /// <summary>Işın kesişimi ile nokta poligonun içinde mi (düzlemde; bölgeler küçük olduğundan yeterli).</summary>
    public static bool Icinde(IReadOnlyList<(double Boylam, double Enlem)> kose, double boylam, double enlem)
    {
        if (kose.Count < 3) return false;
        var icinde = false;
        for (int i = 0, j = kose.Count - 1; i < kose.Count; j = i++)
        {
            var (xi, yi) = kose[i];
            var (xj, yj) = kose[j];
            if ((yi > enlem) != (yj > enlem) && boylam < (xj - xi) * (enlem - yi) / (yj - yi) + xi) icinde = !icinde;
        }
        return icinde;
    }
}
