using Microsoft.Data.SqlClient;
using Npgsql;
using NpgsqlTypes;

namespace Karmobil.Gateway.Alarm;

/// <summary>
/// Alarm servisi (eski MSSQL checkalarms işinin karşılığı). Ayarları dakikada bir MSSQL'den okur (yalnız okuma), alarmı tanımlı
/// araçların yeni konum satırlarını birkaç saniyede bir PostgreSQL'den çeker, AlarmMotoru ile değerlendirip alarm tablosuna yazar.
/// ConnectionStrings:Karmobil (MSSQL) tanımlı değilse çalışmaz.
/// Gateway:AlarmBildirim = true ise her alarm için eski checkAlarms gibi dbo.sendAlarm (mailalarm alıcılarına Database Mail,
/// profil 'alarmats', mailalarmLogs) ve dbo.sendSMSAlarm (smsalarm, messageout) çağrılır; konu, gövde ve kod eskisiyle aynı.
/// Eski `checkalarms` işi açıkken çift gönderim olmaması için varsayılan kapalı; Delphi kapatılırken iş durdurulup açılır.
/// </summary>
public sealed class AlarmIzleyici(NpgsqlDataSource pg, IConfiguration ayar, ILogger<AlarmIzleyici> log, Adres.Adresci? adresci = null) : BackgroundService
{
    private const string BildirimSql = """
        EXEC dbo.sendAlarm @alarm_cihazid = @cihaz, @alarm_komut = @komut, @alarm_subject = @konu, @alarm_body = @govde;
        DECLARE @sms nvarchar(161) = LEFT(CONCAT(@tarih, ' ', @plaka, ' ', dbo.latinYap(@baslik), ' ', dbo.latinYap(@adres), ' HIZ:', @hiz), 160);
        EXEC dbo.sendSMSAlarm @alarm_cihazid = @cihaz, @alarm_komut = @komut, @alarm_body = @sms;
        """;

    private static readonly TimeSpan Aralik = TimeSpan.FromSeconds(5), AyarYenileme = TimeSpan.FromMinutes(1);

    private readonly string? _mssql = ayar.GetConnectionString("Karmobil");
    private readonly AlarmMotoru _motor = new();
    private Dictionary<string, AracAlarmlari> _ayarlar = [];
    private DateTime _ayarZamani = DateTime.MinValue;
    private long _sonId;

    public bool Etkin => _mssql is not null;
    public bool Bildirim { get; } = ayar.GetValue("Gateway:AlarmBildirim", false);
    public long Bildirilen { get; private set; }
    public int AracSayisi => _ayarlar.Count;
    public long Uretilen { get; private set; }
    public int BekleyenZamanlayici => _motor.BekleyenZamanlayici;
    public DateTime? SonTur { get; private set; }
    public (DateTime Zaman, string Mesaj)? SonHata { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_mssql is null)
        {
            log.LogInformation("Alarm servisi kapalı (ConnectionStrings:Karmobil tanımlı değil).");
            return;
        }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var simdi = DateTime.UtcNow;
                if (simdi - _ayarZamani > AyarYenileme)
                {
                    _ayarlar = await AyarlariOku(ct);
                    _ayarZamani = simdi;
                }
                if (_sonId == 0) _sonId = await SonKonumId(ct);

                var alarmlar = new List<AlarmKaydi>();
                foreach (var k in await YeniKonumlar(ct))
                {
                    _sonId = Math.Max(_sonId, k.Id);
                    if (_ayarlar.TryGetValue(k.CihazId, out var a)) _motor.Isle(k, a, simdi, alarmlar);
                }
                _motor.Tik(simdi, alarmlar);
                if (alarmlar.Count > 0)
                {
                    await Yaz(alarmlar, ct);
                    if (Bildirim) await Bildir(alarmlar, ct);
                }
                Uretilen += alarmlar.Count;
                SonTur = simdi;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                SonHata = (DateTime.UtcNow, e.Message);
                log.LogError(e, "Alarm turu başarısız.");
            }
            await Task.Delay(Aralik, ct);
        }
    }

    // Eski checkAlarmsMain'in okuduğu ayarlar; bölge alarmı eskisi gibi ROTABOLGETYPE '-' olmayan araçlarda.
    private const string AyarSorgusu = """
        SELECT c.CIHAZID, c.PLAKA, a.KOMUT, a.NUM1, a.NUM2, a.NUM3, a.NUM4, a.STR1, a.STR2, r.REGION_NAME, CONVERT(nvarchar(max), r.NOKTALAR) AS NOKTALAR
        FROM cihazalarm a WITH (NOLOCK)
        JOIN clients c WITH (NOLOCK) ON c.CIHAZID = a.CIHAZID AND c.STATUS = 1
        LEFT JOIN regions r WITH (NOLOCK) ON a.KOMUT = 'BA' AND a.NUM4 = 0 AND r.ID = a.NUM2
        WHERE a.NUM1 > 0 AND (a.KOMUT IN ('XH', 'XD', 'XE') OR (a.KOMUT = 'BA' AND c.ROTABOLGETYPE <> '-'))
        UNION ALL
        SELECT c.CIHAZID, c.PLAKA, s.KOMUT, s.NUM1, s.NUM2, NULL, NULL, s.STR1, s.STR2, NULL, NULL
        FROM cihazsensor s WITH (NOLOCK) JOIN clients c WITH (NOLOCK) ON c.CIHAZID = s.CIHAZID AND c.STATUS = 1
        WHERE s.KOMUT = 'XR' AND s.NUM1 = 1
        UNION ALL
        SELECT c.CIHAZID, c.PLAKA, k.KOMUT, k.NUM1, k.NUM2, NULL, NULL, NULL, NULL, NULL, NULL
        FROM cihazkomut k WITH (NOLOCK) JOIN clients c WITH (NOLOCK) ON c.CIHAZID = k.CIHAZID AND c.STATUS = 1
        WHERE k.KOMUT = 'PH' AND k.NUM1 = 1
        """;

    private async Task<Dictionary<string, AracAlarmlari>> AyarlariOku(CancellationToken ct)
    {
        var satirlar = new List<(string Cihaz, string Plaka, string Komut, int Num1, int Num2, long Num3, long Num4, string? Str1, string? Str2, string? Bolge, string? Noktalar)>();
        await using (var bag = new SqlConnection(_mssql))
        {
            await bag.OpenAsync(ct);
            await using var cmd = new SqlCommand(AyarSorgusu, bag);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                satirlar.Add((r.GetString(0).Trim(), r.IsDBNull(1) ? "" : r.GetString(1).Trim(), r.GetString(2).Trim(),
                    Tam(r[3]), Tam(r[4]), Uzun(r[5]), Uzun(r[6]),
                    r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8),
                    r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10)));
        }

        var sonuc = new Dictionary<string, AracAlarmlari>();
        foreach (var g in satirlar.GroupBy(s => s.Cihaz))
        {
            SureliAlarm? Sureli(string komut, bool saatli) => g.FirstOrDefault(s => s.Komut == komut) is { Komut: not null } s
                ? new SureliAlarm(Math.Max(0, s.Num2), saatli ? Saat(s.Str1) : null, saatli ? Saat(s.Str2) : null) : null;

            var bolgeler = new List<BolgeAlarmi>();
            foreach (var b in g.Where(s => s.Komut == "BA"))
            {
                if (b.Num4 != 0) { log.LogWarning("Bölge alarmı atlandı: {Cihaz} coğrafi nesne {Id} desteklenmiyor.", g.Key, b.Num2); continue; }
                var kose = Poligon.Coz(b.Noktalar);
                if (kose.Count < 3) { log.LogWarning("Bölge alarmı atlandı: {Cihaz} bölge {Id} geçersiz.", g.Key, b.Num2); continue; }
                bolgeler.Add(new BolgeAlarmi($"{b.Num3}:{b.Num2}", b.Num1, string.IsNullOrWhiteSpace(b.Bolge) ? "isimsiz" : b.Bolge.Trim(), kose, Saat(b.Str1), Saat(b.Str2)));
            }

            sonuc[g.Key] = new AracAlarmlari(
                g.First().Plaka,
                g.FirstOrDefault(s => s.Komut == "PH") is { Komut: not null } ph && ph.Num2 > 0 ? ph.Num2 : null,
                Sureli("XH", true), Sureli("XD", true), Sureli("XR", false),
                g.Any(s => s.Komut == "XE"),
                bolgeler);
        }
        return sonuc;
    }

    /// <summary>
    /// Deneme: [t1, t2) aralığının konumlarını sırayla oynatıp üretilecek alarmları döndürür (yazmaz). Saat paketin kendi anı
    /// kabul edilir; zamanlayıcılar her paketten sonra o ana göre işletilir.
    /// </summary>
    public async Task<List<AlarmKaydi>> Dene(DateTime t1, DateTime t2, CancellationToken ct)
    {
        _ayarlar = await AyarlariOku(ct);
        var cikti = new List<AlarmKaydi>();
        await using var cmd = pg.CreateCommand("""
            SELECT id, cihaz_id, tarih, rapor_kodu, enlem, boylam, hiz, kontak, km FROM konum
            WHERE cihaz_id = ANY(@cihazlar) AND tarih >= @t1 AND tarih < @t2 ORDER BY id
            """);
        cmd.Parameters.AddWithValue("cihazlar", NpgsqlDbType.Array | NpgsqlDbType.Text, _ayarlar.Keys.ToArray());
        cmd.Parameters.AddWithValue("t1", NpgsqlDbType.TimestampTz, t1);
        cmd.Parameters.AddWithValue("t2", NpgsqlDbType.TimestampTz, t2);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var k = new AlarmKonum(r.GetInt64(0), r.GetString(1), DateTime.SpecifyKind(r.GetDateTime(2), DateTimeKind.Utc), r.GetString(3),
                r.GetDouble(4), r.GetDouble(5), r.GetInt16(6), r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetDouble(8));
            _motor.Tik(k.Tarih, cikti);
            _motor.Isle(k, _ayarlar[k.CihazId], k.Tarih, cikti);
        }
        _motor.Tik(t2, cikti);
        return cikti;
    }

    public string Plaka(string cihazId) => _ayarlar.GetValueOrDefault(cihazId)?.Plaka ?? cihazId;

    private async Task<long> SonKonumId(CancellationToken ct)
    {
        await using var cmd = pg.CreateCommand("SELECT coalesce(max(id), 0) FROM konum WHERE tarih > now() - interval '30 minutes'");
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    // Konumlar tek yazıcıyla sırayla eklendiğinden id artan sıradır; 30 dakikadan eski paketler alarm üretmez (bkz. AlarmMotoru).
    private async Task<List<AlarmKonum>> YeniKonumlar(CancellationToken ct)
    {
        var liste = new List<AlarmKonum>();
        var cihazlar = _ayarlar.Keys.ToArray();
        if (cihazlar.Length == 0) return liste;
        await using var cmd = pg.CreateCommand("""
            SELECT id, cihaz_id, tarih, rapor_kodu, enlem, boylam, hiz, kontak, km FROM konum
            WHERE cihaz_id = ANY(@cihazlar) AND tarih > now() - interval '30 minutes' AND id > @son
            ORDER BY id LIMIT 20000
            """);
        cmd.Parameters.AddWithValue("cihazlar", NpgsqlDbType.Array | NpgsqlDbType.Text, cihazlar);
        cmd.Parameters.AddWithValue("son", _sonId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new AlarmKonum(r.GetInt64(0), r.GetString(1), DateTime.SpecifyKind(r.GetDateTime(2), DateTimeKind.Utc), r.GetString(3),
                r.GetDouble(4), r.GetDouble(5), r.GetInt16(6), r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetDouble(8)));
        return liste;
    }

    private async Task Yaz(List<AlarmKaydi> alarmlar, CancellationToken ct)
    {
        await using var bag = await pg.OpenConnectionAsync(ct);
        var batch = bag.CreateBatch();
        foreach (var a in alarmlar)
        {
            var c = new NpgsqlBatchCommand("""
                INSERT INTO alarm (cihaz_id, plaka, tarih, kod, baslik, konum_id, enlem, boylam, hiz, kontak, km)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
                """);
            c.Parameters.Add(new() { Value = a.CihazId });
            c.Parameters.Add(new() { Value = _ayarlar.GetValueOrDefault(a.CihazId)?.Plaka ?? "" });
            c.Parameters.Add(new() { Value = a.Tarih, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            c.Parameters.Add(new() { Value = a.Kod });
            c.Parameters.Add(new() { Value = a.Baslik });
            c.Parameters.Add(new() { Value = a.Konum.Id });
            c.Parameters.Add(new() { Value = a.Konum.Enlem });
            c.Parameters.Add(new() { Value = a.Konum.Boylam });
            c.Parameters.Add(new() { Value = (short)a.Konum.Hiz });
            c.Parameters.Add(new() { Value = a.Konum.Kontak });
            c.Parameters.Add(new() { Value = (object?)a.Konum.Km ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Double });
            batch.BatchCommands.Add(c);
        }
        await batch.ExecuteNonQueryAsync(ct);
        foreach (var a in alarmlar) log.LogInformation("Alarm: {Plaka} {Baslik} {Tarih:u}", _ayarlar.GetValueOrDefault(a.CihazId)?.Plaka, a.Baslik, a.Tarih);
    }

    /// <summary>Eski checkAlarms'ın gönderimi: kod AH → PH (mailalarm.ALARM), konu "BAŞLIK - PLAKA", gövde HTML.</summary>
    private async Task Bildir(List<AlarmKaydi> alarmlar, CancellationToken ct)
    {
        try
        {
            await using var bag = new SqlConnection(_mssql);
            await bag.OpenAsync(ct);
            foreach (var a in alarmlar)
            {
                var plaka = _ayarlar.GetValueOrDefault(a.CihazId)?.Plaka ?? "";
                var tarih = a.Tarih.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                var adres = adresci?.Bul(a.Konum.Enlem, a.Konum.Boylam) ?? "";
                var govde = $"<br/><strong>ALARM : </strong>{a.Baslik}<br/><strong>TARIH : </strong>{tarih}<br/><strong>PLAKA : </strong>{plaka}" +
                            $"<br/><strong>IMEI : </strong>{a.CihazId}<br/><strong>KONTAK : </strong>{(a.Konum.Kontak ? "AÇIK" : "KAPALI")}" +
                            $"<br/><strong>HIZ : </strong>{a.Konum.Hiz}<br/><strong>ADRES : </strong>{adres}";
                await using var cmd = new SqlCommand(BildirimSql, bag);
                cmd.Parameters.AddWithValue("@cihaz", a.CihazId);
                cmd.Parameters.AddWithValue("@komut", a.Kod == "AH" ? "PH" : a.Kod);
                cmd.Parameters.AddWithValue("@konu", $"{a.Baslik} - {plaka}");
                cmd.Parameters.AddWithValue("@govde", govde);
                cmd.Parameters.AddWithValue("@tarih", tarih);
                cmd.Parameters.AddWithValue("@plaka", plaka);
                cmd.Parameters.AddWithValue("@baslik", a.Baslik);
                cmd.Parameters.AddWithValue("@adres", adres);
                cmd.Parameters.AddWithValue("@hiz", a.Konum.Hiz);
                await cmd.ExecuteNonQueryAsync(ct);
                Bildirilen++;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Alarm kaydı yazıldı; gönderim hatası turu durdurmaz.
            SonHata = (DateTime.UtcNow, "Bildirim: " + e.Message);
            log.LogWarning(e, "Alarm bildirimi gönderilemedi.");
        }
    }

    private static int Tam(object o) => o is DBNull ? 0 : Convert.ToInt32(o);
    private static long Uzun(object o) => o is DBNull ? 0 : Convert.ToInt64(o);

    /// <summary>Eski STR1/STR2 saat alanı; "-", boş ya da sayı değilse saat sınırı yok.</summary>
    private static int? Saat(string? s) => int.TryParse(s?.Trim(), out var h) && h is >= 0 and <= 24 ? h : null;
}
