using Karmobil.Api.Data;

namespace Karmobil.Api.Raporlar;

/// <summary>
/// Esnek rapor (eski: data/_raporEsnek.asp, _forms_raporEsnek.asp).
/// Tek aracın konumlar kayıtları; kontak / hız / ısı / olay-alarm koduna göre süzülür,
/// kullanıcının seçtiği başlıklar (beyaz listeden) gösterilir. İstemci sınırı 7 gün (fark &gt; 7).
/// Eski status_data / fields_data (chr(1) ayrılmış) yerine formdaki her onay kutusu ayrı parametredir.
/// Kayıtlar <see cref="RaporKonumlari"/> ile okunur (yeni gateway aralığı PostgreSQL'den); süzme eski SQL koşullarıyla
/// aynı anlamda bellekte yapılır (NULL hız/ısı koşulu sağlamaz).
/// </summary>
public sealed class EsnekRaporu : IRapor
{
    // Tüm başlık kolonları her zaman okunur; gösterilecekler aşağıdaki beyaz listeyle seçilir.
    // DURUM eski sorguda CASE ile hesaplanıyordu; yeni gateway satırlarında da geçerli olsun diye satırdan hesaplanır.
    private const string Sorgu = """
        SELECT K.ID, K.TARIH, C.PLAKA, K.CIHAZID, C.SOFOR, K.KONUM,
               K.KONTAK, K.HIZ, K.Y, K.X, K.ISI, K.RAPORKODU, K.ALARM
        FROM clients C WITH (NOLOCK), konumlar K WITH (NOLOCK)
        WHERE K.CIHAZID = C.CIHAZID AND C.STATUS = 1 AND C.CIHAZID = @cihazId
          AND K.TARIH BETWEEN CONVERT(smalldatetime, @t1, 120) AND CONVERT(smalldatetime, @t2, 120)
        ORDER BY K.TARIH
        """;

    /// <summary>Olay/alarm onay kutuları → RAPORKODU değerleri (eski: 'VZ' → 'VZ','VM','AH').</summary>
    private static readonly (string Ad, string Baslik, string[] Kodlar)[] Durumlar =
    [
        ("status_vd", "Duruyor", ["VD"]),
        ("status_vh", "Harekete Geçti", ["VH"]),
        ("status_vz", "Hareketli", ["VZ", "VM", "AH"]),
        ("status_g1", "Kontak Açma", ["G1"]),
        ("status_g2", "Kontak Kapama", ["G2"]),
        ("alarms_xd", "Duraklama Alarmı", ["XD"]),
        ("alarms_xh", "Hareket Alarmı", ["XH"]),
        ("alarms_ah", "Hız İhlali", ["AH"]),
        ("alarms_aa", "Panik Alarm", ["AA"]),
        ("alarms_ba", "Bölge İhlali", ["BA"]),
    ];

    /// <summary>Başlık beyaz listesi, eski form sırasıyla: parametre adı, sorgu kolonu, kolon tanımı, varsayılan.</summary>
    private static readonly (string Ad, string Alan, RaporKolon Kolon, bool Varsayilan)[] Alanlar =
    [
        ("fields_tarih", "TARIH", new("tarih", "Tarih", "tarih"), true),
        ("fields_plaka", "PLAKA", new("plaka", "Plaka"), true),
        ("fields_cihazid", "CIHAZID", new("cihazid", "IMEI No"), false),
        ("fields_sofor", "SOFOR", new("surucu", "Sürücü"), false),
        ("fields_konum", "KONUM", new("adres", "Adres"), true),
        ("fields_durum", "DURUM", new("durum", "Durum"), false),
        ("fields_kontak", "KONTAK", new("kontak", "Kontak"), true),
        ("fields_hiz", "HIZ", new("hiz", "Hız", "sayi"), true),
        ("fields_y", "Y", new("enlem", "Enlem", "sayi"), false),
        ("fields_x", "X", new("boylam", "Boylam", "sayi"), false),
        ("fields_isi", "ISI", new("isi", "Isı", "sayi"), false),
        ("fields_raporkodu", "RAPORKODU", new("raporkodu", "Rapor Kodu"), false),
        ("fields_alarm", "ALARM", new("alarm", "Alarm"), false),
    ];

    private static readonly RaporSecenek[] Karsilastirma =
        [new("all", "Hepsi"), new("0", "<"), new("1", "="), new("2", ">")];

    public string Kod => "report_custom";
    public string Baslik => "Esnek Rapor";
    public AracSecimi Arac => AracSecimi.Tek;
    public TarihSecimi Tarih => TarihSecimi.Aralik;
    public int AzamiGun => 7;

    public IReadOnlyList<RaporParametre> Parametreler { get; } =
    [
        new RaporParametre("kontak", "Kontak", "secim", "all", [new("all", "Hepsi"), new("0", "Kapalı"), new("1", "Açık")]),
        new RaporParametre("hiz2", "Hız", "secim", "all", Karsilastirma),
        new RaporParametre("hiz", "Hız değeri", "sayi"),
        new RaporParametre("isi2", "Isı", "secim", "all", Karsilastirma),
        new RaporParametre("isi", "Isı değeri", "sayi"),
        .. Durumlar.Select(d => new RaporParametre(d.Ad, d.Baslik, "onay", "1")),
        .. Alanlar.Select(a => new RaporParametre(a.Ad, a.Kolon.Baslik, "onay", a.Varsayilan ? "1" : "0")),
    ];

    public async Task<RaporSonuc> CalistirAsync(RaporIstegi istek, SqlDb db, CancellationToken ct)
    {
        var secilenAlanlar = Alanlar.Where(a => istek.Onay(a.Ad)).ToList();
        var kolonlar = secilenAlanlar.Select(a => a.Kolon).Append(new RaporKolon("koordinat", "Koordinat", "koordinat")).ToList();

        // Eski istemci denetimleri.
        if (secilenAlanlar.Count == 0)
            return new RaporSonuc(kolonlar, [], "En az 1 adet rapor başlığı seçmelisiniz.");
        var kodlar = Durumlar.Where(d => istek.Onay(d.Ad)).SelectMany(d => d.Kodlar).ToList();
        if (kodlar.Count == 0)
            return new RaporSonuc(kolonlar, [], "En az 1 adet araç durumu veya alarm seçmelisiniz.");

        // Kontak: eski K.kontak='<cint(kontak)>' (metin karşılaştırma).
        int? kontakSecim = null;
        var kontak = istek.Deger("kontak") ?? "all";
        if (kontak != "all")
        {
            if (TamSayi(kontak) is not { } kt) return new RaporSonuc(kolonlar, [], "Geçersiz kontak seçimi.");
            kontakSecim = kt;
        }

        var hizKarsilastir = istek.Deger("hiz2") ?? "all";
        var hizEsik = 0;
        if (hizKarsilastir is "0" or "1" or "2")
        {
            if (TamSayi(istek.Deger("hiz")) is not { } hiz) return new RaporSonuc(kolonlar, [], "Hız değeri giriniz.");
            hizEsik = hiz;
        }

        var isiKarsilastir = istek.Deger("isi2") ?? "all";
        var isiEsik = 0;
        if (isiKarsilastir is "0" or "1" or "2")
        {
            if (TamSayi(istek.Deger("isi")) is not { } isi) return new RaporSonuc(kolonlar, [], "Isı değeri giriniz.");
            isiEsik = isi;
        }

        var arac = istek.Araclar[0];
        var kayitlar = await RaporKonumlari.OkuAsync(istek, db, Sorgu, new Dictionary<string, object?>
        {
            ["cihazId"] = arac.CihazId,
            ["t1"] = RaporIstegi.SqlTarih(istek.Baslangic!.Value),
            ["t2"] = RaporIstegi.SqlTarih(istek.Bitis!.Value),
        }, arac.CihazId, ct);

        var kodKumesi = kodlar.ToHashSet();
        var satirlar = new List<Dictionary<string, object?>>();

        // Eski sıralama: TARIH azalan.
        for (var i = kayitlar.Count - 1; i >= 0; i--)
        {
            var k = kayitlar[i];
            if (!kodKumesi.Contains((k["RAPORKODU"] as string ?? "").Trim())) continue;
            var kontakDeger = TamSayi(Convert.ToString(k["KONTAK"], System.Globalization.CultureInfo.InvariantCulture));
            if (kontakSecim is not null && kontakDeger != kontakSecim) continue;
            if (!Karsilastir(RaporYardimci.Ondalik(k["HIZ"]), hizKarsilastir, hizEsik)) continue;
            if (!Karsilastir(RaporYardimci.Ondalik(k["ISI"]), isiKarsilastir, isiEsik)) continue;

            // Eski: CASE WHEN HIZ < 6 THEN (kontak = '1' ? 'Rolanti' : 'Park') ELSE 'Hareketli'.
            k["DURUM"] = (RaporYardimci.Ondalik(k["HIZ"]) ?? 0) < 6 ? (kontakDeger == 1 ? "Rolanti" : "Park") : "Hareketli";

            var satir = new Dictionary<string, object?>();
            foreach (var a in secilenAlanlar)
            {
                var v = k[a.Alan];
                satir[a.Kolon.Ad] = a.Alan switch
                {
                    "TARIH" => v as DateTime?,
                    "KONTAK" => KontakMetni(v),
                    "HIZ" or "ISI" or "X" or "Y" => RaporYardimci.Ondalik(v),
                    _ => RaporYardimci.Metin(v),
                };
            }
            satir["koordinat"] = RaporYardimci.Koordinat(k["Y"], k["X"]);
            satirlar.Add(satir);
        }

        return new RaporSonuc(kolonlar, satirlar);
    }

    /// <summary>Eski SQL koşulu: 0 &lt;, 1 =, 2 &gt;; diğerleri koşulsuz. Değer NULL ise koşul sağlanmaz.</summary>
    private static bool Karsilastir(double? deger, string karsilastirma, int esik) => karsilastirma switch
    {
        "0" => deger < esik,
        "1" => deger == esik,
        "2" => deger > esik,
        _ => true,
    };

    private static string? KontakMetni(object? v)
    {
        if (v is null) return null;
        return TamSayi(v.ToString()) switch
        {
            0 => "Kapalı",
            1 => "Açık",
            2 => "Yok",
            _ => RaporYardimci.Metin(v),
        };
    }

    /// <summary>VBScript CInt benzeri: sayıya çevirip yarıyı çifte yuvarlar.</summary>
    private static int? TamSayi(string? s) =>
        RaporYardimci.Ondalik(s) is { } d && d is >= -2147483648d and <= 2147483647d
            ? (int)Math.Round(d, MidpointRounding.ToEven)
            : null;
}
