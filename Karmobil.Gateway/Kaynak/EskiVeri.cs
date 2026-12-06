using System.Data.Common;
using System.Globalization;
using System.Net.Mail;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// Eski sistemin tablolarına (cihazkomut, clients, alarm ayarları, alıcılar) erişim. Gateway:EskiVeri ile seçilir:
///   MsSql (varsayılan; geçişe kadar): ConnectionStrings:Karmobil (requests). Alarm e-postası eskisi gibi dbo.sendAlarm /
///   dbo.sendSMSAlarm ile (Database Mail).
///   Postgres (geçişten sonra): ConnectionStrings:Postgres'teki veritabanının eski şeması (MSSQL'den aktarılan tablolar).
///   sendAlarm / sendSMSAlarm burada: alıcılar aynı süzgeçle bulunur, mailalarmLogs'a yazılır, e-posta doğrudan SMTP ile
///   (Gateway:Smtp; eski Database Mail hesabı 'alarmats' ile aynı varsayılanlar), SMS messageout'a yazılıp kredi düşülür.
/// Sorgular iki veritabanında da çalışacak biçimde; yalnız MSSQL'e özgü kısımlar ({nolock}, NOKTALAR dönüşümü) değişir.
/// </summary>
public sealed class EskiVeri
{
    private readonly string? _mssql;
    private readonly NpgsqlDataSource? _pg;
    private readonly SmtpAyarlari _smtp;
    private readonly ILogger<EskiVeri> _log;

    public EskiVeri(IConfiguration ayar, ILogger<EskiVeri> log)
    {
        _log = log;
        Postgres = string.Equals(ayar["Gateway:EskiVeri"], "Postgres", StringComparison.OrdinalIgnoreCase);
        if (Postgres)
        {
            if (ayar.GetConnectionString("Postgres") is { Length: > 0 } cs)
                _pg = new NpgsqlDataSourceBuilder(new NpgsqlConnectionStringBuilder(cs) { SearchPath = "eski,public", Timezone = "Europe/Istanbul" }.ConnectionString)
                    { Name = "KarmobilGatewayEski" }.Build();
        }
        else _mssql = ayar.GetConnectionString("Karmobil");
        _smtp = ayar.GetSection("Gateway:Smtp").Get<SmtpAyarlari>() ?? new SmtpAyarlari();
    }

    /// <summary>Eski tablolar PostgreSQL'de mi (false: MSSQL).</summary>
    public bool Postgres { get; }
    public bool Tanimli => Postgres ? _pg is not null : !string.IsNullOrWhiteSpace(_mssql);
    public string Kaynak => Postgres ? "PostgreSQL (eski şema)" : "MSSQL";

    private async Task<DbConnection> Ac(CancellationToken ct)
    {
        if (_pg is not null) return await _pg.OpenConnectionAsync(ct);
        var b = new SqlConnection(_mssql);
        await b.OpenAsync(ct);
        return b;
    }

    // MSSQL'de kilit beklememek için NOLOCK (Delphi aynı tablolara yazarken); PostgreSQL'de okuma zaten beklemez.
    private string Sql(string sql) => sql.Replace("{nolock}", Postgres ? "" : " WITH (NOLOCK)");

    private static DbCommand Komut(DbConnection b, string sql, params (string Ad, object? Deger)[] p)
    {
        var cmd = b.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (ad, deger) in p)
        {
            var x = cmd.CreateParameter();
            x.ParameterName = ad;
            x.Value = deger ?? DBNull.Value;
            cmd.Parameters.Add(x);
        }
        return cmd;
    }

    // ---- clients son durum alanları (yalnız Postgres) ----

    // Eskide Delphi (KONTROLTARIH, IPNO, CONNTYPE, SKBATTERY) ve konumlar tetikleyicisi sk_guncelleee (SK*, CURRENTSPEED,
    // LASTSTOP, MAXHIZ, MIN/MAXMESAFE, ILKSINYALTARIH, SOFOR) yazıyordu. Geçişten sonra cihaz_durum'dan aktarılır; yönetici
    // ekranları, raporlar ve eski sorgular bu alanları okur. Konum alanları yalnız konum varsa; mesafe sk_guncelleee gibi
    // km'ye yuvarlanmış metre. SET ifadeleri satırın eski değerlerini görür (LASTSTOP: hız 5'in üstünden 5'e düştüyse).
    private const string ClientsEsitleSql = """
        UPDATE clients c SET
            KONTROLTARIH = d.sinyal,
            IPNO = COALESCE(d.ip, c.IPNO),
            CONNTYPE = COALESCE(d.proto, c.CONNTYPE),
            SKBATTERY = COALESCE(d.aku, c.SKBATTERY),
            SKTARIH = COALESCE(d.kt, c.SKTARIH),
            SKX = COALESCE(d.boylam, c.SKX),
            SKY = COALESCE(d.enlem, c.SKY),
            SKYON = COALESCE(d.yon, c.SKYON),
            CURRENTSPEED = COALESCE(d.hiz, c.CURRENTSPEED),
            KONTAK = COALESCE(d.kontak, c.KONTAK),
            SKMESAFE = COALESCE(d.mesafe, c.SKMESAFE),
            MAXMESAFE = COALESCE(d.mesafe, c.MAXMESAFE),
            MINMESAFE = CASE WHEN COALESCE(c.MINMESAFE, 0) = 0 THEN COALESCE(d.mesafe, c.MINMESAFE) ELSE c.MINMESAFE END,
            SKRAPORKODU = COALESCE(d.kod, c.SKRAPORKODU),
            SKKONUM = COALESCE(d.adres, c.SKKONUM),
            MAXHIZ = GREATEST(c.MAXHIZ, d.hiz),
            LASTSTOP = CASE WHEN d.hiz <= 5 AND c.CURRENTSPEED > 5 THEN d.kt ELSE c.LASTSTOP END,
            ILKSINYALTARIH = CASE WHEN c.ILKSINYALTARIH IS NULL OR c.ILKSINYALTARIH = '2010-01-01' THEN COALESCE(d.kt, c.ILKSINYALTARIH) ELSE c.ILKSINYALTARIH END,
            SOFOR = CASE WHEN d.kontak = 0 THEN '' ELSE c.SOFOR END,
            -- Delphi'nin bıraktığı GPS hatası (mobilde pembe simge) geçerli konum gelince temizlenir: konum satırı yalnız
            -- koordinatlı pakette yazılır; 4+ uydu = düzgün fix. Hata koymak (anten vb.) yeni gateway'de yok.
            GPSHATA = CASE WHEN d.uydu >= 4 THEN '0' ELSE c.GPSHATA END
        FROM (SELECT cihaz_id,
                     son_sinyal AT TIME ZONE 'Europe/Istanbul' AS sinyal,
                     host(ip) AS ip, trim(proto) AS proto,
                     CASE WHEN split_part(aku, '|', 1) ~ '^[0-9]{1,3}$' THEN split_part(aku, '|', 1)::int END AS aku,
                     konum_tarih AT TIME ZONE 'Europe/Istanbul' AS kt,
                     enlem, boylam, yon, hiz, kontak::int AS kontak, round(km) * 1000 AS mesafe, son_kod AS kod, adres, uydu
              FROM cihaz_durum) d
        WHERE c.CIHAZID = d.cihaz_id AND c.KONTROLTARIH IS DISTINCT FROM d.sinyal
        """;

    /// <summary>cihaz_durum'daki son durumu eski clients satırlarına yazar; güncellenen satır sayısı. MSSQL modunda 0 (Delphi yazıyor).</summary>
    public async Task<int> ClientsEsitle(CancellationToken ct)
    {
        if (_pg is null) return 0;
        await using var b = await _pg.OpenConnectionAsync(ct);
        await using var k = Komut(b, ClientsEsitleSql);
        return await k.ExecuteNonQueryAsync(ct);
    }

    // ---- Komut kuyruğu ----

    private const string BekleyenlerSql = """
        SELECT ID, LTRIM(RTRIM(CIHAZID)) AS CIHAZID, LTRIM(RTRIM(KOMUT)) AS KOMUT, NUM1, NUM2, NUM3, NUM4
        FROM cihazkomut{nolock}
        WHERE STATUS = 0
        """;

    /// <summary>Gönderilmeyi bekleyen komutlar (STATUS = 0), yalnız verilen cihazlarınki.</summary>
    public async Task<List<(long Id, string Cihaz, string Komut, double[] Num)>> BekleyenKomutlar(IReadOnlySet<string> cihazlar, CancellationToken ct)
    {
        var satirlar = new List<(long, string, string, double[])>();
        await using var b = await Ac(ct);
        await using var k = Komut(b, Sql(BekleyenlerSql));
        await using var r = await k.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            if (r["CIHAZID"] is string c && cihazlar.Contains(c))
                satirlar.Add((Convert.ToInt64(r["ID"]), c, r["KOMUT"] as string ?? "",
                    [Sayi(r["NUM1"]), Sayi(r["NUM2"]), Sayi(r["NUM3"]), Sayi(r["NUM4"])]));
        return satirlar;
    }

    /// <summary>Delphi gibi STATUS = 1 (TARIH değişmez). PostgreSQL'de cihazkomut_loging tetikleyicisi geçmişe işler.</summary>
    public async Task KomutGonderildi(long id, CancellationToken ct)
    {
        await using var b = await Ac(ct);
        await using var k = Komut(b, "UPDATE cihazkomut SET STATUS = 1 WHERE ID = @id AND STATUS = 0", ("@id", id));
        await k.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Aboneliği açık (STATUS = 1) araçların cihaz kimlikleri.</summary>
    public async Task<HashSet<string>> AktifAraclar(CancellationToken ct)
    {
        var aktif = new HashSet<string>();
        await using var b = await Ac(ct);
        await using var k = Komut(b, Sql("SELECT LTRIM(RTRIM(CIHAZID)) AS CIHAZID FROM clients{nolock} WHERE STATUS = 1"));
        await using var r = await k.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) if (r["CIHAZID"] is string c) aktif.Add(c);
        return aktif;
    }

    // ---- Alarm ayarları ----

    // Eski checkAlarmsMain'in okuduğu ayarlar; bölge alarmı eskisi gibi ROTABOLGETYPE '-' olmayan araçlarda.
    // MSSQL'de NOKTALAR ntext (UNION'da kullanılamaz), nvarchar(max)'a çevrilir.
    private const string AyarSql = """
        SELECT c.CIHAZID, c.PLAKA, a.KOMUT, a.NUM1, a.NUM2, a.NUM3, a.NUM4, a.STR1, a.STR2, r.REGION_NAME, {noktalar} AS NOKTALAR
        FROM cihazalarm a{nolock}
        JOIN clients c{nolock} ON c.CIHAZID = a.CIHAZID AND c.STATUS = 1
        LEFT JOIN regions r{nolock} ON a.KOMUT = 'BA' AND a.NUM4 = 0 AND r.ID = a.NUM2
        WHERE a.NUM1 > 0 AND (a.KOMUT IN ('XH', 'XD', 'XE') OR (a.KOMUT = 'BA' AND c.ROTABOLGETYPE <> '-'))
        UNION ALL
        SELECT c.CIHAZID, c.PLAKA, s.KOMUT, s.NUM1, s.NUM2, NULL, NULL, s.STR1, s.STR2, NULL, NULL
        FROM cihazsensor s{nolock} JOIN clients c{nolock} ON c.CIHAZID = s.CIHAZID AND c.STATUS = 1
        WHERE s.KOMUT = 'XR' AND s.NUM1 = 1
        UNION ALL
        SELECT c.CIHAZID, c.PLAKA, k.KOMUT, k.NUM1, k.NUM2, NULL, NULL, NULL, NULL, NULL, NULL
        FROM cihazkomut k{nolock} JOIN clients c{nolock} ON c.CIHAZID = k.CIHAZID AND c.STATUS = 1
        WHERE k.KOMUT = 'PH' AND k.NUM1 = 1
        """;

    public sealed record AyarSatiri(string Cihaz, string Plaka, string Komut, int Num1, int Num2, long Num3, long Num4,
        string? Str1, string? Str2, string? Bolge, string? Noktalar);

    public async Task<List<AyarSatiri>> AlarmAyarlari(CancellationToken ct)
    {
        var satirlar = new List<AyarSatiri>();
        await using var b = await Ac(ct);
        await using var cmd = Komut(b, Sql(AyarSql).Replace("{noktalar}", Postgres ? "r.NOKTALAR" : "CONVERT(nvarchar(max), r.NOKTALAR)"));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            satirlar.Add(new(r.GetString(0).Trim(), r.IsDBNull(1) ? "" : r.GetString(1).Trim(), r.GetString(2).Trim(),
                Tam(r[3]), Tam(r[4]), Uzun(r[5]), Uzun(r[6]),
                r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8),
                r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10)));
        return satirlar;
    }

    // ---- Alarm bildirimi ----

    private const string MsBildirimSql = """
        EXEC dbo.sendAlarm @alarm_cihazid = @cihaz, @alarm_komut = @komut, @alarm_subject = @konu, @alarm_body = @govde;
        DECLARE @sms nvarchar(161) = LEFT(CONCAT(@tarih, ' ', @plaka, ' ', dbo.latinYap(@baslik), ' ', dbo.latinYap(@adres), ' HIZ:', @hiz), 160);
        EXEC dbo.sendSMSAlarm @alarm_cihazid = @cihaz, @alarm_komut = @komut, @alarm_body = @sms;
        """;

    // sendAlarm: aracın bu alarm için kayıtlı e-postalarından, aracı gören kullanıcının e-posta alıcısı olarak tanımlı ve
    // e-posta bildirimi açık (users.EMAIL = 1) olanlar. Eşleşme eski harmanlama gibi büyük/küçük harf duyarsız.
    private const string EpostaAlicilari = """
        SELECT ma.EMAIL FROM mailalarm ma, users u, userclients uc, clients c
        WHERE ma.CIHAZID = @cihaz AND ma.ALARM = @komut AND ma.CIHAZID = c.CIHAZID AND uc.CLIENTID = c.ID AND c.STATUS = 1
          AND uc.USERID = u.ID AND lower(ma.EMAIL) IN (lower(u.EMAIL1), lower(u.EMAIL2), lower(u.EMAIL3))
          AND u.EMAIL = '1' AND length(ma.EMAIL) > 5
        GROUP BY ma.EMAIL
        """;

    private const string EpostaGunlugu = """
        INSERT INTO mailalarmlogs (CIHAZID, ALARMKOMUT, ALARMSUBJECT, ALARMBODY, RECIPIENTS) VALUES (@cihaz, @komut, @konu, @govde, @alici)
        """;

    // sendSMSAlarm: GSM alıcıları (son 10 hane), SMS bildirimi açık ve kredisi olan kullanıcılar; messageout'a yazılır, kredi düşer.
    private const string SmsAlicilari = """
        SELECT ma.GSM FROM smsalarm ma, users u, userclients uc, clients c
        WHERE ma.CIHAZID = @cihaz AND ma.ALARM = @komut AND ma.CIHAZID = c.CIHAZID AND uc.CLIENTID = c.ID AND c.STATUS = 1
          AND uc.USERID = u.ID AND ma.GSM IN (right(u.GSM1, 10), right(u.GSM2, 10), right(u.GSM3, 10))
          AND u.GSM = '1' AND u.SMSKREDI > 0
        GROUP BY ma.GSM
        """;

    private const string SmsYaz = """
        INSERT INTO messageout (receiver, msg, status) VALUES ('+90' || right(@gsm, 10), @mesaj, 'send');
        UPDATE users SET SMSKREDI = SMSKREDI - 1
        WHERE right(GSM1, 10) = right(@gsm, 10) OR right(GSM2, 10) = right(@gsm, 10) OR right(GSM3, 10) = right(@gsm, 10);
        """;

    /// <summary>
    /// Bir alarmın e-posta / SMS bildirimi (eski checkAlarms'ın sendAlarm + sendSMSAlarm çağrısı). Gönderilen e-posta sayısını
    /// döner (MSSQL'de Database Mail kuyruğa aldığı için bilinmez, 0).
    /// </summary>
    public async Task<int> AlarmBildir(string cihaz, string komut, string konu, string govde, string tarih, string plaka, string baslik,
        string adres, int hiz, CancellationToken ct)
    {
        await using var b = await Ac(ct);
        if (!Postgres)
        {
            await using var cmd = Komut(b, MsBildirimSql, ("@cihaz", cihaz), ("@komut", komut), ("@konu", konu), ("@govde", govde),
                ("@tarih", tarih), ("@plaka", plaka), ("@baslik", baslik), ("@adres", adres), ("@hiz", hiz));
            await cmd.ExecuteNonQueryAsync(ct);
            return 0;
        }

        // Eski yordamdaki koşullar: konu ve komut en az 2 karakter.
        var gonderilen = 0;
        if (konu.Length > 1 && komut.Length > 1)
        {
            var alicilar = new List<string>();
            await using (var k = Komut(b, EpostaAlicilari, ("cihaz", cihaz), ("komut", komut)))
            await using (var r = await k.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) alicilar.Add(r.GetString(0).Trim());
            foreach (var alici in alicilar)
            {
                await using (var g = Komut(b, EpostaGunlugu, ("cihaz", cihaz), ("komut", komut), ("konu", konu), ("govde", govde), ("alici", alici)))
                    await g.ExecuteNonQueryAsync(ct);
                try
                {
                    await EpostaGonder(alici, konu, govde, ct);
                    gonderilen++;
                }
                catch (Exception e) when (e is SmtpException or InvalidOperationException or IOException)
                {
                    _log.LogWarning(e, "Alarm e-postası gönderilemedi: {Alici}", alici);
                }
            }
        }

        var sms = $"{tarih} {plaka} {LatinYap(baslik)} {LatinYap(adres)} HIZ:{hiz.ToString(CultureInfo.InvariantCulture)}";
        if (sms.Length > 160) sms = sms[..160];
        var gsmler = new List<string>();
        await using (var k = Komut(b, SmsAlicilari, ("cihaz", cihaz), ("komut", komut)))
        await using (var r = await k.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) gsmler.Add(r.GetString(0));
        foreach (var gsm in gsmler)
        {
            await using var s = Komut(b, SmsYaz, ("gsm", gsm), ("mesaj", sms));
            await s.ExecuteNonQueryAsync(ct);
        }
        return gonderilen;
    }

    private async Task EpostaGonder(string alici, string konu, string govde, CancellationToken ct)
    {
        using var ileti = new MailMessage(new MailAddress(_smtp.Gonderen, _smtp.GonderenAdi), new MailAddress(alici))
        {
            Subject = konu,
            Body = govde,
            IsBodyHtml = true,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8,
        };
        using var istemci = new SmtpClient(_smtp.Sunucu, _smtp.Port) { EnableSsl = _smtp.Ssl, DeliveryMethod = SmtpDeliveryMethod.Network };
        if (!string.IsNullOrEmpty(_smtp.Kullanici)) istemci.Credentials = new System.Net.NetworkCredential(_smtp.Kullanici, _smtp.Sifre);
        else istemci.UseDefaultCredentials = false;
        await istemci.SendMailAsync(ileti, ct);
    }

    /// <summary>Eski dbo.latinYap: Türkçe harfler Latin karşılığına, sonra büyük harf (SMS metni).</summary>
    public static string LatinYap(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append(ch switch
            {
                'ğ' => 'g', 'ü' => 'u', 'ş' => 's', 'ı' => 'i', 'ö' => 'o', 'ç' => 'c',
                'Ğ' => 'G', 'Ü' => 'U', 'Ş' => 'S', 'İ' => 'I', 'Ö' => 'O', 'Ç' => 'C',
                _ => ch,
            });
        return sb.ToString().ToUpperInvariant();
    }

    private static double Sayi(object o) => o is DBNull or null ? 0 : Convert.ToDouble(o, CultureInfo.InvariantCulture);
    private static int Tam(object o) => o is DBNull ? 0 : Convert.ToInt32(o, CultureInfo.InvariantCulture);
    private static long Uzun(object o) => o is DBNull ? 0 : Convert.ToInt64(o, CultureInfo.InvariantCulture);
}

/// <summary>Alarm e-postası SMTP ayarları (Gateway:Smtp). Varsayılanlar eski Database Mail hesabı 'alarmats'.</summary>
public sealed class SmtpAyarlari
{
    public string Sunucu { get; set; } = "mail.karmobil.com";
    public int Port { get; set; } = 587;
    public bool Ssl { get; set; } = true;
    public string Gonderen { get; set; } = "alarm@karmobil.com";
    public string GonderenAdi { get; set; } = "Karmobil Alarm";
    /// <summary>Boşsa kimlik doğrulamasız (eski hesapta kullanıcı yoktu; sunucu IP'ye güveniyor).</summary>
    public string? Kullanici { get; set; }
    public string? Sifre { get; set; }
}
