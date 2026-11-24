using System.Globalization;
using System.Text.RegularExpressions;
using Karmobil.Api.Auth;
using Karmobil.Api.Data;
using Karmobil.Api.Raporlar;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Yönetici paneli (eski admins/): yalnız USERLEVEL 'a' hesaplar; her işlem users.ADMINRIGHTS kodlarıyla ayrıca denetlenir
/// (eskide kodlar yalnız düğmeleri gizliyordu, sunucu denetlemiyordu).
///
/// Araç yönetimi (eski admins/aracYonetimi.asp): araç ekle (CE), düzenle (CD), sil (CS); abonelik / hizmet tarihleri (CA),
/// PTS / FMS (PRO), araca kullanıcı atama (CK). Gateway'in kullandığı CIHAZID yalnız yeni kayıtta yazılır: eski formda var olan
/// aracın cihaz kimliği değiştirilince UPDATE ... WHERE CIHAZID = yeni değer çalıştığı için başka aracın kaydı ezilebiliyordu;
/// cihaz değişimi "Araç bilgisi taşı" ekranının işi. CIHAZID ve IMEI başka araçta varsa kayıt reddedilir.
/// Farklar: kayıt cihazsensor'da yalnız motor blokaj (MB) satırına dokunur (eskisi tüm satırları silip XI ısı alarmını da
/// siliyordu); uyarilar (muayene/sigorta uyarı seçimleri) kullanıcıların kendi ayarı olduğu için yönetici kaydında ezilmez.
/// Her yazma logs tablosuna eski site biçiminde ("kullanıcı --> sayfa") işlenir.
/// </summary>
public static class YoneticiEndpoints
{
    public sealed record AracIstegi(
        string? CihazId, string? Gsm, string? Imei, string? DvrAdresi,
        string? Plaka, string? AracSahibi, string? AracCinsi, string? AracMarkasi, string? AracTipi, string? Surucu, string? Aciklama, int Ikon,
        string? Muayene1, string? Muayene2, string? Sigorta1, string? Sigorta2, string? Kasko1, string? Kasko2, string? Egzoz1, string? Egzoz2,
        bool Abone, string? Aktivasyon, string? HizmetBitis, string? DurumAciklama, int? AboneligiUygula,
        bool Pts, bool Fms, bool MotorBlokaj, int[]? Kullanicilar);

    // Eski liste: kullanıcı seçilmeden ya da arama yapılmadan boş gelirdi (top 0); burada tüm araçlar (≈360) tek seferde döner,
    // süzme arayüzde. @kullanici: NULL tümü, -9 stoktaki (hiç kullanıcıya bağlı olmayan), > 0 o kullanıcının araçları.
    private const string AracListesi = """
        SELECT c.ID, c.CIHAZID, c.PLAKA, c.STATUS, c.GSM, c.IMEINO, c.SERVER2, c.KONTROLTARIH,
               (SELECT COUNT(*) FROM userclients uc WHERE uc.CLIENTID = c.ID) AS KULLANICI
        FROM clients c
        WHERE (@kullanici::int IS NULL
               OR (@kullanici::int = -9 AND NOT EXISTS (SELECT 1 FROM userclients uc WHERE uc.CLIENTID = c.ID))
               OR c.ID IN (SELECT CLIENTID FROM userclients WHERE USERID = @kullanici::int))
        ORDER BY c.ID
        """;

    private const string AracKaydi = """
        SELECT c.ID, c.CIHAZID, c.CIHAZTIPI, c.GSM, c.IMEINO, c.DVRIPNO, c.PLAKA, c.ARACSAHIBI, c.ARACCINSI, c.ARACMARKASI, c.ARACTIPI,
               c.SOFOR, c.EHLIYETNO, c.ICON, c.MTARIH1, c.MTARIH2, c.STARIH1, c.STARIH2, c.KTARIH1, c.KTARIH2, c.ETARIH1, c.ETARIH2,
               c.STATUS, c.SERVER1, c.SERVER2, c.DURUMACIKLAMA, c.PTS, c.FMS, c.MOTOR, c.KAYITTARIHI, c.ILKSINYALTARIH, c.KONTROLTARIH,
               CASE WHEN EXISTS (SELECT 1 FROM cihazsensor s WHERE s.CIHAZID = c.CIHAZID AND s.KOMUT = 'MB') THEN 1 ELSE 0 END AS MB
        FROM clients c WHERE c.ID = @id
        """;

    private const string AracKullanicilari = """
        SELECT u.ID, u.USERNAME, u.FIRMAKODU, u.GROUPID FROM userclients uc JOIN users u ON u.ID = uc.USERID
        WHERE uc.CLIENTID = @id ORDER BY u.FIRMAKODU, u.USERNAME
        """;

    // Atama listeleri için yönetici olmayan tüm hesaplar. GROUPID = 0 ana hesap (eski listede "*" ile gösteriliyordu).
    private const string KullaniciOzetleri = """
        SELECT ID, USERNAME, FIRMAKODU, GROUPID, YACT FROM users WHERE USERLEVEL <> 'a' ORDER BY FIRMAKODU, USERNAME
        """;

    // Ortak denetim (AracYazAsync): CIHAZID başka araçta (-1), IMEI başka araçta (-2; değiştirilmediyse mevcut çift kayda dokunulmaz).
    private const string CihazCakisma = "SELECT 1 FROM clients WHERE CIHAZID = @cihazId::text AND ID <> COALESCE(@id::int, 0) LIMIT 1";
    private const string ImeiCakisma = """
        SELECT 1 FROM clients WHERE @imei::text NOT IN ('', '-') AND IMEINO = @imei::text AND ID <> COALESCE(@id::int, 0)
          AND NOT EXISTS (SELECT 1 FROM clients WHERE ID = @id::int AND IMEINO = @imei::text)
        LIMIT 1
        """;

    // Motor blokaj donanımı (eski "Araçtaki sensörler" listesindeki MB): MOTOR 2 = donanım yok, 0/1 = açık/kilitli.
    private const string MotorVar = """
        DELETE FROM cihazsensor WHERE CIHAZID = @cihazNo AND KOMUT = 'MB';
        INSERT INTO cihazsensor (KOMUT, CIHAZID) VALUES ('MB', @cihazNo);
        UPDATE clients SET MOTOR = 0 WHERE ID = @hedef AND MOTOR = 2;
        """;
    private const string MotorYok = """
        DELETE FROM cihazsensor WHERE CIHAZID = @cihazNo AND KOMUT = 'MB';
        UPDATE clients SET MOTOR = 2 WHERE ID = @hedef;
        """;

    // "Abonelik bilgilerini tüm araçlara uygula": seçilen kullanıcının tüm araçlarına aynı hizmet tarihleri (eski srvcheck).
    // Eskide güncellemede abone durumu ve açıklama da aktarılıyordu, yeni kayıtta yalnız tarihler; aynı tutuldu.
    private const string AbonelikUygulaSql = """
        UPDATE clients SET SERVER1 = @srv1, SERVER2 = @srv2,
               STATUS = CASE WHEN @yeni = 1 THEN STATUS ELSE @status END,
               DURUMACIKLAMA = CASE WHEN @yeni = 1 THEN DURUMACIKLAMA ELSE @durumAciklama END
        WHERE @uygula::int IS NOT NULL AND ID IN (SELECT CLIENTID FROM userclients WHERE USERID = @uygula::int)
        """;

    private const string LogSql = "INSERT INTO logs (USERID, ACTION, DATE, IPNO) VALUES (@kullaniciId, @log, GETDATE(), @ip);";

    private const string AracEkle = """
        INSERT INTO clients (CIHAZID, GSM, IMEINO, DVRIPNO, PLAKA, ARACSAHIBI, ARACCINSI, ARACMARKASI, ARACTIPI, SOFOR, EHLIYETNO, ICON,
                             MTARIH1, MTARIH2, STARIH1, STARIH2, KTARIH1, KTARIH2, ETARIH1, ETARIH2,
                             STATUS, SERVER1, SERVER2, DURUMACIKLAMA, PTS, FMS, MOTOR)
        VALUES (@cihazId, @gsm, @imei, @dvr, @plaka, @aracSahibi, @aracCinsi, @aracMarkasi, @aracTipi, @surucu, @aciklama, @ikon,
                COALESCE(@m1::timestamp, '2020-01-01'), COALESCE(@m2::timestamp, '2020-01-01'), COALESCE(@s1::timestamp, '2020-01-01'), COALESCE(@s2::timestamp, '2020-01-01'),
                COALESCE(@k1::timestamp, '2020-01-01'), COALESCE(@k2::timestamp, '2020-01-01'), COALESCE(@e1::timestamp, '2020-01-01'), COALESCE(@e2::timestamp, '2020-01-01'),
                @status, @srv1, @srv2, @durumAciklama, @pts, @fms, 2)
        RETURNING ID
        """;

    // Yetkisi olmayan alanlar (@ca abonelik, @pro PTS/FMS) mevcut değerini korur. Boş bırakılan metin önceden "-" ise öyle kalır.
    private const string AracGuncelle = """
        UPDATE clients SET
            GSM = @gsm, IMEINO = @imei, DVRIPNO = @dvr, PLAKA = @plaka, ICON = @ikon,
            ARACSAHIBI = CASE WHEN @aracSahibi = '' AND ARACSAHIBI = '-' THEN '-' ELSE @aracSahibi END,
            ARACCINSI = CASE WHEN @aracCinsi = '' AND ARACCINSI = '-' THEN '-' ELSE @aracCinsi END,
            ARACMARKASI = CASE WHEN @aracMarkasi = '' AND ARACMARKASI = '-' THEN '-' ELSE @aracMarkasi END,
            ARACTIPI = CASE WHEN @aracTipi = '' AND ARACTIPI = '-' THEN '-' ELSE @aracTipi END,
            SOFOR = CASE WHEN @surucu = '' AND SOFOR = '-' THEN '-' ELSE @surucu END,
            EHLIYETNO = CASE WHEN @aciklama = '' AND EHLIYETNO = '-' THEN '-' ELSE @aciklama END,
            MTARIH1 = COALESCE(@m1, MTARIH1), MTARIH2 = COALESCE(@m2, MTARIH2), STARIH1 = COALESCE(@s1, STARIH1), STARIH2 = COALESCE(@s2, STARIH2),
            KTARIH1 = COALESCE(@k1, KTARIH1), KTARIH2 = COALESCE(@k2, KTARIH2), ETARIH1 = COALESCE(@e1, ETARIH1), ETARIH2 = COALESCE(@e2, ETARIH2),
            STATUS = CASE WHEN @ca = 1 THEN @status ELSE STATUS END,
            SERVER1 = CASE WHEN @ca = 1 THEN @srv1 ELSE SERVER1 END,
            SERVER2 = CASE WHEN @ca = 1 THEN @srv2 ELSE SERVER2 END,
            DURUMACIKLAMA = CASE WHEN @ca = 1 THEN @durumAciklama ELSE DURUMACIKLAMA END,
            PTS = CASE WHEN @pro = 1 THEN @pts ELSE PTS END,
            FMS = CASE WHEN @pro = 1 THEN @fms ELSE FMS END
        WHERE ID = @id
        """;

    // Bağlı kayıtları (userclients, groupmembers, mailalarm, smsalarm, uyarilar) clients_del tetikleyicisi siler
    // (db/eski_tetikleyici.sql). Konum geçmişi kalır (eskisi gibi).
    private const string AracSil = "DELETE FROM clients WHERE ID = @id";

    // Atama: yalnız yönetici olmayan hesaplar. {0} kullanıcı parametreleri.
    private const string KullaniciAtaSql = """
        DELETE FROM userclients WHERE CLIENTID = @hedef;
        INSERT INTO userclients (USERID, CLIENTID) SELECT ID, @hedef FROM users WHERE USERLEVEL <> 'a' AND ID IN ({0});
        """;

    // Araç bilgisi taşı (eski admins/aracTasi.asp, yetki CC): cihaz değişiminde kaynak kaydın araç bilgileri, abonelik ve kullanıcı
    // atamaları hedef kayda (genelde stoktaki yeni cihaz) kopyalanır; CIHAZID'lere ve cihaza bağlı ayarlara (alarm, komut) dokunulmaz.
    // Eskiden farklı: hedef araç kaynağın gruplarına da eklenir; istenirse kaynak kayıt stoğa alınır (kullanıcı ve grup bağları kaldırılır),
    // böylece kullanıcılar aynı plakayı iki kez görmez. SIM kart da taşındıysa GSM kopyalanır.
    private const string TasiAraclarVar = """
        SELECT CASE WHEN @id <> @hedef AND EXISTS (SELECT 1 FROM clients WHERE ID = @id) AND EXISTS (SELECT 1 FROM clients WHERE ID = @hedef)
                    THEN 1 ELSE 0 END
        """;
    private const string AracTasi = """
        UPDATE clients h SET PLAKA = k.PLAKA, ARACSAHIBI = k.ARACSAHIBI, ARACCINSI = k.ARACCINSI, ARACMARKASI = k.ARACMARKASI, ARACTIPI = k.ARACTIPI,
               SOFOR = k.SOFOR, EHLIYETNO = k.EHLIYETNO, ICON = k.ICON, DVRIPNO = k.DVRIPNO,
               MTARIH1 = k.MTARIH1, MTARIH2 = k.MTARIH2, STARIH1 = k.STARIH1, STARIH2 = k.STARIH2,
               KTARIH1 = k.KTARIH1, KTARIH2 = k.KTARIH2, ETARIH1 = k.ETARIH1, ETARIH2 = k.ETARIH2,
               STATUS = k.STATUS, SERVER1 = k.SERVER1, SERVER2 = k.SERVER2, DURUMACIKLAMA = k.DURUMACIKLAMA, PTS = k.PTS, FMS = k.FMS,
               GSM = CASE WHEN @gsm = 1 THEN k.GSM ELSE h.GSM END
        FROM clients k WHERE k.ID = @id AND h.ID = @hedef;
        DELETE FROM userclients WHERE CLIENTID = @hedef;
        INSERT INTO userclients (USERID, CLIENTID) SELECT USERID, @hedef FROM userclients WHERE CLIENTID = @id;
        INSERT INTO groupmembers (GROUPID, CLIENTID) SELECT g.GROUPID, @hedef FROM groupmembers g
            WHERE g.CLIENTID = @id AND NOT EXISTS (SELECT 1 FROM groupmembers x WHERE x.GROUPID = g.GROUPID AND x.CLIENTID = @hedef);
        """;
    private const string KaynagiStogaAl = """
        DELETE FROM userclients WHERE CLIENTID = @id;
        DELETE FROM groupmembers WHERE CLIENTID = @id;
        """;

    // Toplu abonelik işlemleri (eski admins/abonelik_islemleri.asp, yetki CA). {0} araç parametreleri.
    private const string TopluAbonelik = "UPDATE clients SET STATUS = @abone, SERVER1 = @srv1, SERVER2 = @srv2 WHERE ID IN (/*ARACLAR*/)";

    public sealed record TasimaIstegi(int HedefId, bool Gsm, bool EskiyiStogaAl);
    public sealed record TopluAbonelikIstegi(int[]? Araclar, bool Abone, string? Aktivasyon, string? HizmetBitis);

    private const string VekilHedef = "SELECT ID, USERNAME, YACT, USERLEVEL FROM users WHERE ID = @id";

    private static readonly Regex CihazBicimi = new(@"^[0-9A-Za-z_\-]{3,64}$", RegexOptions.Compiled);
    private static readonly Regex GsmBicimi = new(@"^[0-9+ ]{0,24}$", RegexOptions.Compiled);

    public static void MapYonetici(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/yonetici").WithTags("Yönetici").RequireAuthorization();

        g.MapGet("/kullanicilar-ozet", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, null, async _ =>
            Results.Ok((await db.SorguAsync(KullaniciOzetleri, null, ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                kullaniciAdi = RaporYardimci.Metin(s["USERNAME"]) ?? "",
                firma = RaporYardimci.Metin(s["FIRMAKODU"]),
                ana = Sayi(s["GROUPID"]) == 0,
                aktif = Sayi(s["YACT"]) == 1,
            }))));

        g.MapGet("/araclar", (int? kullanici, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, null, async _ =>
            Results.Ok((await db.SorguAsync(AracListesi, new Dictionary<string, object?> { ["kullanici"] = kullanici }, ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                cihazId = RaporYardimci.Metin(s["CIHAZID"]) ?? "",
                plaka = RaporYardimci.Metin(s["PLAKA"]),
                abone = Sayi(s["STATUS"]) == 1,
                gsm = RaporYardimci.Metin(s["GSM"]),
                imei = RaporYardimci.Metin(s["IMEINO"]),
                hizmetBitis = s["SERVER2"] as DateTime?,
                sonSinyal = s["KONTROLTARIH"] as DateTime?,
                kullaniciSayisi = Convert.ToInt32(s["KULLANICI"]),
            }))));

        g.MapGet("/araclar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, null, async _ =>
        {
            var p = new Dictionary<string, object?> { ["id"] = id };
            var s = await db.TekSatirAsync(AracKaydi, p, ct);
            if (s is null) return Results.NotFound(new { error = "Araç bulunamadı." });
            var kullanicilar = (await db.SorguAsync(AracKullanicilari, p, ct)).Select(u => new
            {
                id = Convert.ToInt32(u["ID"]),
                kullaniciAdi = RaporYardimci.Metin(u["USERNAME"]) ?? "",
                firma = RaporYardimci.Metin(u["FIRMAKODU"]),
                ana = Sayi(u["GROUPID"]) == 0,
            });
            return Results.Ok(new
            {
                id,
                cihazId = RaporYardimci.Metin(s["CIHAZID"]) ?? "",
                cihazTipi = RaporYardimci.Metin(s["CIHAZTIPI"]),
                gsm = RaporYardimci.Metin(s["GSM"]),
                imei = RaporYardimci.Metin(s["IMEINO"]),
                dvrAdresi = RaporYardimci.Metin(s["DVRIPNO"]),
                plaka = RaporYardimci.Metin(s["PLAKA"]),
                aracSahibi = RaporYardimci.Metin(s["ARACSAHIBI"]),
                aracCinsi = RaporYardimci.Metin(s["ARACCINSI"]),
                aracMarkasi = RaporYardimci.Metin(s["ARACMARKASI"]),
                aracTipi = RaporYardimci.Metin(s["ARACTIPI"]),
                surucu = RaporYardimci.Metin(s["SOFOR"]),
                aciklama = RaporYardimci.Metin(s["EHLIYETNO"]),
                ikon = (int)Sayi(s["ICON"]),
                muayene1 = Gun(s["MTARIH1"]), muayene2 = Gun(s["MTARIH2"]),
                sigorta1 = Gun(s["STARIH1"]), sigorta2 = Gun(s["STARIH2"]),
                kasko1 = Gun(s["KTARIH1"]), kasko2 = Gun(s["KTARIH2"]),
                egzoz1 = Gun(s["ETARIH1"]), egzoz2 = Gun(s["ETARIH2"]),
                abone = Sayi(s["STATUS"]) == 1,
                aktivasyon = Gun(s["SERVER1"]),
                hizmetBitis = Gun(s["SERVER2"]),
                durumAciklama = RaporYardimci.Metin(s["DURUMACIKLAMA"]),
                pts = Sayi(s["PTS"]) == 1,
                fms = Sayi(s["FMS"]) == 1,
                motorBlokaj = Sayi(s["MB"]) == 1,
                motor = (int)Sayi(s["MOTOR"]),
                kayitTarihi = s["KAYITTARIHI"] as DateTime?,
                ilkSinyal = s["ILKSINYALTARIH"] as DateTime?,
                sonSinyal = s["KONTROLTARIH"] as DateTime?,
                kullanicilar,
            });
        }));

        g.MapPost("/araclar", (AracIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "CE", async k =>
        {
            var cihazId = istek.CihazId?.Trim() ?? "";
            if (!CihazBicimi.IsMatch(cihazId)) return Hata("Cihaz ID 3-64 karakter olmalı (harf, rakam, - ve _).");
            var (p, hata) = Hazirla(k, h, istek, null);
            if (hata is not null) return hata;
            p["cihazId"] = cihazId;
            p["log"] = $"{k.KullaniciAdi} --> /yonetici/araclar ekle ";
            var sonuc = await AracYazAsync(db, p, KullaniciSql(k, p, istek.Kullanicilar, yeni: true), yeni: true, ct);
            return Sonuc(sonuc, "Yeni araç kaydedildi.", sonuc);
        }));

        g.MapPut("/araclar/{id:int}", (int id, AracIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "CD", async k =>
        {
            var (p, hata) = Hazirla(k, h, istek, id);
            if (hata is not null) return hata;
            p["log"] = $"{k.KullaniciAdi} --> /yonetici/araclar/{id} guncelle";
            var sonuc = await AracYazAsync(db, p, KullaniciSql(k, p, istek.Kullanicilar, yeni: false), yeni: false, ct);
            return Sonuc(sonuc, "Araç bilgileri güncellendi.", null);
        }));

        g.MapDelete("/araclar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "CS", async k =>
        {
            var p = new Dictionary<string, object?> { ["id"] = id, ["kullaniciId"] = k.Id, ["ip"] = Ip(h), ["log"] = $"{k.KullaniciAdi} --> /yonetici/araclar/{id} sil" };
            return await LogluAsync(db, AracSil, p, ct) == 1
                ? Results.Ok(new { mesaj = "Araç kaydı silindi." }) : Results.NotFound(new { error = "Araç bulunamadı." });
        }));

        g.MapPost("/araclar/{id:int}/tasi", (int id, TasimaIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "CC", async k =>
        {
            var p = new Dictionary<string, object?>
            {
                ["id"] = id, ["hedef"] = istek.HedefId, ["gsm"] = istek.Gsm ? 1 : 0, ["stok"] = istek.EskiyiStogaAl ? 1 : 0,
                ["kullaniciId"] = k.Id, ["ip"] = Ip(h), ["log"] = $"{k.KullaniciAdi} --> /yonetici/araclar/{id} tasi {istek.HedefId}",
            };
            var tasindi = await db.IslemAsync(async t =>
            {
                if (await t.TekDegerAsync<int>(TasiAraclarVar, p) != 1) return 0;
                await t.CalistirAsync(AracTasi, p);
                if (istek.EskiyiStogaAl) await t.CalistirAsync(KaynagiStogaAl, p);
                await t.CalistirAsync(LogSql, p);
                return 1;
            }, ct);
            return tasindi == 1
                ? Results.Ok(new { id = istek.HedefId, mesaj = "Araç bilgileri ve kullanıcı atamaları hedef kayda taşındı." })
                : Hata("Kaynak ve hedef farklı, kayıtlı iki araç olmalı.");
        }));

        g.MapPut("/abonelik", (TopluAbonelikIstegi istek, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Yetkili(h, o, ct, "CA", async k =>
        {
            var liste = (istek.Araclar ?? []).Where(x => x > 0).Distinct().Take(2000).ToArray();
            if (liste.Length == 0) return Hata("Araç seçiniz.");
            if (Tarih(istek.Aktivasyon) is not { } srv1 || Tarih(istek.HizmetBitis) is not { } srv2) return Hata("Aktivasyon ve hizmet bitiş tarihlerini giriniz.");
            if (srv2 < srv1) return Hata("Hizmet bitişi aktivasyon tarihinden önce olamaz.");
            var p = new Dictionary<string, object?>
            {
                ["abone"] = istek.Abone ? 1 : 0, ["srv1"] = srv1, ["srv2"] = srv2,
                ["kullaniciId"] = k.Id, ["ip"] = Ip(h), ["log"] = $"{k.KullaniciAdi} --> /yonetici/abonelik ",
            };
            for (var i = 0; i < liste.Length; i++) p["c" + i] = liste[i];
            var adet = await db.IslemAsync(async t =>
            {
                var n = await t.CalistirAsync(TopluAbonelik.Replace("/*ARACLAR*/", string.Join(",", liste.Select((_, i) => "@c" + i))), p);
                p["log"] = $"{p["log"]}{n} arac";
                await t.CalistirAsync(LogSql, p);
                return n;
            }, ct);
            return Results.Ok(new { mesaj = $"{adet} aracın abonelik bilgileri güncellendi." });
        }));

        // Kullanıcı olarak giriş (eski admins/logins.asp): eskisi users.SESSION_ID'yi değiştirip kullanıcının açık oturumunu
        // etkileyebiliyordu; burada yalnız o kullanıcı adına 4 saatlik ayrı bir jeton üretilir, kullanıcının kaydına yazılmaz.
        g.MapPost("/kullanici-girisi/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, AuthService auth, CancellationToken ct) => Yetkili(h, o, ct, null, async k =>
        {
            var s = await db.TekSatirAsync(VekilHedef, new Dictionary<string, object?> { ["id"] = id }, ct);
            if (s is null || (s["USERLEVEL"] as string)?.Trim() == "a") return Results.NotFound(new { error = "Kullanıcı bulunamadı." });
            if (Sayi(s["YACT"]) == 0) return Hata("Kullanıcı hesabı pasif.");
            var ad = (string)s["USERNAME"]!;
            await db.CalistirAsync(LogSql, new Dictionary<string, object?> { ["kullaniciId"] = k.Id, ["ip"] = Ip(h), ["log"] = $"{k.KullaniciAdi} --> /yonetici/kullanici-girisi {ad}" }, ct);
            return Results.Ok(new { token = auth.JetonUret(id, ad, k.KullaniciAdi) });
        }));
    }

    private static (Dictionary<string, object?> P, IResult? Hata) Hazirla(OturumKullanici k, HttpContext h, AracIstegi i, int? id)
    {
        var plaka = Kirp(i.Plaka, 150);
        if (plaka.Length == 0) return ([], Hata("Plaka giriniz."));
        var gsm = (i.Gsm ?? "").Trim();
        if (!GsmBicimi.IsMatch(gsm)) return ([], Hata("GSM numarası yalnız rakam içermeli."));
        var imei = Kirp(i.Imei, 64);

        var tarihler = new Dictionary<string, string?>
        {
            ["m1"] = i.Muayene1, ["m2"] = i.Muayene2, ["s1"] = i.Sigorta1, ["s2"] = i.Sigorta2,
            ["k1"] = i.Kasko1, ["k2"] = i.Kasko2, ["e1"] = i.Egzoz1, ["e2"] = i.Egzoz2,
        };
        var ca = k.YoneticiYetkileri.Contains("CA");
        var pro = k.YoneticiYetkileri.Contains("PRO");
        // Yeni kayıtta abonelik yetkisi yoksa eski formdaki gibi abone ve bir yıllık hizmet.
        var bugun = DateTime.Today;
        var srv1 = ca ? Tarih(i.Aktivasyon) ?? bugun : bugun;
        var srv2 = ca ? Tarih(i.HizmetBitis) ?? bugun.AddMonths(12) : bugun.AddMonths(12);
        if (srv2 < srv1) return ([], Hata("Hizmet bitişi aktivasyon tarihinden önce olamaz."));

        var p = new Dictionary<string, object?>
        {
            ["id"] = id, ["kullaniciId"] = k.Id, ["ip"] = Ip(h),
            ["gsm"] = gsm, ["imei"] = imei, ["dvr"] = Kirp(i.DvrAdresi, 120), ["plaka"] = plaka,
            ["aracSahibi"] = Kirp(i.AracSahibi, 150), ["aracCinsi"] = Kirp(i.AracCinsi, 64), ["aracMarkasi"] = Kirp(i.AracMarkasi, 64),
            ["aracTipi"] = Kirp(i.AracTipi, 64), ["surucu"] = Kirp(i.Surucu, 150), ["aciklama"] = Kirp(i.Aciklama, 150),
            ["ikon"] = Math.Max(1, i.Ikon),
            ["ca"] = ca ? 1 : 0, ["status"] = !ca || i.Abone ? 1 : 0, ["srv1"] = srv1, ["srv2"] = srv2,
            ["durumAciklama"] = ca ? Kirp(i.DurumAciklama, 200) : "",
            ["uygula"] = ca && i.AboneligiUygula > 0 ? i.AboneligiUygula : null,
            ["pro"] = pro ? 1 : 0, ["pts"] = pro && i.Pts ? 1 : 0, ["fms"] = pro && i.Fms ? 1 : 0,
            ["mb"] = i.MotorBlokaj ? 1 : 0,
        };
        foreach (var (ad, deger) in tarihler) p[ad] = Tarih(deger);
        return (p, null);
    }

    /// <summary>
    /// Araç ekleme / güncelleme tek işlemde: çakışma denetimi (-1 CIHAZID, -2 IMEI), kayıt, motor blokaj donanımı, kullanıcı ataması,
    /// "aboneliği tüm araçlara uygula" ve işlem günlüğü. Eklemede yeni kimlik, güncellemede 1, araç yoksa 0 döner.
    /// </summary>
    private static Task<int> AracYazAsync(SqlDb db, Dictionary<string, object?> p, string kullaniciSql, bool yeni, CancellationToken ct) =>
        db.IslemAsync(async t =>
        {
            p["yeni"] = yeni ? 1 : 0;
            if (yeni) p["cihazNo"] = p["cihazId"];
            else
            {
                if (await t.TekDegerAsync<string>("SELECT CIHAZID FROM clients WHERE ID = @id", p) is not { } cihazNo) return 0;
                p["cihazNo"] = cihazNo;
                p["cihazId"] = null;
            }
            if (p["cihazId"] is not null && await t.TekDegerAsync<int?>(CihazCakisma, p) is not null) { t.GeriAl(); return -1; }
            if (await t.TekDegerAsync<int?>(ImeiCakisma, p) is not null) { t.GeriAl(); return -2; }

            if (yeni) p["hedef"] = await t.TekDegerAsync<int>(AracEkle, p);
            else
            {
                await t.CalistirAsync(AracGuncelle, p);
                p["hedef"] = p["id"];
            }
            await t.CalistirAsync(Convert.ToInt32(p["mb"], CultureInfo.InvariantCulture) == 1 ? MotorVar : MotorYok, p);
            if (kullaniciSql.Length > 0) await t.CalistirAsync(kullaniciSql, p);
            await t.CalistirAsync(AbonelikUygulaSql, p);
            if (yeni) p["log"] = $"{p["log"]}{p["hedef"]}";
            await t.CalistirAsync(LogSql, p);
            return yeni ? Convert.ToInt32(p["hedef"], CultureInfo.InvariantCulture) : 1;
        }, ct);

    /// <summary>Tek satırlık yazma + işlem günlüğü (eski "IF @@ROWCOUNT = 1 BEGIN log; SELECT 1 END ELSE SELECT 0").</summary>
    internal static Task<int> LogluAsync(SqlDb db, string sql, Dictionary<string, object?> p, CancellationToken ct) =>
        db.IslemAsync(async t =>
        {
            if (await t.CalistirAsync(sql, p) != 1) { t.GeriAl(); return 0; }
            await t.CalistirAsync(LogSql, p);
            return 1;
        }, ct);

    /// <summary>Kullanıcı atama SQL'i: yalnız CK yetkisiyle; yetki yoksa mevcut atamalar korunur (yeni kayıtta atama yapılmaz).</summary>
    private static string KullaniciSql(OturumKullanici k, Dictionary<string, object?> p, int[]? kullanicilar, bool yeni)
    {
        if (!k.YoneticiYetkileri.Contains("CK") || kullanicilar is null) return "";
        var liste = kullanicilar.Where(x => x > 0).Distinct().Take(500).ToArray();
        if (liste.Length == 0) return yeni ? "" : "DELETE FROM userclients WHERE CLIENTID = @hedef;";
        for (var i = 0; i < liste.Length; i++) p["u" + i] = liste[i];
        return string.Format(KullaniciAtaSql, string.Join(",", liste.Select((_, i) => "@u" + i)));
    }

    private static IResult Sonuc(int sonuc, string mesaj, int? id) => sonuc switch
    {
        -1 => Hata("Bu cihaz ID başka bir araçta kayıtlı."),
        -2 => Hata("Bu IMEI başka bir araçta kayıtlı."),
        0 => Results.NotFound(new { error = "Araç bulunamadı." }),
        _ => Results.Ok(new { id, mesaj }),
    };

    private static string Kirp(string? s, int uz) { var t = (s ?? "").Trim(); return t.Length > uz ? t[..uz] : t; }

    private static DateTime? Tarih(string? s) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    // 2020-01-01 ve öncesi eski formun "boş" varsayılanı.
    private static string? Gun(object? v) => v is DateTime d && d > new DateTime(2020, 1, 1) ? d.ToString("yyyy-MM-dd") : null;

    private static long Sayi(object? v) => v is null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
    private static string Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString() ?? "-";
    private static IResult Hata(string m) => Results.BadRequest(new { error = m });

    /// <summary>Yalnız yönetici hesap (USERLEVEL 'a'); kod verilirse ADMINRIGHTS'ta olmalı.</summary>
    internal static async Task<IResult> Yetkili(HttpContext h, OturumServisi o, CancellationToken ct, string? kod, Func<OturumKullanici, Task<IResult>> is_)
    {
        var k = await o.KullaniciAlAsync(h.User, ct);
        if (k is null) return Results.Unauthorized();
        if (k.Seviye != "a" || (kod is not null && !k.YoneticiYetkileri.Contains(kod)))
            return Results.Json(new { error = "Bu işlem için yönetici yetkiniz yok." }, statusCode: StatusCodes.Status403Forbidden);
        return await is_(k);
    }
}
