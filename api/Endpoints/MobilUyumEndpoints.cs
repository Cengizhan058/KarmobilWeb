using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;
using Karmobil.Api.Auth;
using Karmobil.Api.Data;
using Karmobil.Api.Models;
using Karmobil.Api.Raporlar;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Mağazadaki mobil uygulamanın (KarmobilRN 1.1) çağırdığı eski ASP adresleri, aynı adres ve aynı cevap biçimiyle.
/// Uygulama m.karmobil.com'dan giriş / araçlar / anlık konum / geçmiş, takip.karmobil.com'dan aktivite ve alarm raporu alır;
/// iki alan adı da bu API'ye yönlenince uygulama güncellenmeden çalışır. Veri yeni arayüzün kullandığı koddan gelir.
/// Oturum eski ASP oturumu yerine çerezde taşınan aynı JWT (Program.cs: /data/ altında çerezden okunur).
/// Biçimler: eski takip kaynağı (data/_jsondata.asp, _prcAnlikKonum.asp, _raporAktivite.asp, _raporAlarm.asp, login.asp) ve
/// uygulamanın okuduğu alanlar (mobil sitenin kaynağı yok: _prcLogin.asp "1"/"0", _raporGecmis.asp reportPoints.push satırları).
/// </summary>
public static class MobilUyumEndpoints
{
    public const string Cerez = "KARMOBILOTURUM";

    private static readonly JsonSerializerOptions Json = new();
    // Eski convert(varchar, ..., 103) + 108: GG/AA/YYYY SS:dd:ss (uygulama "/" ile ayrıştırıyor).
    private const string TarihNokta = "dd/MM/yyyy HH:mm:ss";

    public static void MapMobilUyum(this IEndpointRouteBuilder app)
    {
        var grup = app.MapGroup("").WithTags("Mobil (eski adresler)").AllowAnonymous();

        // m.karmobil.com girişi: başarılıysa "1" + oturum çerezi, değilse "0".
        grup.MapPost("/data/_prcLogin.asp", async (HttpContext http, SqlDb db, AuthService auth, AuthKey anahtar, CancellationToken ct) =>
        {
            var f = http.Request.HasFormContentType ? await http.Request.ReadFormAsync(ct) : null;
            var (token, _, _) = await AuthEndpoints.GirisAsync(f?["usr_email"], f?["usr_pwd"], db, auth, ct);
            if (token is null) return Results.Text("0");
            CerezYaz(http, token, anahtar);
            return Results.Text("1");
        });

        // takip.karmobil.com girişi (uygulama rapor oturumu için): başarılıysa 302 index.asp, değilse giriş sayfası (200).
        grup.MapPost("/login.asp", async (HttpContext http, SqlDb db, AuthService auth, AuthKey anahtar, CancellationToken ct) =>
        {
            var f = http.Request.HasFormContentType ? await http.Request.ReadFormAsync(ct) : null;
            var (token, hata, _) = await AuthEndpoints.GirisAsync(f?["uname"], f?["pword"], db, auth, ct);
            if (token is null)
                return Results.Content($"<html><body>{SecurityElement.Escape(hata)}</body></html>", "text/html; charset=utf-8");
            CerezYaz(http, token, anahtar);
            return Results.Redirect("index.asp");
        });

        // Girişin yönlendirdiği eski ana sayfa. Uygulamanın HTTP istemcisi yönlendirmeyi izleyip 200 bekliyor;
        // tarayıcıyla gelen eski yer imleri de yeni arayüzü görsün.
        // Android'de istemci yalnız son cevabın başlıklarını görüyor: gelen oturum çerezi bu cevapta da yazılır.
        grup.MapGet("/index.asp", (HttpContext http, IWebHostEnvironment ortam, AuthKey anahtar) =>
        {
            if (CerezOku(http.Request) is { } token) CerezYaz(http, token, anahtar);
            var arayuz = Path.Combine(ortam.ContentRootPath, "wwwroot", "index.html");
            return File.Exists(arayuz)
                ? Results.File(arayuz, "text/html; charset=utf-8")
                : Results.Content("<html><body>Karmobil</body></html>", "text/html; charset=utf-8");
        });

        // Haritadaki araçlar (eski _jsondata.asp): JSON dizi; oturum yoksa {"prc":403}.
        grup.MapGet("/data/_jsondata.asp", async (string? clients, string? groups, HttpContext http, OturumServisi oturum, SqlDb db, PgDb pg, CancellationToken ct) =>
        {
            var k = await oturum.KullaniciAlAsync(http.User, ct);
            if (k is null) return Results.Json(new Dictionary<string, object> { ["prc"] = 403 }, Json);

            var satirlar = await db.SorguAsync(Sql.AracKonumlari, new Dictionary<string, object?>
            {
                ["kullaniciId"] = k.Id,
                ["grupId"] = int.TryParse(groups, out var g) ? g : null,
            }, ct);
            if (!string.IsNullOrEmpty(clients) && clients != "all")
                satirlar = satirlar.Where(s => (s["CIHAZID"] as string ?? "").Trim() == clients.Trim()).ToList();
            var sarj = satirlar.ToDictionary(s => Convert.ToInt32(s["ID"], CultureInfo.InvariantCulture), s => s["ISITCHARGING"]);

            var araclar = await CanliDurum.UygulaAsync(satirlar.Select(AracEndpoints.AracDto).ToList(), pg, ct);
            return Results.Json(araclar.Select(a => new Dictionary<string, object?>
            {
                ["id"] = a.Id,
                ["CIHAZID"] = a.CihazId,
                ["PLAKA"] = a.Plaka,
                ["durum"] = a.Durum == "VeriYok" ? "Veri Yok" : a.Durum,
                ["KONTAK"] = a.Kontak ? "1" : "0",
                ["lat"] = a.Lat,
                ["lon"] = a.Lon,
                ["image"] = Simge(a),
                ["CURRENTSPEED"] = (int)a.Hiz,
                ["surucu"] = a.Surucu ?? "",
                ["gpstarih"] = a.GpsTarihi?.ToString(TarihNokta, CultureInfo.InvariantCulture),
                ["gsmtarih"] = a.SinyalTarihi?.ToString(TarihNokta, CultureInfo.InvariantCulture),
                ["konum"] = a.Adres ?? "",
                ["yon"] = a.Yon,
                ["CIHAZTIPI"] = a.CihazTipi ?? "",
                ["SKBATTERY"] = a.Batarya,
                ["ISITCHARGING"] = sarj.GetValueOrDefault(a.Id),
                ["GUNLUKKM"] = a.GunlukKm ?? 0,
                ["KADRAN_KM"] = a.KadranKm,
            }), Json);
        });

        // Anlık konum (eski _prcAnlikKonum.asp): "ok" / "error". Eskisi gibi cihaz komut almıyorsa yazmadan "ok" döner.
        grup.MapPost("/data/_prcAnlikKonum.asp", async (HttpContext http, OturumServisi oturum, SqlDb db, ILogger<SqlDb> log, CancellationToken ct) =>
        {
            var k = await oturum.KullaniciAlAsync(http.User, ct);
            var f = http.Request.HasFormContentType ? await http.Request.ReadFormAsync(ct) : null;
            var cihazId = f?["cihazId"].ToString().Trim();
            if (k is null || string.IsNullOrEmpty(cihazId)) return Results.Text("error");
            if (await AracBul(k, cihazId, db, ct) is null) return Results.Text("error");

            var yazildi = await db.TekDegerAsync<int>(Sql.AnlikKonumIste, new Dictionary<string, object?> { ["cihazId"] = cihazId }, ct);
            log.LogInformation("Anlık konum isteği (mobil): kullanıcı {Kullanici}, cihaz {Cihaz}, yazıldı={Yazildi}", k.Id, cihazId, yazildi);
            return Results.Text("ok");
        });

        // Geçmiş rota (mobil _raporGecmis.asp): uygulama HTML içindeki reportPoints.push([enlem,boylam,'tarih',hız,'kod']) satırlarını okur.
        grup.MapGet("/data/_raporGecmis.asp", async (string? tarih1, string? tarih2, string? clients, HttpContext http, OturumServisi oturum, SqlDb db, PgDb pg, CancellationToken ct) =>
        {
            var k = await oturum.KullaniciAlAsync(http.User, ct);
            var sb = new StringBuilder("<script>\n");
            if (k is not null && Tarih(tarih1) is { } bas && Tarih(tarih2) is { } bit && bit > bas && (bit - bas).TotalDays <= 32
                && !string.IsNullOrEmpty(clients) && await AracBul(k, clients.Trim(), db, ct) is { } arac
                && await GecmisEndpoints.HesaplaAsync(k, arac.Id, bas, bit, false, db, pg, ct) is { } gecmis)
            {
                var noktalar = gecmis.Noktalar.Where(n => !n.Sapma).ToList();
                foreach (var n in noktalar)
                    sb.Append(CultureInfo.InvariantCulture,
                        $"reportPoints.push([{n.Lat.ToString(CultureInfo.InvariantCulture)},{n.Lon.ToString(CultureInfo.InvariantCulture)},'{n.Zaman.ToString(TarihNokta, CultureInfo.InvariantCulture)}',{n.Hiz},'{n.RaporKodu.Replace("'", "")}']);\n");
                sb.Append("</script>\n<table>\n");
                // Uygulamanın tablo görünümü: tarih, plaka, sürücü, konum, kontak, hız, durum, rapor kodu, kadran km, koordinat.
                foreach (var n in noktalar)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<tr id='rid_{n.Id}'>");
                    foreach (var h in new[]
                             {
                                 n.Zaman.ToString(TarihNokta, CultureInfo.InvariantCulture), gecmis.Plaka, n.Surucu, n.Adres, n.Kontak ? "AÇIK" : "KAPALI",
                                 n.Hiz.ToString(CultureInfo.InvariantCulture), n.Durum, n.RaporKodu, n.KadranKm?.ToString("0", CultureInfo.InvariantCulture),
                                 RaporYardimci.Koordinat(n.Lat, n.Lon),
                             })
                        sb.Append("<td>").Append(SecurityElement.Escape(h ?? "")).Append("</td>");
                    sb.Append("</tr>\n");
                }
                sb.Append("</table>");
                return Results.Content(sb.ToString(), "text/html; charset=utf-8");
            }
            sb.Append("</script>");
            return Results.Content(sb.ToString(), "text/html; charset=utf-8");
        });

        // Aktivite raporu (eski takip _raporAktivite.asp): araç başına reportActivity satırı + toplam satırı, dhtmlx XML.
        grup.MapGet("/data/_raporAktivite.asp", async (string? tarih1, string? tarih2, string? clients, HttpContext http, OturumServisi oturum, SqlDb db, PgDb pg, CancellationToken ct) =>
        {
            var k = await oturum.KullaniciAlAsync(http.User, ct);
            var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" ?><rows><head>""");
            foreach (var (baslik, tur) in new[] { ("Plaka", "str"), ("Filo", "str"), ("İlk hareket", "str"), ("Son hareket", "str"),
                         ("Maksimum Hız (km/h)", "int"), ("İhlal Sayısı", "int"), ("Rölanti Süresi (dk)", "int"), ("Hareket Süresi (dk)", "int"), ("Toplam Mesafe (km)", "int") })
                sb.Append($"""<column width="80" type="ro" align="left" sort="{tur}">{baslik}</column>""");
            sb.Append("<settings><colwidth>px</colwidth></settings></head>");

            var rid = 0;
            long toplam = 0;
            // Eski tarihFormati(..., 1) saati korur; yalnız tarih gelirse gün başı (yordam bitişi hariç tutar).
            var bas = Tarih(tarih1) ?? DateTime.Today;
            var bit = Tarih(tarih2) ?? DateTime.Today;
            if (k is not null && bit > bas && (bit - bas).TotalDays <= 31)
            {
                var istek = await RaporIstegiAsync(k, clients, db, pg, bas, bit, null, ct);
                foreach (var arac in await RaporAracKunyesi.GetirAsync(istek, db, ct))
                {
                    foreach (var s in await PgOzet.AktiviteAsync(pg, db, arac.CihazId, bas, bit, ct))
                    {
                        // Eski: CLng(mesafe) — banker yuvarlaması.
                        var mesafe = RaporYardimci.Ondalik(s.GetValueOrDefault("mesafe")) is { } m ? (long)Math.Round(m) : 0L;
                        toplam += mesafe;
                        Satir(sb, ++rid, arac.Plaka, arac.Filo, TarihEgik(s.GetValueOrDefault("ilkhareket")), TarihEgik(s.GetValueOrDefault("sonhareket")),
                            Sayi(s.GetValueOrDefault("maxhiz")), Sayi(s.GetValueOrDefault("ihlalsay")), Sayi(s.GetValueOrDefault("ROLANTI_SURE")),
                            Sayi(s.GetValueOrDefault("HAREKET_SURE")), mesafe.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
            Satir(sb, rid + 1, " ", " ", " ", " ", "Toplam", $"{toplam} km");
            sb.Append("</rows>");
            return Results.Content(sb.ToString(), "text/xml; charset=utf-8");
        });

        // Alarm raporu (eski takip _raporAlarm.asp): yeni arayüzün alarm raporu, eski kolon sırasıyla dhtmlx XML.
        grup.MapGet("/data/_raporAlarm.asp", async (string? tarih1, string? tarih2, string? clients, string? alarms, HttpContext http, OturumServisi oturum, SqlDb db, PgDb pg, CancellationToken ct) =>
        {
            var k = await oturum.KullaniciAlAsync(http.User, ct);
            var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" ?><rows><head>""");
            foreach (var (baslik, tur) in new[] { ("Tarih", "str"), ("Plaka", "str"), ("Konum", "str"), ("Kontak", "str"), ("Hız", "int"),
                         ("Isı", "int"), ("Alarm", "str"), ("Rapor Kodu", "str"), ("", "str") })
                sb.Append($"""<column width="70" type="ro" align="center" sort="{tur}">{baslik}</column>""");
            sb.Append("<settings><colwidth>px</colwidth></settings></head>");

            var bas = Tarih(tarih1) ?? DateTime.Today;
            var bit = Tarih(tarih2) ?? DateTime.Today;
            if (k is not null && bit > bas && (bit - bas).TotalDays <= 31)
            {
                var istek = await RaporIstegiAsync(k, clients, db, pg, bas, bit, string.IsNullOrEmpty(alarms) ? "all" : alarms, ct);
                if (istek.Araclar.Count > 0)
                {
                    // Uygulamanın varsayılanı tüm araçlar + tüm türler; rapor bu birleşimi reddettiği için araç araç çalıştırılır.
                    var rapor = new AlarmRaporu();
                    var satirlar = new List<Dictionary<string, object?>>();
                    var tumTurler = (istek.Deger("alarms") ?? "all").Equals("all", StringComparison.OrdinalIgnoreCase);
                    foreach (var parca in tumTurler && istek.Araclar.Count > 1 ? istek.Araclar.Select(a => new[] { a }) : [istek.Araclar.ToArray()])
                    {
                        var tekil = new RaporIstegi
                        {
                            Kullanici = istek.Kullanici, Araclar = parca, TumAraclar = false, Baslangic = bas, Bitis = bit, Ekstra = istek.Ekstra, Pg = pg,
                        };
                        satirlar.AddRange((await rapor.CalistirAsync(tekil, db, ct)).Satirlar);
                    }
                    if (tumTurler && istek.Araclar.Count > 1)
                        satirlar = satirlar.OrderByDescending(s => s["tarih"] as DateTime? ?? DateTime.MinValue).ToList();
                    var rid = 0;
                    foreach (var s in satirlar)
                    {
                        var isi = s["isi"] is double d ? $"{d.ToString(CultureInfo.InvariantCulture)}°" : "";
                        Satir(sb, ++rid, (s["tarih"] as DateTime?)?.ToString("dd-MM-yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                            s["plaka"] as string, s["konum"] as string, s["kontak"] as string, Sayi(s["hiz"]), isi,
                            // Son hücre eskide haritada göster bağlantısıydı; uygulama okumuyor, koordinat yazılır.
                            s["alarm"] as string, s["raporkodu"] as string, s["koordinat"] as string);
                    }
                }
            }
            sb.Append("</rows>");
            return Results.Content(sb.ToString(), "text/xml; charset=utf-8");
        });
    }

    /// <summary>
    /// Oturum çerezini ham başlıktan okur. iOS'taki mağaza sürümü (1.1) sistemin gönderdiği çerezle elle eklediğini
    /// tek Cookie başlığında virgülle birleştiriyor; standart ayrıştırıcı bunu tanımıyor. JWT virgül içermez.
    /// </summary>
    internal static string? CerezOku(HttpRequest istek)
    {
        var m = System.Text.RegularExpressions.Regex.Match(istek.Headers.Cookie.ToString(), $@"(?:^|[;,])\s*{Cerez}=([^;,\s]+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    private static void CerezYaz(HttpContext http, string token, AuthKey anahtar) =>
        http.Response.Cookies.Append(Cerez, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            Expires = DateTimeOffset.UtcNow.Add(anahtar.GecerlilikSuresi),
        });

    private static async Task<RaporAraci?> AracBul(OturumKullanici k, string cihazId, SqlDb db, CancellationToken ct) =>
        (await Araclar(k, db, ct)).FirstOrDefault(a => a.CihazId == cihazId);

    private static async Task<List<RaporAraci>> Araclar(OturumKullanici k, SqlDb db, CancellationToken ct) =>
        (await db.SorguAsync(RaporEndpoints.ErisilenAraclar, new Dictionary<string, object?> { ["kullaniciId"] = k.Id }, ct))
            .Select(s => new RaporAraci(Convert.ToInt32(s["ID"], CultureInfo.InvariantCulture), (s["CIHAZID"] as string ?? "").Trim(), (s["PLAKA"] as string ?? "").Trim()))
            .ToList();

    /// <summary>clients: "all" = tüm araçlar, "F:grupId" = grubun araçları, değilse cihaz kimliği.</summary>
    private static async Task<RaporIstegi> RaporIstegiAsync(
        OturumKullanici k, string? clients, SqlDb db, PgDb pg, DateTime bas, DateTime bit, string? alarms, CancellationToken ct)
    {
        var araclar = await Araclar(k, db, ct);
        clients = (clients ?? "all").Trim();
        if (clients.StartsWith("F:", StringComparison.OrdinalIgnoreCase) && int.TryParse(clients[2..], out var grupId))
        {
            var uyeler = (await db.SorguAsync("SELECT CLIENTID FROM groupmembers WHERE GROUPID = @grupId",
                new Dictionary<string, object?> { ["grupId"] = grupId }, ct)).Select(s => Convert.ToInt32(s["CLIENTID"], CultureInfo.InvariantCulture)).ToHashSet();
            araclar = araclar.Where(a => uyeler.Contains(a.Id)).ToList();
        }
        else if (clients != "all") araclar = araclar.Where(a => a.CihazId == clients).ToList();

        return new RaporIstegi
        {
            Kullanici = k,
            Araclar = araclar,
            TumAraclar = clients == "all",
            Baslangic = bas,
            Bitis = bit,
            Ekstra = new Dictionary<string, string?> { ["alarms"] = alarms },
            Pg = pg,
        };
    }

    // Eski _jsondata.asp simge kuralı: gri (veri yok), m (GPS hatası), s (rölanti), r (park), b-ICON-yön dilimi (hareketli).
    private static string Simge(AracKonumDto a) =>
        a.Durum == "VeriYok" ? $"gri-{a.Ikon}.png"
        : a.GpsHatasi ? $"m-{a.Ikon}.png"
        : a.Hiz < 5 ? (a.Kontak ? $"s-{a.Ikon}.png" : $"r-{a.Ikon}.png")
        : $"b-{a.Ikon}-{(int)Math.Floor(a.Yon / 30)}.png";

    private static DateTime? Tarih(string? v) =>
        DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    // Eski tarihFormati(..., 2): DD/MM/YYYY HH:mm:ss.
    private static string? TarihEgik(object? v) => v switch
    {
        DateTime d => d.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
        _ => null,
    };

    private static string Sayi(object? v) =>
        RaporYardimci.Ondalik(v) is { } d ? Math.Round(d).ToString(CultureInfo.InvariantCulture) : "";

    private static void Satir(StringBuilder sb, int id, params string?[] hucreler)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<row id='{id}'>");
        foreach (var h in hucreler) sb.Append("<cell>").Append(SecurityElement.Escape(h ?? "")).Append("</cell>");
        sb.Append("</row>");
    }
}
