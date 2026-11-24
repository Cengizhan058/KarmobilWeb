using System.Globalization;
using System.Text.RegularExpressions;
using Karmobil.Api.Auth;
using Karmobil.Api.Data;
using Karmobil.Api.Raporlar;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Yönetici paneli: kullanıcı yönetimi (eski admins/kullaniciAyar.asp; ekle HE, düzenle HD, sil HS, araç atama HC,
/// web servis WS) ve firma yönetimi (admins/firmalar.asp; ekle FE, düzenle FD, sil FS, bayi BA).
/// Yönetici hesapları (USERLEVEL 'a') burada listelenmez ve değiştirilemez.
/// Farklar: kullanıcının kendi alt kullanıcıları varken ve firmanın kullanıcıları varken silme reddedilir (eskisi yetim kayıt
/// bırakıyordu); firma kodu yalnız yeni kayıtta yazılır (kullanıcılar firmaya FIRMAKODU ile bağlı); firma pasif/aktif yapılınca
/// kullanıcıların YACT'ı yalnız durum gerçekten değiştiyse topluca yazılır (eskisi her kayıtta yazıp tek tek pasif yapılmış
/// hesapları da açıyordu). Müşteri temsilcisi (firmalar.YUID) değiştirilmez: firmalar_update tetikleyicisi değişimde dış adreslere
/// mail gönderiyor ve şu an temsilci (MT) yetkili hesap yok. Şifreler eski site ve mobil giriş yaptığı için düz metin kalır.
/// </summary>
public static class YoneticiKullaniciEndpoints
{
    public sealed record KullaniciYetkileri(
        bool Harita, bool Komut, bool GrupYonetimi, bool AracYonetimi, bool CihazProgramlama, bool Raporlar,
        bool CokluGiris, bool EpostaOnay, bool WebServis);

    public sealed record KullaniciIstegi(
        string? KullaniciAdi, string? Sifre, string? FirmaKodu, bool Aktif, int AltKullaniciLimiti, int SmsKredi, int Etiket,
        bool EpostaBildirim, string?[]? Epostalar, bool SmsBildirim, string?[]? Gsmler, KullaniciYetkileri? Yetkiler, int[]? Araclar);

    public sealed record FirmaIstegi(
        string? FirmaKodu, string? Unvan, string? Adres, string? Sehir, string? Tel, string? Fax, string? Yetkili, string? VergiNo,
        string? Eposta, string? Web, string? Aciklama, bool Aktif, string? Bayi);

    // ---- Kullanıcılar ----
    private const string KullaniciListesi = """
        SELECT u.ID, u.USERNAME, u.FIRMAKODU, u.GROUPID, u.YACT, u.ACTIONDATE, a.USERNAME AS ANAHESAP,
               (SELECT COUNT(*) FROM userclients uc WHERE uc.USERID = u.ID) AS ARAC,
               (SELECT COUNT(*) FROM users x WHERE x.GROUPID = u.ID) AS ALT
        FROM users u LEFT JOIN users a ON a.ID = u.GROUPID AND u.GROUPID <> 0
        WHERE u.USERLEVEL <> 'a' ORDER BY u.FIRMAKODU, u.USERNAME
        """;

    private const string KullaniciKaydi = """
        SELECT ID, USERNAME, FIRMAKODU, GROUPID, YACT, USERLIMIT, SMSKREDI, GORUNUM, EMAIL, EMAIL1, EMAIL2, EMAIL3, GSM, GSM1, GSM2, GSM3,
               YW, YC, YG, YA, YP, YR, YMLT, EPOSTAONAY, WEBSERVIS, ACTIONDATE, CREATEDATE
        FROM users WHERE ID = @id AND USERLEVEL <> 'a'
        """;

    private const string KullaniciAraclari = "SELECT CLIENTID FROM userclients WHERE USERID = @id";
    // Kullanıcı adı büyük/küçük harf duyarsız benzersiz (eski MSSQL harmanlaması; giriş de öyle eşleşir).
    private const string AdVarMi = "SELECT COUNT(*) FROM users WHERE lower(USERNAME) = lower(@ad) AND ID <> COALESCE(@id::int, 0)";
    // Firma kodu eşleşmeleri büyük/küçük harf duyarsız: eski MSSQL harmanlaması (Turkish_CI_AS) öyleydi, kayıtlarda karışık yazım var.
    private const string FirmaVarMi = "SELECT COUNT(*) FROM firmalar WHERE lower(FIRMAKODU) = lower(@firma)";

    private const string LogSql = "INSERT INTO logs (USERID, ACTION, DATE, IPNO) VALUES (@kullaniciId, @log, GETDATE(), @ip);";

    // Ortak alanlar. SMS kredisi 10'u geçince "kredi bitti" maili bayrağı (BMAIL) sıfırlanır (eskisi gibi).
    // Ekle / güncelle / sil tek işlemde (KullaniciYazAsync, KullaniciSilAsync); araç ataması ve işlem günlüğü dahil.
    private const string KullaniciEkle = """
        INSERT INTO users (USERNAME, PASSWORD, USERLEVEL, GROUPID, FIRMAKODU, YACT, USERLIMIT, SMSKREDI, GORUNUM,
                           EMAIL, EMAIL1, EMAIL2, EMAIL3, GSM, GSM1, GSM2, GSM3, YW, YC, YG, YA, YP, YR, YMLT, EPOSTAONAY, WEBSERVIS)
        VALUES (@ad, @sifre, 'g', 0, @firma, @aktif, @limit, @kredi, @etiket,
                @epB, @ep1, @ep2, @ep3, @gsmB, @gsm1, @gsm2, @gsm3, @yw, @yc, @yg, @ya, @yp, @yr, @ymlt, @epOnay, @ws)
        RETURNING ID
        """;
    private const string GirisKaydiEkle = "INSERT INTO logincheck (USERNAME, IPADDR) VALUES (@ad, LEFT(@ip, 32))";

    private const string KullaniciAdi = "SELECT USERNAME FROM users WHERE ID = @id AND USERLEVEL <> 'a'";
    private const string KullaniciGuncelle = """
        UPDATE users SET USERNAME = @ad, PASSWORD = COALESCE(@sifre, PASSWORD),
               FIRMAKODU = @firma, YACT = @aktif, USERLIMIT = @limit, SMSKREDI = @kredi, GORUNUM = @etiket,
               BMAIL = CASE WHEN @kredi > 10 THEN '0' ELSE BMAIL END,
               EMAIL = @epB, EMAIL1 = @ep1, EMAIL2 = @ep2, EMAIL3 = @ep3, GSM = @gsmB, GSM1 = @gsm1, GSM2 = @gsm2, GSM3 = @gsm3,
               YW = @yw, YC = @yc, YG = @yg, YA = @ya, YP = @yp, YR = @yr, YMLT = @ymlt, EPOSTAONAY = @epOnay,
               WEBSERVIS = CASE WHEN @wsYetki = 1 THEN @ws ELSE WEBSERVIS END
        WHERE ID = @id;
        UPDATE logincheck SET USERNAME = @ad WHERE USERNAME = @eskiAd AND @eskiAd <> @ad;
        """;

    // Alt kullanıcısı olan ana hesap silinmez (-1). Grupları ve grup üyelikleri, araç atamaları, gelen mesajları ve logincheck satırı da silinir.
    private const string AltKullaniciVar = "SELECT 1 FROM users WHERE GROUPID = @id LIMIT 1";
    private const string KullaniciSil = """
        DELETE FROM groupmembers WHERE GROUPID IN (SELECT ID FROM groups WHERE USERID = @id);
        DELETE FROM groups WHERE USERID = @id;
        DELETE FROM userclients WHERE USERID = @id;
        DELETE FROM logincheck WHERE USERNAME = @ad;
        DELETE FROM mesajlar WHERE KIME = @id;
        DELETE FROM users WHERE ID = @id;
        """;

    private const string AracAtaSql = """
        DELETE FROM userclients WHERE USERID = @hedef;
        INSERT INTO userclients (USERID, CLIENTID) SELECT @hedef, ID FROM clients WHERE ID IN ({0});
        """;

    // ---- Firmalar ----
    private const string FirmaListesi = """
        SELECT f.ID, f.FIRMAKODU, f.UNVAN, f.SEHIR, f.STATUS,
               (SELECT COUNT(*) FROM users u WHERE lower(u.FIRMAKODU) = lower(f.FIRMAKODU)) AS KULLANICI
        FROM firmalar f ORDER BY f.FIRMAKODU
        """;

    private const string FirmaKaydi = """
        SELECT ID, FIRMAKODU, UNVAN, ADRES, SEHIR, TEL, FAX, YETKILI, VERGINO, EMAIL, WEBADRES, ACIKLAMA, STATUS, BID, BORC, CREATEDATE
        FROM firmalar WHERE ID = @id
        """;

    private const string FirmaKullanicilari = "SELECT ID, USERNAME, YACT FROM users WHERE lower(FIRMAKODU) = lower(@firma) ORDER BY USERNAME";

    private const string FirmaEkle = """
        INSERT INTO firmalar (FIRMAKODU, UNVAN, ADRES, SEHIR, TEL, FAX, YETKILI, VERGINO, EMAIL, WEBADRES, ACIKLAMA, STATUS, BID, YUID, BORC)
        VALUES (@firma, @unvan, @adres, @sehir, @tel, @fax, @yetkili, @vergi, @eposta, @web, @aciklama, @aktif, CASE WHEN @baYetki = 1 THEN @bayi ELSE '0' END, 0, 0)
        RETURNING ID
        """;

    private const string FirmaDurumu = "SELECT FIRMAKODU, STATUS FROM firmalar WHERE ID = @id";
    private const string FirmaGuncelle = """
        UPDATE firmalar SET UNVAN = @unvan, ADRES = @adres, SEHIR = @sehir, TEL = @tel, FAX = @fax, YETKILI = @yetkili, VERGINO = @vergi,
               EMAIL = @eposta, WEBADRES = @web, ACIKLAMA = @aciklama, STATUS = @aktif,
               BID = CASE WHEN @baYetki = 1 THEN @bayi ELSE BID END
        WHERE ID = @id
        """;
    private const string FirmaKullanicilariniYaz = "UPDATE users SET YACT = @aktif WHERE lower(FIRMAKODU) = lower(@kod) AND USERLEVEL <> 'a'";

    private const string FirmaKullaniciVar = "SELECT 1 FROM users WHERE lower(FIRMAKODU) = lower(@kod) LIMIT 1";
    private const string FirmaSil = "DELETE FROM firmalar WHERE ID = @id";

    private static readonly Regex AdBicimi = new(@"^\S{3,150}$", RegexOptions.Compiled);
    private static readonly Regex KodBicimi = new(@"^[\p{L}0-9_\-\.]{2,45}$", RegexOptions.Compiled);
    private static readonly Regex EpostaBicimi = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    public static void MapYoneticiKullanici(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/yonetici").WithTags("Yönetici").RequireAuthorization();

        g.MapGet("/kullanicilar", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, null, async _ =>
            Results.Ok((await db.SorguAsync(KullaniciListesi, null, ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                kullaniciAdi = RaporYardimci.Metin(s["USERNAME"]) ?? "",
                firma = RaporYardimci.Metin(s["FIRMAKODU"]),
                anaHesap = RaporYardimci.Metin(s["ANAHESAP"]),
                aktif = Sayi(s["YACT"]) == 1,
                sonIslem = s["ACTIONDATE"] is DateTime d && d.Year > 1980 ? d : (DateTime?)null,
                aracSayisi = Convert.ToInt32(s["ARAC"]),
                altSayisi = Convert.ToInt32(s["ALT"]),
            }))));

        g.MapGet("/kullanicilar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, null, async _ =>
        {
            var p = new Dictionary<string, object?> { ["id"] = id };
            var s = await db.TekSatirAsync(KullaniciKaydi, p, ct);
            if (s is null) return Results.NotFound(new { error = "Kullanıcı bulunamadı." });
            return Results.Ok(new
            {
                id,
                kullaniciAdi = RaporYardimci.Metin(s["USERNAME"]) ?? "",
                firmaKodu = RaporYardimci.Metin(s["FIRMAKODU"]),
                anaHesapId = Sayi(s["GROUPID"]) is var gr and > 0 ? (int?)gr : null,
                aktif = Sayi(s["YACT"]) == 1,
                altKullaniciLimiti = (int)Sayi(s["USERLIMIT"]),
                smsKredi = (int)Sayi(s["SMSKREDI"]),
                etiket = (int)Math.Clamp(Sayi(s["GORUNUM"]), 0, 3),
                epostaBildirim = (s["EMAIL"] as string)?.Trim() == "1",
                epostalar = new[] { s["EMAIL1"], s["EMAIL2"], s["EMAIL3"] }.Select(RaporYardimci.Metin).ToArray(),
                smsBildirim = (s["GSM"] as string)?.Trim() == "1",
                gsmler = new[] { s["GSM1"], s["GSM2"], s["GSM3"] }.Select(RaporYardimci.Metin).ToArray(),
                yetkiler = new KullaniciYetkileri(Bir(s["YW"]), Bir(s["YC"]), Bir(s["YG"]), Bir(s["YA"]), Bir(s["YP"]), Bir(s["YR"]),
                    Bir(s["YMLT"]), Bir(s["EPOSTAONAY"]), Bir(s["WEBSERVIS"])),
                sonIslem = s["ACTIONDATE"] is DateTime d && d.Year > 1980 ? d : (DateTime?)null,
                kayitTarihi = s["CREATEDATE"] as DateTime?,
                araclar = (await db.SorguAsync(KullaniciAraclari, p, ct)).Select(r => Convert.ToInt32(r["CLIENTID"])),
            });
        }));

        g.MapPost("/kullanicilar", (KullaniciIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "HE", async k =>
        {
            if (string.IsNullOrEmpty(istek.Sifre)) return Hata("Şifre giriniz.");
            var (p, hata) = await KullaniciHazirla(k, h, null, istek, db, ct);
            if (hata is not null) return hata;
            p["log"] = $"{k.KullaniciAdi} --> /yonetici/kullanicilar ekle ";
            var aracSql = AracSql(k, p, istek.Araclar, yeni: true);
            var id = await db.IslemAsync(async t =>
            {
                p["hedef"] = await t.TekDegerAsync<int>(KullaniciEkle, p);
                await t.CalistirAsync(GirisKaydiEkle, p);
                if (aracSql.Length > 0) await t.CalistirAsync(aracSql, p);
                p["log"] = $"{p["log"]}{p["hedef"]}";
                await t.CalistirAsync(LogSql, p);
                return (int)p["hedef"]!;
            }, ct);
            return Results.Ok(new { id, mesaj = "Yeni kullanıcı oluşturuldu." });
        }));

        g.MapPut("/kullanicilar/{id:int}", (int id, KullaniciIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "HD", async k =>
        {
            var (p, hata) = await KullaniciHazirla(k, h, id, istek, db, ct);
            if (hata is not null) return hata;
            p["log"] = $"{k.KullaniciAdi} --> /yonetici/kullanicilar/{id} guncelle";
            var aracSql = AracSql(k, p, istek.Araclar, yeni: false);
            p["hedef"] = id;
            var tamam = await db.IslemAsync(async t =>
            {
                if (await t.TekDegerAsync<string>(KullaniciAdi, p) is not { } eskiAd) return 0;
                p["eskiAd"] = eskiAd;
                await t.CalistirAsync(KullaniciGuncelle, p);
                if (aracSql.Length > 0) await t.CalistirAsync(aracSql, p);
                await t.CalistirAsync(LogSql, p);
                return 1;
            }, ct);
            return tamam == 1
                ? Results.Ok(new { id, mesaj = "Kullanıcı bilgileri güncellendi." }) : Results.NotFound(new { error = "Kullanıcı bulunamadı." });
        }));

        g.MapDelete("/kullanicilar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "HS", async k =>
            await db.IslemAsync(async t =>
            {
                var p = Log(k, h, id, $"/yonetici/kullanicilar/{id} sil");
                if (await t.TekDegerAsync<string>(KullaniciAdi, p) is not { } ad) return 0;
                if (await t.TekDegerAsync<int?>(AltKullaniciVar, p) is not null) return -1;
                p["ad"] = ad;
                await t.CalistirAsync(KullaniciSil, p);
                p["log"] = $"{p["log"]} {ad}";
                await t.CalistirAsync(LogSql, p);
                return 1;
            }, ct) switch
            {
                1 => Results.Ok(new { mesaj = "Kullanıcı silindi." }),
                -1 => Hata("Bu hesabın alt kullanıcıları var; önce onları silin."),
                _ => Results.NotFound(new { error = "Kullanıcı bulunamadı." }),
            }));

        // ---- Firmalar ----
        g.MapGet("/firmalar", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, null, async _ =>
            Results.Ok((await db.SorguAsync(FirmaListesi, null, ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                firmaKodu = RaporYardimci.Metin(s["FIRMAKODU"]) ?? "",
                unvan = RaporYardimci.Metin(s["UNVAN"]),
                sehir = RaporYardimci.Metin(s["SEHIR"]),
                aktif = Sayi(s["STATUS"]) == 1,
                kullaniciSayisi = Convert.ToInt32(s["KULLANICI"]),
            }))));

        g.MapGet("/firmalar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, null, async _ =>
        {
            var s = await db.TekSatirAsync(FirmaKaydi, new Dictionary<string, object?> { ["id"] = id }, ct);
            if (s is null) return Results.NotFound(new { error = "Firma bulunamadı." });
            var kod = (s["FIRMAKODU"] as string)?.Trim() ?? "";
            return Results.Ok(new
            {
                id,
                firmaKodu = kod,
                unvan = RaporYardimci.Metin(s["UNVAN"]), adres = RaporYardimci.Metin(s["ADRES"]), sehir = RaporYardimci.Metin(s["SEHIR"]),
                tel = RaporYardimci.Metin(s["TEL"]), fax = RaporYardimci.Metin(s["FAX"]), yetkili = RaporYardimci.Metin(s["YETKILI"]),
                vergiNo = RaporYardimci.Metin(s["VERGINO"]), eposta = RaporYardimci.Metin(s["EMAIL"]), web = RaporYardimci.Metin(s["WEBADRES"]),
                aciklama = RaporYardimci.Metin(s["ACIKLAMA"]),
                aktif = Sayi(s["STATUS"]) == 1,
                bayi = RaporYardimci.Metin(s["BID"]),
                borc = Sayi(s["BORC"]),
                kayitTarihi = s["CREATEDATE"] as DateTime?,
                kullanicilar = (await db.SorguAsync(FirmaKullanicilari, new Dictionary<string, object?> { ["firma"] = kod }, ct)).Select(u => new
                {
                    id = Convert.ToInt32(u["ID"]),
                    kullaniciAdi = RaporYardimci.Metin(u["USERNAME"]) ?? "",
                    aktif = Sayi(u["YACT"]) == 1,
                }),
            });
        }));

        g.MapPost("/firmalar", (FirmaIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "FE", async k =>
        {
            var kod = istek.FirmaKodu?.Trim() ?? "";
            if (!KodBicimi.IsMatch(kod)) return Hata("Firma kodu 2-45 karakter olmalı ve boşluk içermemeli.");
            var (p, hata) = FirmaHazirla(k, h, null, istek);
            if (hata is not null) return hata;
            p["firma"] = kod;
            p["log"] = $"{k.KullaniciAdi} --> /yonetici/firmalar ekle ";
            var id = await db.IslemAsync(async t =>
            {
                if (await t.TekDegerAsync<int>(FirmaVarMi, p) > 0) return -1;
                var yeni = await t.TekDegerAsync<int>(FirmaEkle, p);
                p["log"] = $"{p["log"]}{yeni}";
                await t.CalistirAsync(LogSql, p);
                return yeni;
            }, ct);
            return id == -1 ? Hata("Bu firma kodu kullanılıyor.") : Results.Ok(new { id, mesaj = "Yeni firma kaydedildi." });
        }));

        g.MapPut("/firmalar/{id:int}", (int id, FirmaIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "FD", async k =>
        {
            var (p, hata) = FirmaHazirla(k, h, id, istek);
            if (hata is not null) return hata;
            p["log"] = $"{k.KullaniciAdi} --> /yonetici/firmalar/{id} guncelle";
            var tamam = await db.IslemAsync(async t =>
            {
                if (await t.TekSatirAsync(FirmaDurumu, p) is not { } f) return 0;
                p["kod"] = f["FIRMAKODU"];
                await t.CalistirAsync(FirmaGuncelle, p);
                if (Convert.ToInt64(f["STATUS"] ?? 0L) != Convert.ToInt64(p["aktif"])) await t.CalistirAsync(FirmaKullanicilariniYaz, p);
                await t.CalistirAsync(LogSql, p);
                return 1;
            }, ct);
            return tamam == 1
                ? Results.Ok(new { id, mesaj = "Firma bilgileri güncellendi." }) : Results.NotFound(new { error = "Firma bulunamadı." });
        }));

        g.MapDelete("/firmalar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "FS", async k =>
            await db.IslemAsync(async t =>
            {
                var p = Log(k, h, id, $"/yonetici/firmalar/{id} sil");
                if (await t.TekDegerAsync<string>("SELECT FIRMAKODU FROM firmalar WHERE ID = @id", p) is not { } kod) return 0;
                p["kod"] = kod;
                if (await t.TekDegerAsync<int?>(FirmaKullaniciVar, p) is not null) return -1;
                await t.CalistirAsync(FirmaSil, p);
                p["log"] = $"{p["log"]} {kod}";
                await t.CalistirAsync(LogSql, p);
                return 1;
            }, ct) switch
            {
                1 => Results.Ok(new { mesaj = "Firma silindi." }),
                -1 => Hata("Bu firmaya bağlı kullanıcılar var; önce kullanıcıları silin ya da başka firmaya taşıyın."),
                _ => Results.NotFound(new { error = "Firma bulunamadı." }),
            }));
    }

    private static async Task<(Dictionary<string, object?> P, IResult? Hata)> KullaniciHazirla(
        OturumKullanici k, HttpContext h, int? id, KullaniciIstegi i, SqlDb db, CancellationToken ct)
    {
        var ad = i.KullaniciAdi?.Trim() ?? "";
        if (!AdBicimi.IsMatch(ad)) return ([], Hata("Kullanıcı adı en az 3 karakter olmalı ve boşluk içermemeli."));
        var sifre = string.IsNullOrEmpty(i.Sifre) ? null : i.Sifre;
        if (sifre is not null && (sifre.Length < 6 || sifre.Length > 150)) return ([], Hata("Şifre en az 6 karakter olmalı."));
        var firma = i.FirmaKodu?.Trim() ?? "";
        if (await db.TekDegerAsync<int>(FirmaVarMi, new Dictionary<string, object?> { ["firma"] = firma }, ct) == 0)
            return ([], Hata("Firma seçiniz."));
        if (await db.TekDegerAsync<int>(AdVarMi, new Dictionary<string, object?> { ["ad"] = ad, ["id"] = id }, ct) > 0)
            return ([], Hata("Kullanıcı adı mevcut, lütfen başka bir ad giriniz."));

        // Bildirim adresleri: eski biçim "-" boş; GSM 10 hane (başındaki +90 / 0 atılır).
        var epostalar = new string[3];
        var gsmler = new string[3];
        for (var n = 0; n < 3; n++)
        {
            var e = (i.Epostalar?.ElementAtOrDefault(n) ?? "").Trim();
            if (e.Length > 0 && (!EpostaBicimi.IsMatch(e) || e.Length > 250)) return ([], Hata($"Geçersiz e-posta adresi: {e}"));
            epostalar[n] = e.Length > 0 ? e : "-";
            var t = Regex.Replace(i.Gsmler?.ElementAtOrDefault(n) ?? "", @"[\s\-\(\)]", "");
            if (t.StartsWith("+90")) t = t[3..]; else if (t.StartsWith('0')) t = t[1..];
            if (t.Length > 0 && !Regex.IsMatch(t, @"^\d{10}$")) return ([], Hata($"GSM numarası 10 haneli olmalı: {i.Gsmler![n]}"));
            gsmler[n] = t.Length > 0 ? t : "-";
        }

        var y = i.Yetkiler ?? new KullaniciYetkileri(false, false, false, false, false, false, false, false, false);
        var ws = k.YoneticiYetkileri.Contains("WS");
        var p = new Dictionary<string, object?>
        {
            ["id"] = id, ["kullaniciId"] = k.Id, ["ip"] = Ip(h),
            ["ad"] = ad, ["sifre"] = sifre, ["firma"] = firma, ["aktif"] = i.Aktif ? 1 : 0,
            ["limit"] = Math.Clamp(i.AltKullaniciLimiti, 0, 500), ["kredi"] = Math.Clamp(i.SmsKredi, 0, 1_000_000),
            ["etiket"] = Math.Clamp(i.Etiket, 0, 3),
            ["epB"] = i.EpostaBildirim ? "1" : "0", ["ep1"] = epostalar[0], ["ep2"] = epostalar[1], ["ep3"] = epostalar[2],
            ["gsmB"] = i.SmsBildirim ? "1" : "0", ["gsm1"] = gsmler[0], ["gsm2"] = gsmler[1], ["gsm3"] = gsmler[2],
            ["yw"] = B(y.Harita), ["yc"] = B(y.Komut), ["yg"] = B(y.GrupYonetimi), ["ya"] = B(y.AracYonetimi),
            ["yp"] = B(y.CihazProgramlama), ["yr"] = B(y.Raporlar), ["ymlt"] = B(y.CokluGiris), ["epOnay"] = B(y.EpostaOnay),
            ["wsYetki"] = B(ws), ["ws"] = B(ws && y.WebServis),
        };
        return (p, null);
    }

    /// <summary>Araç atama SQL'i: yalnız HC yetkisiyle; yetki yoksa mevcut atamalar korunur.</summary>
    private static string AracSql(OturumKullanici k, Dictionary<string, object?> p, int[]? araclar, bool yeni)
    {
        if (!k.YoneticiYetkileri.Contains("HC") || araclar is null) return "";
        var liste = araclar.Where(x => x > 0).Distinct().Take(2000).ToArray();
        if (liste.Length == 0) return yeni ? "" : "DELETE FROM userclients WHERE USERID = @hedef;";
        for (var n = 0; n < liste.Length; n++) p["c" + n] = liste[n];
        return string.Format(AracAtaSql, string.Join(",", liste.Select((_, n) => "@c" + n)));
    }

    private static (Dictionary<string, object?> P, IResult? Hata) FirmaHazirla(OturumKullanici k, HttpContext h, int? id, FirmaIstegi i)
    {
        var unvan = Kirp(i.Unvan, 250);
        if (unvan.Length == 0) return ([], Hata("Firma ünvanını giriniz."));
        var eposta = Kirp(i.Eposta, 250);
        if (eposta.Length > 0 && !EpostaBicimi.IsMatch(eposta)) return ([], Hata("Geçersiz e-posta adresi."));
        var p = new Dictionary<string, object?>
        {
            ["id"] = id, ["kullaniciId"] = k.Id, ["ip"] = Ip(h),
            ["unvan"] = unvan, ["adres"] = Kirp(i.Adres, 250), ["sehir"] = Kirp(i.Sehir, 45), ["tel"] = Kirp(i.Tel, 45),
            ["fax"] = Kirp(i.Fax, 45), ["yetkili"] = Kirp(i.Yetkili, 150), ["vergi"] = Kirp(i.VergiNo, 50), ["eposta"] = eposta,
            ["web"] = Kirp(i.Web, 250), ["aciklama"] = Kirp(i.Aciklama, 250), ["aktif"] = i.Aktif ? 1 : 0,
            ["baYetki"] = B(k.YoneticiYetkileri.Contains("BA")), ["bayi"] = Kirp(i.Bayi, 50) is { Length: > 0 } b ? b : "0",
        };
        return (p, null);
    }

    private static Dictionary<string, object?> Log(OturumKullanici k, HttpContext h, int id, string yol) =>
        new() { ["id"] = id, ["kullaniciId"] = k.Id, ["ip"] = Ip(h), ["log"] = $"{k.KullaniciAdi} --> {yol}" };

    private static string Kirp(string? s, int uz) { var t = (s ?? "").Trim(); return t.Length > uz ? t[..uz] : t; }
    private static int B(bool b) => b ? 1 : 0;
    private static bool Bir(object? v) => v is not null && Convert.ToInt64(v, CultureInfo.InvariantCulture) == 1;
    private static long Sayi(object? v) => v is null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
    private static string Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString() ?? "-";
    private static IResult Hata(string m) => Results.BadRequest(new { error = m });

    private static Task<IResult> Yetkili(HttpContext h, OturumServisi o, CancellationToken ct, string? kod, Func<OturumKullanici, Task<IResult>> is_) =>
        YoneticiEndpoints.Yetkili(h, o, ct, kod, is_);
}
