using System.Diagnostics;
using Karmobil.Aktarim;
using Microsoft.Data.SqlClient;
using Npgsql;

// Eski SQL Server veritabanını (requests) PostgreSQL'de eski şemasına aktarır. PostgreSQL sunucusunda xx kullanıcısıyla:
//   ./Karmobil.Aktarim test     bağlantıları dener
//   ./Karmobil.Aktarim sema     eski şemasını ve tabloları oluşturur
//   ./Karmobil.Aktarim tablolar konumlar dışındaki tabloları kopyalar (biteni atlar)
//   ./Karmobil.Aktarim konum    konumlar'ı cihaz cihaz kopyalar (biten cihazı atlar, kaldığı yerden devam)
//   ./Karmobil.Aktarim indeks   anahtar ve dizinleri kurar
//   ./Karmobil.Aktarim fark     aktarım sonrası gelen konumları ekler, küçük tabloları yeniden kopyalar
//   ./Karmobil.Aktarim hepsi    sema + tablolar + konum + indeks
// SQL Server bağlantısı ~/.aktarim/mssql dosyasından (salt okunur 'aktarim' kullanıcısı); PostgreSQL yerel soket, peer.

const string Konum = "konumlar";
var komut = args.FirstOrDefault() ?? "test";
var esZamanli = args.Length > 1 && int.TryParse(args[1], out var ez) ? ez : 2;

var msBaglanti = File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aktarim", "mssql")).Trim();
var pgKaynak = NpgsqlDataSource.Create($"Host=/var/run/postgresql;Database=karmobil;Username={Environment.UserName};Command Timeout=0;Application Name=KarmobilAktarim");

using var iptal = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; iptal.Cancel(); Gunluk("Durduruluyor (bitmiş cihazlar korunur)..."); };
var ct = iptal.Token;

async Task<SqlConnection> Ms()
{
    var c = new SqlConnection(msBaglanti);
    await c.OpenAsync(ct);
    await using var cmd = new SqlCommand("SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED", c);
    await cmd.ExecuteNonQueryAsync(ct);
    return c;
}

async Task<NpgsqlConnection> Pg()
{
    var c = await pgKaynak.OpenConnectionAsync(ct);
    await using var cmd = new NpgsqlCommand("SET ROLE karmobil_sahip", c);
    await cmd.ExecuteNonQueryAsync(ct);
    return c;
}

async Task Calistir(NpgsqlConnection c, string sql)
{
    await using var cmd = new NpgsqlCommand(sql, c);
    await cmd.ExecuteNonQueryAsync(ct);
}

static void Gunluk(string m) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {m}");

async Task<List<Tablo>> Tablolar()
{
    await using var ms = await Ms();
    return await Sema.Oku(ms);
}

// ---------------------------------------------------------------------------
async Task Test()
{
    await using var ms = await Ms();
    await using (var cmd = new SqlCommand("SELECT @@VERSION, (SELECT COUNT(*) FROM clients)", ms))
    await using (var r = await cmd.ExecuteReaderAsync(ct))
    {
        await r.ReadAsync(ct);
        Gunluk($"SQL Server: {r.GetString(0).Split('\n')[0].Trim()} / clients: {r.GetInt32(1)}");
    }
    await using var pg = await Pg();
    await using var pc = new NpgsqlCommand("SELECT version(), current_user", pg);
    await using var pr = await pc.ExecuteReaderAsync(ct);
    await pr.ReadAsync(ct);
    Gunluk($"PostgreSQL: {pr.GetString(0)[..30]} / rol: {pr.GetString(1)}");
}

async Task SemaKur()
{
    var tablolar = await Tablolar();
    await using var pg = await Pg();
    await Calistir(pg, """
        CREATE SCHEMA IF NOT EXISTS eski;
        CREATE TABLE IF NOT EXISTS eski._aktarim (tablo text PRIMARY KEY, satir bigint, sure_sn int, bitti timestamptz);
        CREATE TABLE IF NOT EXISTS eski._aktarim_konum (cihazid text PRIMARY KEY, satir bigint, son_tarih timestamp, bitti timestamptz);
        """);
    foreach (var t in tablolar)
        await Calistir(pg, Sema.Olustur(t, t.PgAd == Konum));

    // Konum bölümleri: 2022-01'den gelecek aya kadar aylık + varsayılan (bozuk tarihler).
    var ay = new DateOnly(2022, 1, 1);
    var sonAy = DateOnly.FromDateTime(DateTime.Today).AddMonths(2);
    for (; ay < sonAy; ay = ay.AddMonths(1))
        await Calistir(pg, $"CREATE TABLE IF NOT EXISTS eski.konumlar_{ay:yyyy_MM} PARTITION OF eski.konumlar FOR VALUES FROM ('{ay:yyyy-MM-dd}') TO ('{ay.AddMonths(1):yyyy-MM-dd}')");
    await Calistir(pg, "CREATE TABLE IF NOT EXISTS eski.konumlar_varsayilan PARTITION OF eski.konumlar DEFAULT");
    Gunluk($"Şema hazır: {tablolar.Count} tablo.");
}

async Task TablolariKopyala(bool yeniden)
{
    var tablolar = (await Tablolar()).Where(t => t.PgAd != Konum).OrderBy(t => t.Ad).ToList();
    await using var pg = await Pg();
    var biten = new HashSet<string>();
    if (!yeniden)
    {
        await using var cmd = new NpgsqlCommand("SELECT tablo FROM eski._aktarim WHERE bitti IS NOT NULL", pg);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) biten.Add(r.GetString(0));
    }
    foreach (var t in tablolar)
    {
        if (biten.Contains(t.PgAd)) continue;
        var sw = Stopwatch.StartNew();
        await using var ms = await Ms();
        await using var tx = await pg.BeginTransactionAsync(ct);
        await Calistir(pg, $"TRUNCATE eski.{Sema.Q(t.PgAd)}");
        await using var cmd = new SqlCommand($"SELECT {string.Join(", ", t.Kolonlar.Select(k => k.MsSecim))} FROM {t.MsAd} WITH (NOLOCK)", ms) { CommandTimeout = 0 };
        await using var r = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, ct);
        var (n, _) = await Kopyalayici.Kopyala(r, t, pg, ct);
        await Calistir(pg, $"INSERT INTO eski._aktarim VALUES ('{t.PgAd}', {n}, {(int)sw.Elapsed.TotalSeconds}, now()) ON CONFLICT (tablo) DO UPDATE SET satir = EXCLUDED.satir, sure_sn = EXCLUDED.sure_sn, bitti = now()");
        await tx.CommitAsync(ct);
        Gunluk($"{t.Ad}: {n:N0} satır, {sw.Elapsed.TotalSeconds:N0} sn");
    }
}

// konumlar kümelenmiş dizini (CIHAZID, TARIH): cihaz listesi dizinde atlayarak (TOP 1 ... > son) bulunur, her cihaz tek
// sorguda sırayla okunur; tam tablo taraması yapılmaz. Her cihaz ayrı işlemde yazılır.
async Task KonumKopyala(bool fark)
{
    var t = (await Tablolar()).Single(x => x.PgAd == Konum);
    var cihazlar = new List<string>();
    await using (var ms = await Ms())
    {
        string? son = "";
        while (true)
        {
            await using var cmd = new SqlCommand("SELECT TOP 1 CIHAZID FROM konumlar WITH (NOLOCK) WHERE CIHAZID > @s ORDER BY CIHAZID", ms);
            cmd.Parameters.AddWithValue("@s", son);
            son = await cmd.ExecuteScalarAsync(ct) as string;
            if (son is null) break;
            cihazlar.Add(son);
        }
    }
    var durum = new Dictionary<string, (bool Bitti, DateTime? SonTarih)>();
    await using (var pg = await Pg())
    {
        await using var cmd = new NpgsqlCommand("SELECT cihazid, bitti IS NOT NULL, son_tarih FROM eski._aktarim_konum", pg);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) durum[r.GetString(0)] = (r.GetBoolean(1), r.IsDBNull(2) ? null : r.GetDateTime(2));
    }
    var islenecek = fark ? cihazlar : cihazlar.Where(c => !durum.TryGetValue(c, out var d) || !d.Bitti).ToList();
    Gunluk($"Cihaz: {cihazlar.Count}, işlenecek: {islenecek.Count} ({(fark ? "fark" : "tam")}), eş zamanlı: {esZamanli}");

    var secim = string.Join(", ", t.Kolonlar.Select(k => k.MsSecim));
    long toplam = 0; var yapilan = 0;
    var sw = Stopwatch.StartNew();
    await Parallel.ForEachAsync(islenecek, new ParallelOptions { MaxDegreeOfParallelism = esZamanli, CancellationToken = ct }, async (cihaz, ct2) =>
    {
        DateTime? baslangic = fark && durum.TryGetValue(cihaz, out var d) ? d.SonTarih : null;
        await using var ms = await Ms();
        await using var pg = await Pg();
        await using var tx = await pg.BeginTransactionAsync(ct2);
        var silinen = 0;
        if (baslangic is not null)
        {
            // Aynı saniyedeki satırlar ikinci kez gelmesin: o andan sonrası silinip yeniden alınır.
            await using var sil = new NpgsqlCommand("DELETE FROM eski.konumlar WHERE cihazid = @c AND tarih >= @t", pg);
            sil.Parameters.AddWithValue("c", cihaz); sil.Parameters.AddWithValue("t", baslangic.Value);
            silinen = await sil.ExecuteNonQueryAsync(ct2);
        }
        var sql = $"SELECT {secim} FROM konumlar WITH (NOLOCK) WHERE CIHAZID = @c" + (baslangic is null ? "" : " AND TARIH >= @t") + " ORDER BY TARIH";
        await using var cmd = new SqlCommand(sql, ms) { CommandTimeout = 0 };
        cmd.Parameters.AddWithValue("@c", cihaz);
        if (baslangic is not null) cmd.Parameters.AddWithValue("@t", baslangic.Value);
        await using var r = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, ct2);
        var (n, sonTarih) = await Kopyalayici.Kopyala(r, t, pg, ct2, "tarih");
        await using (var up = new NpgsqlCommand("""
            INSERT INTO eski._aktarim_konum AS a (cihazid, satir, son_tarih, bitti)
            VALUES (@c, @n, @t, now())
            ON CONFLICT (cihazid) DO UPDATE SET satir = a.satir + EXCLUDED.satir,
                son_tarih = GREATEST(a.son_tarih, EXCLUDED.son_tarih), bitti = now()
            """, pg))
        {
            up.Parameters.AddWithValue("c", cihaz);
            up.Parameters.AddWithValue("n", n - silinen);
            up.Parameters.AddWithValue("t", (object?)(sonTarih ?? baslangic) ?? DBNull.Value);
            await up.ExecuteNonQueryAsync(ct2);
        }
        await tx.CommitAsync(ct2);
        var top = Interlocked.Add(ref toplam, n);
        var say = Interlocked.Increment(ref yapilan);
        if (n > 0 || say % 50 == 0)
            Gunluk($"[{say}/{islenecek.Count}] {cihaz}: {n:N0} satır | toplam {top:N0}, {top / Math.Max(1, sw.Elapsed.TotalSeconds):N0} satır/sn");
    });
    Gunluk($"Konum aktarımı bitti: {toplam:N0} satır, {sw.Elapsed:hh\\:mm\\:ss}");
}

async Task Indeks()
{
    var tablolar = await Tablolar();
    await using var pg = await Pg();
    await Calistir(pg, "SET maintenance_work_mem = '1GB'");
    foreach (var t in tablolar.Where(t => t.Anahtar.Count > 0 && t.PgAd != Konum))
    {
        try
        {
            await Calistir(pg, $"ALTER TABLE eski.{Sema.Q(t.PgAd)} ADD PRIMARY KEY ({string.Join(", ", t.Anahtar.Select(a => Sema.Q(a.ToLowerInvariant())))})");
            Gunluk($"Anahtar: {t.Ad}");
        }
        catch (PostgresException e) when (e.SqlState is "42P16" or "23505" or "23502")
        {
            Gunluk($"Anahtar kurulamadı ({t.Ad}): {e.MessageText}");
        }
    }
    Gunluk("konumlar dizinleri (uzun sürer)...");
    await Calistir(pg, "CREATE INDEX IF NOT EXISTS konumlar_cihaz_tarih ON eski.konumlar (cihazid, tarih)");
    await Calistir(pg, "CREATE INDEX IF NOT EXISTS konumlar_id ON eski.konumlar (id)");
    await Calistir(pg, "ANALYZE");
    Gunluk("Dizinler hazır.");
}

try
{
    switch (komut)
    {
        case "test": await Test(); break;
        case "sema": await SemaKur(); break;
        case "tablolar": await TablolariKopyala(false); break;
        case "konum": await KonumKopyala(false); break;
        case "indeks": await Indeks(); break;
        case "fark": await KonumKopyala(true); await TablolariKopyala(true); break;
        case "hepsi": await SemaKur(); await TablolariKopyala(false); await KonumKopyala(false); await Indeks(); break;
        default: Console.WriteLine("Komut: test | sema | tablolar | konum | indeks | fark | hepsi [eş zamanlı cihaz]"); return 1;
    }
    return 0;
}
catch (OperationCanceledException) { Gunluk("Durduruldu."); return 2; }
catch (Exception e) { Gunluk("HATA: " + e); return 1; }
