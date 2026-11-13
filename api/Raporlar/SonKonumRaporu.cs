using Karmobil.Api.Data;

namespace Karmobil.Api.Raporlar;

/// <summary>
/// Son konumlar (eski: data/_raporSonKonum.asp; istemci report_last).
/// Kullanıcının (userclients) aktif araçlarının son durumunu listeler. Eski ekranda araç/tarih seçimi yoktu;
/// üst menüdeki filo (groupId) ve durum süzgeci (filterId) parametre olarak gelir.
/// Durum kuralı: son sinyal 24 saatten eskiyse "Veri Yok", hız &lt; 5 ise kontağa göre Rolanti/Park, değilse Hareketli.
/// Sinyal zamanı, hız, kontak, km sayacı ve adres yeni gateway'in cihaz_durum tablosu daha yeniyse oradan (bkz. CanliDurum);
/// bu durumda POI (checkPOI) de yeni konumla yeniden bakılır.
/// </summary>
public sealed class SonKonumRaporu : IRapor
{
    private const string Sorgu = """
        SELECT c.ID, c.CIHAZID, c.PLAKA, c.DVRIPNO, c.KONTROLTARIH, c.SKTARIH, c.SKMESAFE, c.KONTAK,
               dbo.kadranKm(c.CIHAZID) AS KADRAN_KM,
               (CASE WHEN ABS(DATEDIFF(hour, c.KONTROLTARIH, GETDATE())) > 24 THEN 'Veri Yok'
                     ELSE CASE WHEN c.CURRENTSPEED < 5 THEN CASE WHEN c.KONTAK = '1' THEN 'Rolanti' ELSE 'Park' END
                               ELSE 'Hareketli' END END) AS DURUM,
               DATEDIFF(minute, c.LASTSTOP, GETDATE()) AS PARKSURESI,
               c.HATA, c.GPSHATA, c.CURRENTSPEED,
               dbo.checkPOI(@kullaniciId, c.SKX, c.SKY) AS POI, c.SKKONUM,
               dbo.surucuBul(@kullaniciId, c.SOFOR) AS CSURUCU,
               dbo.filoBul(@kullaniciId, c.ID) AS FILOADI
        FROM clients c WITH (NOLOCK), userclients u WITH (NOLOCK)
        WHERE c.STATUS = 1 AND u.USERID = @kullaniciId AND c.ID = u.CLIENTID
          AND (@grupId IS NULL OR c.ID IN (SELECT CLIENTID FROM groupmembers WITH (NOLOCK) WHERE GROUPID = @grupId))
        ORDER BY c.KONTROLTARIH DESC
        """;

    public string Kod => "report_last";
    public string Baslik => "Son Konumlar";
    public AracSecimi Arac => AracSecimi.Yok;
    public TarihSecimi Tarih => TarihSecimi.Yok;
    public int AzamiGun => 0;

    public IReadOnlyList<RaporParametre> Parametreler { get; } =
    [
        new RaporParametre("filterId", "Durum", "secim", "all",
        [
            new RaporSecenek("all", "Hepsi"),
            new RaporSecenek("hareketli", "Hareketli"),
            new RaporSecenek("park", "Park"),
            new RaporSecenek("rolanti", "Rölanti"),
            new RaporSecenek("veri_yok", "Veri Yok"),
        ]),
        new RaporParametre("groupId", "Filo", "secim", "all", [new RaporSecenek("all", "Hepsi")], Kaynak: "gruplar"),
    ];

    public async Task<RaporSonuc> CalistirAsync(RaporIstegi istek, SqlDb db, CancellationToken ct)
    {
        var filtre = istek.Deger("filterId") ?? "all";
        var grup = istek.Deger("groupId");
        int? grupId = null;
        if (grup is not null && grup != "all" && int.TryParse(grup, out var g)) grupId = g;

        var kayitlar = await db.SorguAsync(Sorgu, new Dictionary<string, object?>
        {
            ["kullaniciId"] = istek.Kullanici.Id.ToString(),
            ["grupId"] = grupId,
        }, ct);

        var canli = istek.Pg is { } pg
            ? await CanliDurum.OkuAsync(pg, kayitlar.Select(k => (k["CIHAZID"] as string ?? "").Trim()), ct)
            : null;
        var simdi = DateTime.Now;
        if (canli is not null)
        {
            foreach (var k in kayitlar)
                if (canli.GetValueOrDefault((k["CIHAZID"] as string ?? "").Trim()) is { } d) CanliUygula(k, d, simdi);
            await PoiYenile(db, istek.Kullanici.Id, kayitlar, ct);
        }

        var satirlar = new List<Dictionary<string, object?>>();
        foreach (var k in kayitlar)
        {
            var hizHam = k["CURRENTSPEED"] is { } h ? Convert.ToInt64(h) : 0L;
            var konum = RaporYardimci.Metin($"{k["POI"]} {k["SKKONUM"]}");
            if ((k["HATA"] as string)?.Trim() == "9") konum = "GPRS Bağlantı Hatası";
            var gpsHata = (k["GPSHATA"]?.ToString() ?? "0").Trim();
            if (gpsHata != "0" && hizHam != 20) konum = "GPS Hatası - Konum verisi alınamıyor";

            var hiz = hizHam < 6 ? 0 : hizHam;
            var durum = (k["DURUM"] as string ?? "").Trim();

            var goster = filtre switch
            {
                "hareketli" => durum == "Hareketli",
                "park" => durum == "Park",
                "rolanti" => durum == "Rolanti",
                "veri_yok" => durum == "Veri Yok",
                _ => true,
            };
            if (!goster) continue;

            if (durum == "Park" && k["PARKSURESI"] is { } p)
                durum = ZamanCevir3(Convert.ToInt64(p)).TrimEnd() + "'dır park halinde";

            var dvr = RaporYardimci.Metin(k["DVRIPNO"]);
            satirlar.Add(new()
            {
                ["tarih"] = k["KONTROLTARIH"] as DateTime?,
                ["plaka"] = RaporYardimci.Metin(k["PLAKA"]),
                ["filo"] = RaporYardimci.Metin(k["FILOADI"]),
                ["surucu"] = RaporYardimci.Metin(k["CSURUCU"]),
                ["kmsayaci"] = RaporYardimci.Ondalik(k["KADRAN_KM"]),
                ["konum"] = konum,
                ["hiz"] = hiz,
                ["durum"] = durum,
                ["dvr"] = dvr == "1.1.1.1" ? null : dvr,
            });
        }

        // Eski sıra (KONTROLTARIH azalan) yeni gateway'in sinyal zamanıyla yeniden kurulur.
        if (canli is not null) satirlar = satirlar.OrderByDescending(s => s["tarih"] as DateTime?).ToList();

        return new RaporSonuc(
            [
                new("tarih", "Tarih", "tarih"),
                new("plaka", "Plaka"),
                new("filo", "Filo"),
                new("surucu", "Sürücü"),
                new("kmsayaci", "KM Sayacı", "km"),
                new("konum", "Konum"),
                new("hiz", "Hız", "sayi"),
                new("durum", "Durum"),
                new("dvr", "DVR"),
            ],
            satirlar);
    }

    /// <summary>
    /// Yeni gateway'in son durumu: sinyal zamanı daha yeniyse KONTROLTARIH, konumu eski kaydın gecikme payı içinde ya da
    /// daha yeniyse hız/kontak ve km sayacı (KADRAN_KM = eski kadran + sayaç farkı) güncellenir, DURUM yeniden hesaplanır.
    /// </summary>
    private static void CanliUygula(Dictionary<string, object?> k, Dictionary<string, object?> d, DateTime simdi)
    {
        if (d["son_sinyal"] is DateTime sinyal && (k["KONTROLTARIH"] is not DateTime eski || sinyal > eski))
            k["KONTROLTARIH"] = sinyal;
        if (d["konum_tarih"] is DateTime konumTarihi &&
            (k["SKTARIH"] is not DateTime skTarih || konumTarihi >= skTarih - CanliDurum.EskiGecikmePayi))
        {
            k["CURRENTSPEED"] = d["hiz"] is null ? 0 : Convert.ToInt64(d["hiz"]);
            if (d["adres"] is string adres) k["SKKONUM"] = adres;
            if (d["enlem"] is { } enlem && d["boylam"] is { } boylam) k["YENI_KONUM"] = (Convert.ToDouble(boylam), Convert.ToDouble(enlem));
            if (d["kontak"] is bool kontak) k["KONTAK"] = kontak ? "1" : "0";
            if (d["km"] is { } km && RaporYardimci.Ondalik(k["SKMESAFE"]) is { } skMesafe && RaporYardimci.Ondalik(k["KADRAN_KM"]) is { } kadran)
            {
                var fark = (Convert.ToDouble(km) * 1000 - skMesafe) / 1000;
                if (fark > 0) k["KADRAN_KM"] = Math.Round(kadran + fark);
            }
        }

        var hiz = Convert.ToInt64(k["CURRENTSPEED"] ?? 0);
        k["DURUM"] = k["KONTROLTARIH"] is not DateTime t || Math.Abs((simdi - t).TotalHours) > 24 ? "Veri Yok"
            : hiz < 5 ? ((k["KONTAK"]?.ToString() ?? "").Trim() == "1" ? "Rolanti" : "Park")
            : "Hareketli";
    }

    /// <summary>Yeni konumu kullanılan araçların POI'si (eski checkPOI, SKX = boylam, SKY = enlem sırasıyla) tek sorguda.</summary>
    private static async Task PoiYenile(SqlDb db, int kullaniciId, List<Dictionary<string, object?>> kayitlar, CancellationToken ct)
    {
        // SQL Server parametre sınırı (2100) için 500'lük parçalar.
        foreach (var yeni in kayitlar.Where(k => k.ContainsKey("YENI_KONUM")).Chunk(500))
        {
            var p = new Dictionary<string, object?> { ["kullaniciId"] = kullaniciId.ToString() };
            var degerler = new List<string>();
            for (var i = 0; i < yeni.Length; i++)
            {
                var (x, y) = ((double, double))yeni[i]["YENI_KONUM"]!;
                p[$"x{i}"] = x; p[$"y{i}"] = y;
                degerler.Add($"({i}, @x{i}, @y{i})");
            }
            var poi = await db.SorguAsync(
                $"SELECT v.i, dbo.checkPOI(@kullaniciId, v.x, v.y) AS POI FROM (VALUES {string.Join(", ", degerler)}) v(i, x, y)", p, ct);
            foreach (var s in poi) yeni[Convert.ToInt32(s["i"])]["POI"] = s["POI"];
        }
    }

    /// <summary>Eski zamanCevir3: dakikayı "X sa Y dk " biçimine çevirir.</summary>
    private static string ZamanCevir3(long dk)
    {
        var saat = dk >= 60 ? dk / 60 : 0;
        var dakika = dk < 60 ? dk : dk - saat * 60;
        var s = dakika >= 0 ? $"{dakika} dk " : "";
        if (saat > 0 && dk >= 60) s = $"{saat} sa " + s;
        return s;
    }
}
