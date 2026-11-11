using Karmobil.Api.Data;

namespace Karmobil.Api.Raporlar;

/// <summary>
/// Bölge raporu (eski: data/_raporBolgeNew.asp, _forms_raporBolge.asp, js report_bolge).
/// Seçilen her araç × her bölge için bölgeye giriş/çıkış ve bölgede kalma süresi listelenir (eski reportRegion yordamının
/// karşılığı: konumlar sırayla gezilir, bölgeye ilk giren satır giriş, sonra bölge dışındaki ilk satır çıkış; aralık sonunda
/// içerideyse çıkış boş). Konumlar RaporKonumlari'ndan (yeni gateway aralığı PostgreSQL'den, GPS saatiyle).
/// Bölge testi eski bolgedeMi3 gibi düzlemde; üçten az köşeli bölge hiçbir konumu içermez. Enerji olayları (E0/E1) atlanır.
/// Bölge: kullanıcının regions kayıtlarından biri (ID ya da adı) veya "all" (tüm bölgeler).
/// Sınırlar (eski istemci): tek araç + tek bölge en fazla 10 gün; çok araç ya da tüm bölgeler en fazla 1 gün;
/// çok araç seçildiğinde yalnızca tek bölge.
/// </summary>
public sealed class BolgeRaporu : IRapor
{
    private const string TumBolgeler =
        "SELECT ID, REGION_NAME, CONVERT(nvarchar(max), NOKTALAR) AS NOKTALAR FROM regions WITH (NOLOCK) WHERE USERID = @kullaniciId";

    private const string TekBolge =
        "SELECT ID, REGION_NAME, CONVERT(nvarchar(max), NOKTALAR) AS NOKTALAR FROM regions WITH (NOLOCK) WHERE USERID = @kullaniciId AND (CONVERT(varchar(20), ID) = @bolge OR REGION_NAME = @bolge)";

    // reportRegion gibi tüm satırlar (reportPosAsc VK paketlerini atar); kolonlar reportPosAsc ile aynı.
    private const string Sorgu = """
        SELECT k.*, c.ID AS CLID, c.PLAKA FROM clients c WITH (NOLOCK), konumlar k WITH (NOLOCK)
        WHERE k.TARIH BETWEEN CONVERT(datetime, @t1, 120) AND CONVERT(datetime, @t2, 120) AND k.CIHAZID = c.CIHAZID AND c.CIHAZID = @cihazId ORDER BY k.TARIH
        """;

    public string Kod => "report_region";
    public string Baslik => "Bölge Raporu";
    public AracSecimi Arac => AracSecimi.Cok;
    public TarihSecimi Tarih => TarihSecimi.Aralik;
    public int AzamiGun => 10;

    public IReadOnlyList<RaporParametre> Parametreler { get; } =
        [new RaporParametre("bolge", "Bölge", "secim", "", [new RaporSecenek("", "Seçiniz"), new RaporSecenek("all", "Hepsi")], Kaynak: "bolgeler")];

    private static readonly IReadOnlyList<RaporKolon> Kolonlar =
    [
        new("plaka", "Plaka"),
        new("bolge", "Bölge"),
        new("giris", "Giriş Tarihi", "tarih"),
        new("giriskonum", "Giriş Konumu"),
        new("cikis", "Çıkış Tarihi", "tarih"),
        new("cikiskonum", "Çıkış Konumu"),
        new("sure", "Bölgede Kalma Süresi", "sure"),
    ];

    public async Task<RaporSonuc> CalistirAsync(RaporIstegi istek, SqlDb db, CancellationToken ct)
    {
        var bolge = istek.Deger("bolge");
        if (bolge is null || bolge.Equals("sec", StringComparison.OrdinalIgnoreCase))
            return new RaporSonuc(Kolonlar, [], "Bölge seçiniz.");

        var tumBolgeler = bolge.Equals("all", StringComparison.OrdinalIgnoreCase)
                          || bolge.Equals("hepsi", StringComparison.OrdinalIgnoreCase);
        var cokArac = istek.Araclar.Count > 1;
        var gun = (istek.Bitis!.Value - istek.Baslangic!.Value).TotalDays;

        if (cokArac && tumBolgeler)
            return new RaporSonuc(Kolonlar, [], "Tüm araçlar seçildiğinde maksimum 1 günlük tarih aralığında ve sadece 1 bölge için sorgulama yapabilirsiniz.");
        if ((cokArac || tumBolgeler) && gun > 1)
            return new RaporSonuc(Kolonlar, [], "Tarih aralığı 1 günden fazla olan sorgulamalar için sadece 1 araç ve 1 bölge seçmelisiniz.");

        // Bölgeler yalnızca kullanıcının kendi regions kayıtlarından.
        var bolgeler = tumBolgeler
            ? await db.SorguAsync(TumBolgeler, new Dictionary<string, object?> { ["kullaniciId"] = istek.Kullanici.Id }, ct)
            : await db.SorguAsync(TekBolge, new Dictionary<string, object?> { ["kullaniciId"] = istek.Kullanici.Id, ["bolge"] = bolge }, ct);
        if (bolgeler.Count == 0)
            return new RaporSonuc(Kolonlar, [], "Bölge bulunamadı.");

        var t1 = RaporIstegi.SqlTarih(istek.Baslangic.Value);
        var t2 = RaporIstegi.SqlTarih(istek.Bitis.Value);
        var satirlar = new List<Dictionary<string, object?>>();

        var poligonlar = bolgeler.Select(b => (Ad: RaporYardimci.Metin(b["REGION_NAME"]) ?? "", Kose: Poligon.Coz(b["NOKTALAR"] as string))).ToList();
        foreach (var arac in istek.Araclar)
        {
            var konumlar = await RaporKonumlari.OkuAsync(istek, db, Sorgu, new Dictionary<string, object?>
            {
                ["cihazId"] = arac.CihazId, ["t1"] = t1, ["t2"] = t2,
            }, arac.CihazId, ct);

            foreach (var (ad, kose) in poligonlar)
            {
                (DateTime Tarih, string? Konum)? giris = null;
                foreach (var k in konumlar)
                {
                    // Enerji olayları (E0/E1) yeni gateway'de son bilinen konumla yazılır.
                    if (k["X"] is null || k["Y"] is null || (k["RAPORKODU"] as string)?.Trim() is "E0" or "E1") continue;
                    var icinde = Poligon.Icinde(kose, Convert.ToDouble(k["X"]), Convert.ToDouble(k["Y"]));
                    if (icinde && giris is null) giris = ((DateTime)k["TARIH"]!, RaporYardimci.Metin(k["KONUM"]));
                    else if (!icinde && giris is { } g)
                    {
                        var cikis = (DateTime)k["TARIH"]!;
                        satirlar.Add(Satir(arac.Plaka, ad, g.Tarih, g.Konum ?? "", cikis, RaporYardimci.Metin(k["KONUM"]) ?? "", (cikis - g.Tarih).TotalSeconds));
                        giris = null;
                    }
                }
                if (giris is { } son) satirlar.Add(Satir(arac.Plaka, ad, son.Tarih, son.Konum ?? "-", null, "-", 0));
            }
        }

        return new RaporSonuc(Kolonlar, satirlar, $"{satirlar.Count} bölge girişi");
    }

    // Süre dakika; eski kod 0 ve altını "-" gösterir.
    private static Dictionary<string, object?> Satir(string plaka, string bolge, DateTime giris, string girisKonum, DateTime? cikis, string cikisKonum, double saniye) => new()
    {
        ["plaka"] = plaka,
        ["bolge"] = bolge,
        ["giris"] = giris,
        ["giriskonum"] = girisKonum,
        ["cikis"] = cikis,
        ["cikiskonum"] = cikisKonum,
        ["sure"] = saniye > 0 ? Math.Round(Math.Truncate(saniye) / 60.0, 2) : null,
    };
}
