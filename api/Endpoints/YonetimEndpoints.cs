using System.Globalization;
using Karmobil.Api.Auth;
using Karmobil.Api.Data;
using Karmobil.Api.Raporlar;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Araçlar menüsü: araç yönetimi (eski data/_getClientDetail.asp + _prcClients.asp) ve grup/filo yönetimi
/// (_getFleets.asp + _prcFleets.asp), araç listesi ve arızalı/montajsız araçlar.
///
/// Araç kaydında yalnız eski formun düzenlediği alanlara yazılır. CIHAZID, GSM, CIHAZTIPI, IMEI gibi
/// gateway'in kullandığı alanlar eski formda da salt okunurdu; burada hiç yazılmaz.
/// Yazma yetkisi: araç için users.YA (AracYonetimi), grup için YG (GrupYonetimi); araç userclients ile sahiplenilmiş olmalı.
/// Eski sitedeki açıklar kapatıldı: grup güncelleme sahibi denetlemiyordu, gruba başka kullanıcının aracı eklenebiliyordu.
/// </summary>
public static class YonetimEndpoints
{
    // Telefonla takip (CIHAZTIPI = 'GSM') eski araç yönetimi listesinde yoktu.
    private const string YonetimAraclari = """
        SELECT c.ID, c.CIHAZID, c.PLAKA, c.CIHAZTIPI, c.ICON
        FROM clients c JOIN userclients u ON u.CLIENTID = c.ID AND u.USERID = @kullaniciId
        WHERE c.STATUS = 1 AND COALESCE(c.CIHAZTIPI, '') <> 'GSM'
        ORDER BY c.PLAKA
        """;

    private const string AracKaydi = """
        SELECT c.ID, c.CIHAZID, c.GSM, c.CIHAZTIPI, c.PLAKA, c.ARACSAHIBI, c.ARACCINSI, c.ARACMARKASI, c.ARACTIPI, c.SOFOR, c.EHLIYETNO,
               c.ICON, c.MTARIH1, c.MTARIH2, c.STARIH1, c.STARIH2, c.KTARIH1, c.KTARIH2, c.ETARIH1, c.ETARIH2,
               kadranKm(c.CIHAZID) AS KADRAN_KM, c.KADRAN_KMTARIH, c.MOTOR_KM, c.LASTIK_KM, c.SKMESAFE,
               u.MCHECK, u.SCHECK, u.KCHECK, u.ECHECK, u.MOTOR AS MOTORCHECK, u.LASTIK AS LASTIKCHECK
        FROM clients c
        JOIN userclients uc ON uc.CLIENTID = c.ID AND uc.USERID = @kullaniciId
        LEFT JOIN uyarilar u ON u.CIHAZID = c.CIHAZID AND u.USERID = @kullaniciId
        WHERE c.STATUS = 1 AND c.ID = @id
        """;

    // _prcClients.asp "clsave" ile aynı: araç alanları, uyarı seçimleri (uyarilar) ve kadran başlangıcı (kadran), tek işlemde.
    // Boş tarih mevcut değeri korur (eski sitede tüm kayıtlarda tarih dolu). Motor/lastik "kaç km sonra" verilirse
    // hedef = şimdiki toplam mesafe (SKMESAFE, metre) + km * 1000.
    private const string AracSahipCihaz = """
        SELECT c.CIHAZID FROM clients c JOIN userclients u ON u.CLIENTID = c.ID AND u.USERID = @kullaniciId WHERE c.ID = @id AND c.STATUS = 1
        """;

    private const string AracGuncelle = """
        UPDATE clients SET
            PLAKA = @plaka,
            -- Okurken "-" boş gösterilir; boş bırakılan alan önceden "-" ise öyle kalır (eski veriyle aynı).
            ARACSAHIBI = CASE WHEN @aracSahibi = '' AND ARACSAHIBI = '-' THEN '-' ELSE @aracSahibi END, ARACCINSI = CASE WHEN @aracCinsi = '' AND ARACCINSI = '-' THEN '-' ELSE @aracCinsi END,
            ARACMARKASI = CASE WHEN @aracMarkasi = '' AND ARACMARKASI = '-' THEN '-' ELSE @aracMarkasi END, ARACTIPI = CASE WHEN @aracTipi = '' AND ARACTIPI = '-' THEN '-' ELSE @aracTipi END,
            SOFOR = CASE WHEN @surucu = '' AND SOFOR = '-' THEN '-' ELSE @surucu END, EHLIYETNO = CASE WHEN @aciklama = '' AND EHLIYETNO = '-' THEN '-' ELSE @aciklama END,
            ICON = @ikon,
            MTARIH1 = COALESCE(@m1, MTARIH1), MTARIH2 = COALESCE(@m2, MTARIH2),
            STARIH1 = COALESCE(@s1, STARIH1), STARIH2 = COALESCE(@s2, STARIH2),
            KTARIH1 = COALESCE(@k1, KTARIH1), KTARIH2 = COALESCE(@k2, KTARIH2),
            ETARIH1 = COALESCE(@e1, ETARIH1), ETARIH2 = COALESCE(@e2, ETARIH2),
            KADRAN_KM = @kadranKm, KADRAN_KMTARIH = GETDATE(),
            MOTOR_KM = CASE WHEN @motorKm::float8 IS NULL THEN MOTOR_KM ELSE SKMESAFE + @motorKm * 1000 END,
            LASTIK_KM = CASE WHEN @lastikKm::float8 IS NULL THEN LASTIK_KM ELSE SKMESAFE + @lastikKm * 1000 END
        WHERE ID = @id;

        DELETE FROM uyarilar WHERE USERID = @kullaniciId AND CIHAZID = @cihazId;
        INSERT INTO uyarilar (USERID, CIHAZID, MCHECK, SCHECK, KCHECK, ECHECK, MOTOR, LASTIK)
        VALUES (@kullaniciId, @cihazId, @uM, @uS, @uK, @uE, @uMotor, @uLastik);
        """;

    // Kadran başlangıcı: aracın şimdiki sayacı (MSSQL float → bigint atamasındaki gibi kesilir).
    private const string KadranGuncelle = """
        UPDATE kadran SET MESAFE = (SELECT trunc(SKMESAFE) FROM clients WHERE CIHAZID = @cihazId LIMIT 1) WHERE CIHAZID = @cihazId
        """;
    private const string KadranEkle = """
        INSERT INTO kadran (CIHAZID, MESAFE) SELECT CIHAZID, trunc(SKMESAFE) FROM clients WHERE CIHAZID = @cihazId LIMIT 1
        """;

    private const string Ikonlar = "SELECT ICONNO, ICONNAME FROM icons ORDER BY ICONNO";

    // ---- Gruplar (filolar) ----
    private const string GrupListesi = """
        SELECT g.ID, g.GROUPNAME, g.PARENTID,
               (SELECT string_agg(m.CLIENTID::text, ',') FROM groupmembers m WHERE m.GROUPID = g.ID) AS UYELER
        FROM groups g WHERE g.USERID = @kullaniciId ORDER BY g.GROUPNAME
        """;

    // Grup kaydı (tek işlemde, GrupYaz): @uyeler virgülle ayrılmış araç kimlikleri (yalnız rakam, C# tarafında int'ten üretilir).
    // Üyeler: yalnız kullanıcının erişebildiği araçlar (userclients ∪ usermobiles) eklenir; üst grup kullanıcının kendi grubu olmalı.
    private const string UstGrupSahibi = "SELECT 1 FROM groups WHERE ID = @ustId AND USERID = @kullaniciId";
    private const string GrupAdiVar = """
        SELECT 1 FROM groups WHERE USERID = @kullaniciId AND GROUPNAME = @ad AND (@id::int IS NULL OR ID <> @id::int)
        """;
    private const string GrupEkle = """
        INSERT INTO groups (GROUPNAME, USERID, PARENTID) VALUES (@ad, @kullaniciId, COALESCE(@ustId, 0)) RETURNING ID
        """;
    private const string GrupGuncelle = """
        UPDATE groups SET GROUPNAME = @ad, PARENTID = COALESCE(@ustId, 0) WHERE ID = @id AND USERID = @kullaniciId
        """;
    private const string GrupUyeleriYaz = """
        DELETE FROM groupmembers WHERE GROUPID = @id;
        INSERT INTO groupmembers (GROUPID, CLIENTID)
        SELECT DISTINCT @id::int, v.CLIENTID
        FROM unnest(string_to_array(NULLIF(@uyeler::text, ''), ',')::int[]) AS v(CLIENTID)
        WHERE v.CLIENTID IN (SELECT CLIENTID FROM userclients WHERE USERID = @kullaniciId UNION SELECT CLIENTID FROM usermobiles WHERE USERID = @kullaniciId);
        """;

    private const string GrupSil = """
        DELETE FROM groupmembers WHERE GROUPID IN (SELECT ID FROM groups WHERE ID = @id AND USERID = @kullaniciId);
        DELETE FROM groups WHERE ID = @id AND USERID = @kullaniciId;
        """;

    // ---- Listeler (salt okuma) ----
    // Arızalı/montajsız: eski _getClientsPasifArizaAraclar.asp (AktifMi(KONTROLTARIH) = 0).
    private const string ArizaliAraclar = """
        SELECT c.ID, c.CIHAZID, c.PLAKA, c.KONTROLTARIH, c.EHLIYETNO, c.CIHAZTIPI, c.ILKSINYALTARIH
        FROM clients c JOIN userclients u ON u.CLIENTID = c.ID AND u.USERID = @kullaniciId
        WHERE c.STATUS = 1 AND AktifMi(c.KONTROLTARIH) = 0
        ORDER BY c.PLAKA
        """;

    // Cihaz sağlığı: son 7 günün konumlarından arıza belirtileri (konumlar CIHAZID+TARIH kümelenmiş indeksli, araç başına aralık okunur).
    // Rapor kodları: E1 = ana enerji kesildi (raportanim "ENERJI ALARMI"), E0 = enerji geldi, F0 = sahte cihaz takıldı.
    private const string CihazSagligi = """
        SELECT c.ID, c.CIHAZID, c.PLAKA, c.KONTROLTARIH, AktifMi(c.KONTROLTARIH) AS AKTIF,
               CASE WHEN EXISTS (SELECT 1 FROM kadran kd WHERE kd.CIHAZID = c.CIHAZID) THEN 1 ELSE 0 END AS KADRANVAR,
               s.ADET, s.HAREKETLI, s.KONTAKACIK, s.MESAFEDEGISTI, s.KESINTI, s.SAHTE, e.RAPORKODU AS SONENERJI, e.TARIH AS SONENERJITARIH
        FROM clients c
        JOIN userclients u ON u.CLIENTID = c.ID AND u.USERID = @kullaniciId
        LEFT JOIN LATERAL (
            SELECT COUNT(*) AS ADET,
                   SUM(CASE WHEN k.HIZ >= 20 THEN 1 ELSE 0 END) AS HAREKETLI,
                   SUM(CASE WHEN k.KONTAK = 1 THEN 1 ELSE 0 END) AS KONTAKACIK,
                   CASE WHEN MAX(CASE WHEN k.HIZ >= 20 THEN k.MESAFE END) > MIN(CASE WHEN k.HIZ >= 20 THEN k.MESAFE END) THEN 1 ELSE 0 END AS MESAFEDEGISTI,
                   SUM(CASE WHEN k.RAPORKODU = 'E1' THEN 1 ELSE 0 END) AS KESINTI,
                   SUM(CASE WHEN k.RAPORKODU = 'F0' THEN 1 ELSE 0 END) AS SAHTE
            FROM konumlar k WHERE k.CIHAZID = c.CIHAZID AND k.TARIH >= getdate() - interval '7 days') s ON true
        LEFT JOIN LATERAL (
            SELECT k.RAPORKODU, k.TARIH FROM konumlar k
            WHERE k.CIHAZID = c.CIHAZID AND k.TARIH >= getdate() - interval '30 days' AND k.RAPORKODU IN ('E0', 'E1')
            ORDER BY k.TARIH DESC LIMIT 1) e ON true
        WHERE c.STATUS = 1
        ORDER BY c.PLAKA
        """;

    // Aktif bildirimler: eski _getAlarmTable.asp (cihazalarm NUM1 > 0). Bölge alarmında (BA) NUM1 1 giriş, 2 çıkış, 3 ikisi; NUM2 bölge kimliği.
    private const string AktifBildirimler = """
        SELECT a.ID, c.PLAKA, a.KOMUT, a.NUM1, a.STR1, a.STR2, r.RAPORADI, b.REGION_NAME
        FROM cihazalarm a
        JOIN clients c ON c.CIHAZID = a.CIHAZID AND c.STATUS = 1
        JOIN userclients u ON u.CLIENTID = c.ID AND u.USERID = @kullaniciId
        LEFT JOIN raportanim r ON r.RAPORKODU = a.KOMUT
        LEFT JOIN regions b ON a.KOMUT = 'BA' AND b.ID = a.NUM2
        WHERE a.NUM1 > 0
        ORDER BY c.PLAKA, r.RAPORADI
        """;

    // Mevcut program tablosu: eski _getClientsProgramTable.asp. Her komut için cihazkomut'taki son kayıt;
    // kayıt yoksa "varsayılan", NUM1 0 kapalı, 1 açık (değer PZ/PM/PH için NUM2, PD için NUM4).
    private const string ProgramTablosu = """
        SELECT c.ID, c.PLAKA, c.CONNTYPE,
               pz.NUM1 AS PZ1, pz.NUM2 AS PZ, pd.NUM1 AS PD1, pd.NUM4 AS PD, pm.NUM1 AS PM1, pm.NUM2 AS PM, ph.NUM1 AS PH1, ph.NUM2 AS PH
        FROM clients c
        JOIN userclients u ON u.CLIENTID = c.ID AND u.USERID = @kullaniciId
        LEFT JOIN LATERAL (SELECT NUM1, NUM2 FROM cihazkomut WHERE CIHAZID = c.CIHAZID AND KOMUT = 'PZ' LIMIT 1) pz ON true
        LEFT JOIN LATERAL (SELECT NUM1, NUM4 FROM cihazkomut WHERE CIHAZID = c.CIHAZID AND KOMUT = 'PD' LIMIT 1) pd ON true
        LEFT JOIN LATERAL (SELECT NUM1, NUM2 FROM cihazkomut WHERE CIHAZID = c.CIHAZID AND KOMUT = 'PM' LIMIT 1) pm ON true
        LEFT JOIN LATERAL (SELECT NUM1, NUM2 FROM cihazkomut WHERE CIHAZID = c.CIHAZID AND KOMUT = 'PH' LIMIT 1) ph ON true
        WHERE c.STATUS = 1
        ORDER BY c.PLAKA
        """;

    // Motor blokesi aktif araçlar: eski _getClientsBlokeliAraclar.asp (clients.MOTOR = 1).
    private const string BlokeliAraclar = """
        SELECT c.ID, c.CIHAZID, c.GSM, c.PLAKA
        FROM clients c JOIN userclients u ON u.CLIENTID = c.ID AND u.USERID = @kullaniciId
        WHERE c.STATUS = 1 AND c.MOTOR = 1
        ORDER BY c.PLAKA
        """;

    public sealed record AracIstegi(
        string? Plaka, string? AracSahibi, string? AracCinsi, string? AracMarkasi, string? AracTipi, string? Surucu, string? Aciklama,
        int Ikon, DateTime? Muayene1, DateTime? Muayene2, DateTime? Sigorta1, DateTime? Sigorta2, DateTime? Kasko1, DateTime? Kasko2,
        DateTime? Egzoz1, DateTime? Egzoz2, bool MuayeneUyari, bool SigortaUyari, bool KaskoUyari, bool EgzozUyari,
        long KadranKm, double? MotorKm, bool MotorUyari, double? LastikKm, bool LastikUyari);

    public sealed record GrupIstegi(string? Ad, int? UstId, int[]? Araclar);

    public static void MapYonetim(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/yonetim").WithTags("Yönetim").RequireAuthorization();

        // ---- Salt okunur listeler (Ayarlar menüsü) ----
        g.MapGet("/aktif-bildirimler", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
            Results.Ok((await db.SorguAsync(AktifBildirimler, P(k), ct)).Select(s =>
            {
                var komut = Metin(s["KOMUT"]);
                var num1 = Ondalik(s["NUM1"]);
                var durum = komut != "BA" ? "" : (num1 switch { 1 => "Giriş: ", 2 => "Çıkış: ", 3 => "Giriş ve çıkış: ", _ => "" }) + (Metin(s["REGION_NAME"]) ?? "");
                return new
                {
                    id = Convert.ToInt32(s["ID"]),
                    plaka = Metin(s["PLAKA"]),
                    alarm = Metin(s["RAPORADI"]) ?? komut,
                    durum,
                    // Eski görünüm: STR1/STR2 saat (ör. "8" → "08:00").
                    saatAraligi = $"{Saat(s["STR1"])} - {Saat(s["STR2"])}",
                };
            }))));

        g.MapGet("/program-tablosu", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            if (!k.CihazProgramlama) return Yasak();
            static string Durum(object? acik, object? deger) => Ondalik(acik) switch
            {
                null or -1 => "Varsayılan",
                0 => "Kapalı",
                1 => Ondalik(deger)?.ToString(CultureInfo.InvariantCulture) ?? "",
                _ => "Programlanmamış",
            };
            return Results.Ok((await db.SorguAsync(ProgramTablosu, P(k), ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                plaka = Metin(s["PLAKA"]),
                hareketliSn = Durum(s["PZ1"], s["PZ"]),
                dururkenSn = Durum(s["PD1"], s["PD"]),
                mesafeKm = Durum(s["PM1"], s["PM"]),
                hizLimiti = Durum(s["PH1"], s["PH"]),
                baglanti = Metin(s["CONNTYPE"]),
            }));
        }));

        g.MapGet("/blokeli-araclar", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            if (!k.CihazProgramlama) return Yasak();
            return Results.Ok((await db.SorguAsync(BlokeliAraclar, P(k), ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]), cihazId = Metin(s["CIHAZID"]), gsm = Metin(s["GSM"]), plaka = Metin(s["PLAKA"]),
            }));
        }));

        g.MapGet("/arac-ikonlari", async (SqlDb db, CancellationToken ct) =>
            Results.Ok((await db.SorguAsync(Ikonlar, null, ct)).Select(s => new { no = Convert.ToInt32(s["ICONNO"]), ad = RaporYardimci.Metin(s["ICONNAME"]) })));

        // ---- Araç yönetimi ----
        g.MapGet("/araclar", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            if (!k.AracYonetimi) return Yasak();
            return Results.Ok((await db.SorguAsync(YonetimAraclari, P(k), ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                cihazId = Metin(s["CIHAZID"]),
                plaka = Metin(s["PLAKA"]),
                cihazTipi = Metin(s["CIHAZTIPI"]),
                ikon = s["ICON"] is null ? 1 : Convert.ToInt32(s["ICON"]),
            }));
        }));

        g.MapGet("/araclar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            if (!k.AracYonetimi) return Yasak();
            var p = P(k); p["id"] = id;
            var s = await db.TekSatirAsync(AracKaydi, p, ct);
            if (s is null) return Results.NotFound(new { error = "Araç bulunamadı." });
            var mesafe = Ondalik(s["SKMESAFE"]) ?? 0;
            // Eski _getClientDetail.asp: kalan km = (hedef - şimdiki) / 1000; hedef 0 ise boş.
            double? Kalan(object? hedef) => Ondalik(hedef) is { } h && h > 0 ? Math.Round((h - mesafe) / 1000) : null;
            return Results.Ok(new
            {
                id = Convert.ToInt32(s["ID"]),
                cihazId = Metin(s["CIHAZID"]),
                gsm = Metin(s["GSM"]),
                cihazTipi = Metin(s["CIHAZTIPI"]),
                plaka = Metin(s["PLAKA"]),
                aracSahibi = Metin(s["ARACSAHIBI"]),
                aracCinsi = Metin(s["ARACCINSI"]),
                aracMarkasi = Metin(s["ARACMARKASI"]),
                aracTipi = Metin(s["ARACTIPI"]),
                surucu = Metin(s["SOFOR"]),
                aciklama = Metin(s["EHLIYETNO"]),
                ikon = s["ICON"] is null ? 1 : Convert.ToInt32(s["ICON"]),
                muayene1 = Gun(s["MTARIH1"]), muayene2 = Gun(s["MTARIH2"]),
                sigorta1 = Gun(s["STARIH1"]), sigorta2 = Gun(s["STARIH2"]),
                kasko1 = Gun(s["KTARIH1"]), kasko2 = Gun(s["KTARIH2"]),
                egzoz1 = Gun(s["ETARIH1"]), egzoz2 = Gun(s["ETARIH2"]),
                muayeneUyari = Isaret(s["MCHECK"]), sigortaUyari = Isaret(s["SCHECK"]),
                kaskoUyari = Isaret(s["KCHECK"]), egzozUyari = Isaret(s["ECHECK"]),
                kadranKm = s["KADRAN_KM"] is null ? 0L : Convert.ToInt64(s["KADRAN_KM"]),
                kadranTarihi = s["KADRAN_KMTARIH"] as DateTime?,
                motorKm = Kalan(s["MOTOR_KM"]), motorUyari = Isaret(s["MOTORCHECK"]),
                lastikKm = Kalan(s["LASTIK_KM"]), lastikUyari = Isaret(s["LASTIKCHECK"]),
            });
        }));

        g.MapPut("/araclar/{id:int}", (int id, AracIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            if (!k.AracYonetimi) return Yasak();
            if (string.IsNullOrWhiteSpace(i.Plaka)) return Hata("Plaka giriniz.");
            if (i.KadranKm is < 0 or > 10_000_000) return Hata("Geçersiz kadran km.");
            if (i.MotorKm is < 0 or > 1_000_000 || i.LastikKm is < 0 or > 1_000_000) return Hata("Geçersiz bakım km.");
            var p = P(k);
            p["id"] = id;
            p["plaka"] = Kes(i.Plaka, 150);
            p["aracSahibi"] = Kes(i.AracSahibi, 150);
            p["aracCinsi"] = Kes(i.AracCinsi, 64);
            p["aracMarkasi"] = Kes(i.AracMarkasi, 64);
            p["aracTipi"] = Kes(i.AracTipi, 64);
            p["surucu"] = Kes(i.Surucu, 150);
            p["aciklama"] = Kes(i.Aciklama, 150);
            p["ikon"] = i.Ikon is >= 1 and <= 99 ? i.Ikon : 1;
            p["m1"] = i.Muayene1; p["m2"] = i.Muayene2; p["s1"] = i.Sigorta1; p["s2"] = i.Sigorta2;
            p["k1"] = i.Kasko1; p["k2"] = i.Kasko2; p["e1"] = i.Egzoz1; p["e2"] = i.Egzoz2;
            p["kadranKm"] = i.KadranKm;
            p["motorKm"] = i.MotorKm; p["lastikKm"] = i.LastikKm;
            p["uM"] = B(i.MuayeneUyari); p["uS"] = B(i.SigortaUyari); p["uK"] = B(i.KaskoUyari); p["uE"] = B(i.EgzozUyari);
            p["uMotor"] = B(i.MotorUyari); p["uLastik"] = B(i.LastikUyari);
            var sonuc = await db.IslemAsync(async t =>
            {
                if (await t.TekDegerAsync<string>(AracSahipCihaz, p) is not { } cihazId) return 0;
                p["cihazId"] = cihazId;
                await t.CalistirAsync(AracGuncelle, p);
                if (await t.CalistirAsync(KadranGuncelle, p) == 0) await t.CalistirAsync(KadranEkle, p);
                return 1;
            }, ct);
            return sonuc == 1 ? Results.Ok(new { mesaj = "Araç bilgileri güncellendi." }) : Results.NotFound(new { error = "Araç bulunamadı ya da size ait değil." });
        }));

        // ---- Grup (filo) yönetimi ----
        g.MapGet("/gruplar", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            if (!k.GrupYonetimi) return Yasak();
            return Results.Ok((await db.SorguAsync(GrupListesi, P(k), ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                ad = Metin(s["GROUPNAME"]) ?? "",
                ustId = s["PARENTID"] is null || Convert.ToInt64(s["PARENTID"]) == 0 ? (int?)null : Convert.ToInt32(s["PARENTID"]),
                araclar = (s["UYELER"] as string ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray(),
            }));
        }));

        g.MapPost("/gruplar", (GrupIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) =>
            Kullanici(h, o, ct, k => GrupYaz(null, i, k, db, ct)));
        g.MapPut("/gruplar/{id:int}", (int id, GrupIstegi i, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) =>
            Kullanici(h, o, ct, k => GrupYaz(id, i, k, db, ct)));

        g.MapDelete("/gruplar/{id:int}", (int id, HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            if (!k.GrupYonetimi) return Yasak();
            var p = P(k); p["id"] = id;
            return await db.CalistirAsync(GrupSil, p, ct) > 0
                ? Results.Ok(new { mesaj = "Filo bilgileri silindi." })
                : Results.NotFound(new { error = "Grup bulunamadı." });
        }));

        // ---- Arızalı / montajsız araçlar ----
        g.MapGet("/cihaz-sagligi", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
        {
            var satirlar = await db.SorguAsync(CihazSagligi, P(k), ct);
            var araclar = satirlar.Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                cihazId = Metin(s["CIHAZID"]),
                plaka = Metin(s["PLAKA"]),
                sonSinyal = s["KONTROLTARIH"] as DateTime?,
                sorunlar = CihazSorunlari(s),
            }).Where(a => a.sorunlar.Count > 0).ToList();
            return Results.Ok(new { toplamArac = satirlar.Count, araclar });
        }));

        g.MapGet("/arizali-araclar", (HttpContext h, OturumServisi o, SqlDb db, CancellationToken ct) => Kullanici(h, o, ct, async k =>
            Results.Ok((await db.SorguAsync(ArizaliAraclar, P(k), ct)).Select(s => new
            {
                id = Convert.ToInt32(s["ID"]),
                cihazId = Metin(s["CIHAZID"]),
                plaka = Metin(s["PLAKA"]),
                sonSinyal = s["KONTROLTARIH"] as DateTime?,
                ilkSinyal = s["ILKSINYALTARIH"] as DateTime?,
                cihazTipi = Metin(s["CIHAZTIPI"]),
                aciklama = Metin(s["EHLIYETNO"]),
            }))));
    }

    public sealed record CihazSorunu(string Kod, string Seviye, string Baslik, string Ayrinti);

    // Eşikler: hareketli = 20 km/s ve üstü konum; kontak/km denetimi için 7 günde en az 10 hareketli konum aranır.
    private static List<CihazSorunu> CihazSorunlari(IReadOnlyDictionary<string, object?> s)
    {
        int Sayi(string k) => s[k] is null ? 0 : Convert.ToInt32(s[k]);
        string Tarih(object? v) => v is DateTime t ? t.ToString("dd.MM.yyyy HH:mm") : "-";
        var aktif = Sayi("AKTIF") == 1;
        var enerjiKesik = (s["SONENERJI"] as string)?.Trim() == "E1";
        var hareketli = Sayi("HAREKETLI");
        var l = new List<CihazSorunu>();

        if (enerjiKesik && !aktif)
            l.Add(new("sokme", "kritik", "Enerji kesildi, sinyal yok - cihaz sökülmüş olabilir",
                $"Enerji kesilme: {Tarih(s["SONENERJITARIH"])}, son sinyal: {Tarih(s["KONTROLTARIH"])}"));
        else if (enerjiKesik)
            l.Add(new("enerji", "kritik", "Ana enerji kesik", $"Enerji kesilme: {Tarih(s["SONENERJITARIH"])}"));
        // Son 30 günde kesilen sinyal yeni bir olaydır (sökülmüş olabilir); daha eskisi zaten arızalı/montajsız listesinde.
        else if (!aktif && s["KONTROLTARIH"] is DateTime son && son > DateTime.Now.AddDays(-30))
            l.Add(new("sinyal", "uyari", "Sinyal kesildi", $"Son sinyal: {Tarih(son)}"));
        else if (!aktif)
            l.Add(new("sinyal", "bilgi", "Uzun süredir sinyal yok (arızalı / montajsız)", s["KONTROLTARIH"] is null ? "Hiç sinyal gelmedi" : $"Son sinyal: {Tarih(s["KONTROLTARIH"])}"));

        if (Sayi("SAHTE") > 0)
            l.Add(new("sahte", "kritik", "Sahte cihaz takıldı alarmı", $"Son 7 günde {Sayi("SAHTE")} kez"));
        if (Sayi("KESINTI") >= 3)
            l.Add(new("kesinti", "uyari", "Enerji sık kesiliyor - gevşek bağlantı olabilir", $"Son 7 günde {Sayi("KESINTI")} kesinti"));
        if (hareketli >= 10 && Sayi("KONTAKACIK") == 0)
            l.Add(new("kontak", "uyari", "Kontak sinyali gelmiyor",
                $"Araç hareket ettiği hâlde ({hareketli} hareketli konum, 7 gün) kontak hep kapalı görünüyor; km sayılmayabilir"));
        if (hareketli >= 10 && Sayi("MESAFEDEGISTI") == 0)
            l.Add(new("km", "uyari", "Km sayacı ilerlemiyor", $"Araç hareket ettiği hâlde ({hareketli} hareketli konum, 7 gün) cihazın mesafe değeri değişmiyor"));
        if (Sayi("KADRANVAR") == 0)
            l.Add(new("kadran", "bilgi", "Kadran km girilmemiş", "Araç Yönetimi'nden göstergedeki km girilmeli"));
        return l;
    }

    private static async Task<IResult> GrupYaz(int? id, GrupIstegi i, OturumKullanici k, SqlDb db, CancellationToken ct)
    {
        if (!k.GrupYonetimi) return Yasak();
        if (string.IsNullOrWhiteSpace(i.Ad)) return Hata("Grup adı giriniz.");
        if (i.Ad.Trim().Length > 64) return Hata("Grup adı en fazla 64 karakter olabilir.");
        if (id is not null && i.UstId == id) return Hata("Grup kendi alt grubu olamaz.");
        var p = P(k);
        p["id"] = id;
        p["ad"] = i.Ad.Trim();
        p["ustId"] = i.UstId;
        p["uyeler"] = string.Join(',', (i.Araclar ?? []).Distinct());
        var sonuc = await db.IslemAsync(async t =>
        {
            if (i.UstId is not null && await t.TekDegerAsync<int?>(UstGrupSahibi, p) is null) p["ustId"] = null;
            if (await t.TekDegerAsync<int?>(GrupAdiVar, p) is not null) { t.GeriAl(); return -1; }
            if (id is null) p["id"] = await t.TekDegerAsync<int>(GrupEkle, p);
            else if (await t.CalistirAsync(GrupGuncelle, p) == 0) { t.GeriAl(); return 0; }
            await t.CalistirAsync(GrupUyeleriYaz, p);
            return Convert.ToInt32(p["id"], CultureInfo.InvariantCulture);
        }, ct);
        return sonuc switch
        {
            -1 => Hata("Bu grup adı mevcut, lütfen başka bir ad giriniz."),
            0 => Results.NotFound(new { error = "Grup bulunamadı." }),
            _ => Results.Ok(new { id = sonuc, mesaj = id is null ? "Yeni filo bilgileri kaydedildi." : "Filo bilgileri güncellendi." }),
        };
    }

    // ---- Yardımcılar ----
    private static async Task<IResult> Kullanici(HttpContext h, OturumServisi o, CancellationToken ct, Func<OturumKullanici, Task<IResult>> is_)
    {
        var k = await o.KullaniciAlAsync(h.User, ct);
        return k is null ? Results.Unauthorized() : await is_(k);
    }

    private static Dictionary<string, object?> P(OturumKullanici k) => new() { ["kullaniciId"] = k.Id };
    private static IResult Hata(string m) => Results.BadRequest(new { error = m });
    private static IResult Yasak() => Results.Json(new { error = "Bu işlem için yetkiniz yok." }, statusCode: StatusCodes.Status403Forbidden);
    private static string? Metin(object? v) => RaporYardimci.Metin(v);
    private static double? Ondalik(object? v) => RaporYardimci.Ondalik(v);
    private static string Kes(string? s, int uz) { var t = (s ?? "").Trim(); return t.Length > uz ? t[..uz] : t; }
    private static string B(bool b) => b ? "1" : "0";
    private static bool Isaret(object? v) => (v?.ToString() ?? "").Trim() == "1";
    private static string Saat(object? v) => (v?.ToString() ?? "").Trim() is { Length: > 0 } s && s != "-" ? (s.Contains(':') ? s : s.PadLeft(2, '0') + ":00") : "--:--";
    private static string? Gun(object? v) => v is DateTime d && d.Year > 1900 ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
}
