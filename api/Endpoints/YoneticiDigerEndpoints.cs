using System.Globalization;
using Karmobil.Api.Auth;
using Karmobil.Api.Data;
using Karmobil.Api.Raporlar;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Yönetici paneli, az kullanılan ekranlar: RF-ID kart yönetimi (eski admins/suruculer.asp, yetki RF), firma borç girişi
/// (firmalar-muhasebe.asp, FB), mesaj gönder (messaging.asp, MG) ve yönetici yetkileri (AdminAyar.asp, YY).
/// Farklar: kart numarası aynı kullanıcıda iki kez kaydedilemez (eskisi yalnız eklemede bakıyordu); yönetici kendi hesabından
/// YY yetkisini kaldıramaz (panelden kilitlenmesin); "tüm kullanıcılara" mesaj yalnız aktif hesaplara gider.
/// </summary>
public static class YoneticiDigerEndpoints
{
    public sealed record KartIstegi(int KullaniciId, string? KartNo, string? AdSoyad, string? EhliyetNo, string? GsmNo);
    public sealed record BorcIstegi(long Borc, string? Aciklama);
    public sealed record MesajIstegi(int? Kime, bool Herkese, string? Baslik, string? Mesaj);
    public sealed record YetkiIstegi(string[]? Yetkiler);

    // AdminAyar.asp'deki kodlar ve başlıklar (sırası ekrandaki gibi).
    public static readonly (string Kod, string Grup, string Baslik)[] YetkiKodlari =
    [
        ("FE", "Firma", "Ekle"), ("FD", "Firma", "Düzenle"), ("FS", "Firma", "Sil"), ("FB", "Firma", "Borç gir"), ("FY", "Firma", "Temsilci ata"),
        ("HE", "Kullanıcı", "Ekle"), ("HD", "Kullanıcı", "Düzenle"), ("HS", "Kullanıcı", "Sil"), ("HC", "Kullanıcı", "Araç ata"), ("WS", "Kullanıcı", "Web servis"),
        ("CE", "Araç", "Ekle"), ("CD", "Araç", "Düzenle"), ("CS", "Araç", "Sil"), ("PRO", "Araç", "PTS / FMS"), ("CK", "Araç", "Kullanıcı ata"),
        ("CA", "Araç", "Abonelik"), ("CC", "Araç", "Bilgi taşı"),
        ("RF", "Kart", "RF-ID yönetimi"), ("YK", "Kart", "Yakıt kartı yönetimi"),
        ("BA", "Bayi", "Firmaya bayi ata"), ("BY", "Bayi", "Bayi yönetimi"),
        ("MT", "Genel", "Müşteri temsilcisi"), ("MG", "Genel", "Mesaj gönder"), ("YY", "Genel", "Yönetici yetkileri"), ("SB", "Genel", "Sunucu bakım"), ("TD", "Genel", "eTelemetri"),
    ];

    private const string LogSql = "INSERT INTO logs (USERID, ACTION, DATE, IPNO) VALUES (@kullaniciId, @log, GETDATE(), @ip);";

    private const string Kartlar = """
        SELECT ID, KIMLIKID, ADSOYAD, EHLIYETNO, GSMNO, CREATEDATE FROM surucukimlik WITH (NOLOCK) WHERE USERID = @kullanici ORDER BY ADSOYAD, KIMLIKID
        """;

    private const string KartKaydet = $"""
        SET XACT_ABORT ON;
        BEGIN TRAN;
        IF NOT EXISTS (SELECT 1 FROM users WHERE ID = @kullanici AND USERLEVEL <> 'a') BEGIN ROLLBACK; SELECT 0; RETURN; END
        IF EXISTS (SELECT 1 FROM surucukimlik WHERE USERID = @kullanici AND KIMLIKID = @kart AND ID <> ISNULL(@id, 0)) BEGIN ROLLBACK; SELECT -1; RETURN; END
        IF @id IS NULL
        BEGIN
            INSERT INTO surucukimlik (KIMLIKID, ADSOYAD, EHLIYETNO, GSMNO, USERID) VALUES (@kart, @ad, @ehliyet, @gsm, @kullanici);
            SET @id = SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            UPDATE surucukimlik SET KIMLIKID = @kart, ADSOYAD = @ad, EHLIYETNO = @ehliyet, GSMNO = @gsm WHERE ID = @id AND USERID = @kullanici;
            IF @@ROWCOUNT = 0 BEGIN ROLLBACK; SELECT 0; RETURN; END
        END
        {LogSql}
        COMMIT;
        SELECT @id;
        """;

    private const string KartSil = $"""
        DELETE FROM surucukimlik WHERE ID = @id;
        IF @@ROWCOUNT = 1 BEGIN {LogSql} SELECT 1; END ELSE SELECT 0;
        """;

    private const string BorcYaz = $"""
        UPDATE firmalar SET BORC = @borc, ACIKLAMA = @aciklama, BORCDATE = GETDATE() WHERE ID = @id;
        IF @@ROWCOUNT = 1 BEGIN {LogSql} SELECT 1; END ELSE SELECT 0;
        """;

    private const string MesajGonder = $"""
        INSERT INTO mesajlar (KIMDEN, KIME, BASLIK, MESAJ, TARIH, DURUM)
        SELECT @kullaniciId, ID, @baslik, @mesaj, GETDATE(), 0 FROM users
        WHERE USERLEVEL <> 'a' AND ((@herkes = 1 AND YACT = 1) OR (@herkes = 0 AND ID = @kime));
        DECLARE @adet int = @@ROWCOUNT;
        SET @log = @log + CAST(@adet AS varchar(12)) + ' kisi';
        {LogSql}
        SELECT @adet;
        """;

    private const string Yoneticiler = "SELECT ID, USERNAME, ADMINRIGHTS, ACTIONDATE FROM users WITH (NOLOCK) WHERE USERLEVEL = 'a' ORDER BY USERNAME";

    private const string YetkiYaz = $"""
        UPDATE users SET ADMINRIGHTS = @yetkiler WHERE ID = @id AND USERLEVEL = 'a';
        IF @@ROWCOUNT = 1 BEGIN {LogSql} SELECT 1; END ELSE SELECT 0;
        """;

    public static void MapYoneticiDiger(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/yonetici").WithTags("Yönetici").RequireAuthorization();

        // ---- RF-ID kartları ----
        g.MapGet("/kartlar", (int kullanici, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "RF", async _ =>
            Results.Ok((await db.SorguAsync(Kartlar, new Dictionary<string, object?> { ["kullanici"] = kullanici }, ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                kartNo = RaporYardimci.Metin(s["KIMLIKID"]) ?? "",
                adSoyad = RaporYardimci.Metin(s["ADSOYAD"]),
                ehliyetNo = RaporYardimci.Metin(s["EHLIYETNO"]),
                gsmNo = RaporYardimci.Metin(s["GSMNO"]),
                kayitTarihi = s["CREATEDATE"] as DateTime?,
            }))));

        g.MapPost("/kartlar", (KartIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "RF", k => KartYaz(null, i, k, h, db, ct)));
        g.MapPut("/kartlar/{id:int}", (int id, KartIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "RF", k => KartYaz(id, i, k, h, db, ct)));
        g.MapDelete("/kartlar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "RF", async k =>
            await db.TekDegerAsync<int>(KartSil, Log(k, h, $"/yonetici/kartlar/{id} sil", new() { ["id"] = id }), ct) == 1
                ? Results.Ok(new { mesaj = "Kart silindi." }) : Results.NotFound(new { error = "Kart bulunamadı." })));

        // ---- Firma borcu ----
        g.MapPut("/firmalar/{id:int}/borc", (int id, BorcIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "FB", async k =>
        {
            if (i.Borc < 0 || i.Borc > 100_000_000) return Hata("Borç tutarı geçersiz.");
            var p = Log(k, h, $"/yonetici/firmalar/{id} borc {i.Borc}", new() { ["id"] = id, ["borc"] = i.Borc, ["aciklama"] = Kirp(i.Aciklama, 250) });
            return await db.TekDegerAsync<int>(BorcYaz, p, ct) == 1
                ? Results.Ok(new { mesaj = "Firma borcu kaydedildi." }) : Results.NotFound(new { error = "Firma bulunamadı." });
        }));

        // ---- Mesaj gönder ----
        g.MapPost("/mesajlar", (MesajIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "MG", async k =>
        {
            var baslik = Kirp(i.Baslik, 200);
            var mesaj = Kirp(i.Mesaj, 4000);
            if (baslik.Length == 0 || mesaj.Length == 0) return Hata("Başlık ve mesaj giriniz.");
            if (!i.Herkese && i.Kime is not > 0) return Hata("Alıcı seçiniz.");
            var p = Log(k, h, $"/yonetici/mesajlar {(i.Herkese ? "herkese" : i.Kime.ToString())} ", new()
            {
                ["herkes"] = i.Herkese ? 1 : 0, ["kime"] = i.Kime ?? 0, ["baslik"] = baslik, ["mesaj"] = mesaj,
            });
            var adet = await db.TekDegerAsync<int>(MesajGonder, p, ct);
            return adet > 0 ? Results.Ok(new { mesaj = $"Mesaj {adet} kullanıcıya gönderildi." }) : Hata("Alıcı bulunamadı.");
        }));

        // ---- Yönetici yetkileri ----
        g.MapGet("/yetkiler", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "YY", async _ =>
            Results.Ok(new
            {
                kodlar = YetkiKodlari.Select(y => new { kod = y.Kod, grup = y.Grup, baslik = y.Baslik }),
                yoneticiler = (await db.SorguAsync(Yoneticiler, null, ct)).Select(s => new
                {
                    id = Convert.ToInt32(s["ID"]),
                    kullaniciAdi = RaporYardimci.Metin(s["USERNAME"]) ?? "",
                    yetkiler = (s["ADMINRIGHTS"] as string ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    sonIslem = s["ACTIONDATE"] is DateTime d && d.Year > 1980 ? d : (DateTime?)null,
                }),
            })));

        g.MapPut("/yetkiler/{id:int}", (int id, YetkiIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => YoneticiEndpoints.Yetkili(h, o, ct, "YY", async k =>
        {
            var gecerli = YetkiKodlari.Select(y => y.Kod).ToHashSet();
            var yetkiler = (i.Yetkiler ?? []).Where(gecerli.Contains).Distinct().ToList();
            if (id == k.Id && !yetkiler.Contains("YY")) return Hata("Kendi hesabınızdan yönetici yetkileri iznini kaldıramazsınız.");
            var metin = yetkiler.Count > 0 ? string.Join(",", YetkiKodlari.Select(y => y.Kod).Where(yetkiler.Contains)) : "-";
            var p = Log(k, h, $"/yonetici/yetkiler/{id} {metin}", new() { ["id"] = id, ["yetkiler"] = metin });
            return await db.TekDegerAsync<int>(YetkiYaz, p, ct) == 1
                ? Results.Ok(new { mesaj = "Yönetici yetkileri kaydedildi." }) : Results.NotFound(new { error = "Yönetici bulunamadı." });
        }));
    }

    private static async Task<IResult> KartYaz(int? id, KartIstegi i, OturumKullanici k, HttpContext h, SqlDb db, CancellationToken ct)
    {
        var kart = Kirp(i.KartNo, 30);
        if (kart.Length < 2) return Hata("Kart numarasını giriniz.");
        var p = Log(k, h, $"/yonetici/kartlar {(id is null ? "ekle" : $"{id} guncelle")} {kart}", new()
        {
            ["id"] = id, ["kullanici"] = i.KullaniciId, ["kart"] = kart,
            ["ad"] = Bos(Kirp(i.AdSoyad, 120)), ["ehliyet"] = Bos(Kirp(i.EhliyetNo, 120)), ["gsm"] = Bos(Kirp(i.GsmNo, 30)),
        });
        return await db.TekDegerAsync<int>(KartKaydet, p, ct) switch
        {
            -1 => Hata("Bu kart numarası bu kullanıcıda kayıtlı."),
            0 => Results.NotFound(new { error = "Kullanıcı ya da kart bulunamadı." }),
            var yeni => Results.Ok(new { id = yeni, mesaj = id is null ? "Kart eklendi." : "Kart güncellendi." }),
        };
    }

    private static Dictionary<string, object?> Log(OturumKullanici k, HttpContext h, string yol, Dictionary<string, object?> p)
    {
        p["kullaniciId"] = k.Id;
        p["ip"] = h.Connection.RemoteIpAddress?.ToString() ?? "-";
        p["log"] = $"{k.KullaniciAdi} --> {yol}";
        return p;
    }

    // Eski kayıtlarda boş alan "-".
    private static string Bos(string s) => s.Length > 0 ? s : "-";
    private static string Kirp(string? s, int uz) { var t = (s ?? "").Trim(); return t.Length > uz ? t[..uz] : t; }
    private static IResult Hata(string m) => Results.BadRequest(new { error = m });
}
