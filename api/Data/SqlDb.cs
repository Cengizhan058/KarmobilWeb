using System.Globalization;
using Npgsql;
using NpgsqlTypes;

namespace Karmobil.Api.Data;

/// <summary>
/// Tek veri erişim katmanı: eski MSSQL "requests" veritabanının PostgreSQL'e aktarılmış hali (eski şeması).
/// Tablo ve kolon adları aynı, küçük harfle; sorgulardaki büyük harfli adlar PostgreSQL'de küçük harfe çevrildiği için
/// aynen çalışır. Satırlar büyük/küçük harf duyarsız sözlüklerle döner (s["CIHAZID"] = s["cihazid"]).
/// Eski MSSQL fonksiyonlarının karşılıkları eski şemada (db/eski_fonksiyonlar.sql).
///
/// Metin parametreleri tür belirtilmeden gönderilir: PostgreSQL türü sorgudaki yerinden çıkarır. Eski kod kimlikleri
/// çoğu yerde metin olarak verdiği ("USERID = @kullaniciId") için tamsayı kolonla karşılaştırma böylece çalışır.
/// users.SESSION_ID gibi eski sitenin oturum alanlarına dokunulmaz.
/// </summary>
public sealed class SqlDb : IAsyncDisposable
{
    private readonly NpgsqlDataSource? _kaynak;
    private readonly string _hedef = "(yapılandırılmamış)";
    private readonly ILogger<SqlDb> _logger;

    public SqlDb(IConfiguration config, ILogger<SqlDb> logger)
    {
        _logger = logger;
        var cs = config.GetConnectionString("KarmobilPg");
        if (string.IsNullOrWhiteSpace(cs)) return;
        var b = new NpgsqlConnectionStringBuilder(cs)
        {
            SearchPath = "eski,public",
            Timezone = "Europe/Istanbul",
            CommandTimeout = 60,
            ApplicationName = "karmobil-api",
        };
        _kaynak = NpgsqlDataSource.Create(b.ConnectionString);
        _hedef = $"{b.Host}/{b.Database}";
    }

    public bool Yapilandirilmis => _kaynak is not null;

    /// <summary>Loglarda gösterilecek hedef (parola içermez).</summary>
    public string Target => _hedef;

    // -----------------------------------------------------------------------
    //  Okuma
    // -----------------------------------------------------------------------

    public Task<List<Dictionary<string, object?>>> SorguAsync(
        string sql,
        IReadOnlyDictionary<string, object?>? parametreler = null,
        CancellationToken ct = default) => SorguAsync(KomutHazirla(sql, parametreler), ct);

    internal static async Task<List<Dictionary<string, object?>>> SorguAsync(NpgsqlCommand komut, CancellationToken ct)
    {
        await using var cmd = komut;
        var satirlar = new List<Dictionary<string, object?>>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);

        while (await reader.ReadAsync(ct))
        {
            var satir = new Dictionary<string, object?>(reader.FieldCount, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
                satir[reader.GetName(i)] = await reader.IsDBNullAsync(i, ct) ? null : reader.GetValue(i);
            satirlar.Add(satir);
        }

        return satirlar;
    }

    public async Task<Dictionary<string, object?>?> TekSatirAsync(
        string sql,
        IReadOnlyDictionary<string, object?>? parametreler = null,
        CancellationToken ct = default)
    {
        var satirlar = await SorguAsync(sql, parametreler, ct);
        return satirlar.Count > 0 ? satirlar[0] : null;
    }

    public Task<T?> TekDegerAsync<T>(
        string sql,
        IReadOnlyDictionary<string, object?>? parametreler = null,
        CancellationToken ct = default) => TekDegerAsync<T>(KomutHazirla(sql, parametreler), ct);

    internal static async Task<T?> TekDegerAsync<T>(NpgsqlCommand komut, CancellationToken ct)
    {
        await using var cmd = komut;
        var sonuc = await cmd.ExecuteScalarAsync(ct);
        if (sonuc is null || sonuc == DBNull.Value) return default;
        if (sonuc is T dogrudan) return dogrudan;

        var hedef = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return (T)Convert.ChangeType(sonuc, hedef, CultureInfo.InvariantCulture);
    }

    // -----------------------------------------------------------------------
    //  Yazma (yalnızca yeni arayüzün kendi işlemleri)
    // -----------------------------------------------------------------------

    /// <summary>Tek bir yazma deyimi çalıştırır; etkilenen satır sayısını döner.</summary>
    public async Task<int> CalistirAsync(
        string sql,
        IReadOnlyDictionary<string, object?>? parametreler = null,
        CancellationToken ct = default)
    {
        await using var cmd = KomutHazirla(sql, parametreler);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Birden çok deyimi tek veritabanı işleminde (transaction) çalıştırır: iş başarıyla dönerse onaylanır, hata fırlatırsa
    /// ya da <see cref="SqlIslem.GeriAl"/> çağrılırsa geri alınır (eski T-SQL'deki BEGIN TRAN / ROLLBACK blokları).
    /// </summary>
    public async Task<T> IslemAsync<T>(Func<SqlIslem, Task<T>> is_, CancellationToken ct = default)
    {
        if (_kaynak is null) throw new InvalidOperationException("ConnectionStrings:KarmobilPg ayarlanmamış.");
        await using var conn = await _kaynak.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var islem = new SqlIslem(conn, tx, ct);
        var sonuc = await is_(islem);
        if (islem.GeriAlindi) await tx.RollbackAsync(ct);
        else await tx.CommitAsync(ct);
        return sonuc;
    }

    // -----------------------------------------------------------------------
    //  Yardımcılar
    // -----------------------------------------------------------------------

    private NpgsqlCommand KomutHazirla(string sql, IReadOnlyDictionary<string, object?>? parametreler)
    {
        if (_kaynak is null) throw new InvalidOperationException("ConnectionStrings:KarmobilPg ayarlanmamış.");
        return ParametreEkle(_kaynak.CreateCommand(sql), parametreler);
    }

    internal static NpgsqlCommand ParametreEkle(NpgsqlCommand cmd, IReadOnlyDictionary<string, object?>? parametreler)
    {
        if (parametreler is not null)
        {
            foreach (var (ad, deger) in parametreler)
            {
                cmd.Parameters.Add(deger switch
                {
                    // Tür PostgreSQL'e bırakılır (metin, tarih metni, tamsayı kolonla karşılaştırılan kimlik metni ya da NULL).
                    null => new NpgsqlParameter(ad, NpgsqlDbType.Unknown) { Value = DBNull.Value },
                    string s => new NpgsqlParameter(ad, NpgsqlDbType.Unknown) { Value = s },
                    // Yerel saat (eski veriler saat dilimsiz yerel saat).
                    DateTime d => new NpgsqlParameter(ad, NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(d, DateTimeKind.Unspecified) },
                    _ => new NpgsqlParameter(ad, deger),
                });
            }
        }

        return cmd;
    }

    /// <summary>Bağlantı sağlık kontrolü.</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            await using var cmd = KomutHazirla("SELECT 1", null);
            await cmd.ExecuteScalarAsync(ct);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Karmobil veritabanı bağlantı kontrolü başarısız.");
            return false;
        }
    }

    public ValueTask DisposeAsync() => _kaynak?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>Tek işlem (transaction) içinde çalışan komutlar; <see cref="SqlDb.IslemAsync{T}"/> verir.</summary>
public sealed class SqlIslem(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct)
{
    public bool GeriAlindi { get; private set; }

    /// <summary>İşlem sonunda onaylanmadan geri alınsın (eski ROLLBACK; RETURN).</summary>
    public void GeriAl() => GeriAlindi = true;

    private NpgsqlCommand Komut(string sql, IReadOnlyDictionary<string, object?>? p) =>
        SqlDb.ParametreEkle(new NpgsqlCommand(sql, conn, tx), p);

    public Task<List<Dictionary<string, object?>>> SorguAsync(string sql, IReadOnlyDictionary<string, object?>? p = null) =>
        SqlDb.SorguAsync(Komut(sql, p), ct);

    public async Task<Dictionary<string, object?>?> TekSatirAsync(string sql, IReadOnlyDictionary<string, object?>? p = null) =>
        (await SorguAsync(sql, p)) is { Count: > 0 } s ? s[0] : null;

    public Task<T?> TekDegerAsync<T>(string sql, IReadOnlyDictionary<string, object?>? p = null) =>
        SqlDb.TekDegerAsync<T>(Komut(sql, p), ct);

    public async Task<int> CalistirAsync(string sql, IReadOnlyDictionary<string, object?>? p = null)
    {
        await using var cmd = Komut(sql, p);
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}
