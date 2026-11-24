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

    public async Task<List<Dictionary<string, object?>>> SorguAsync(
        string sql,
        IReadOnlyDictionary<string, object?>? parametreler = null,
        CancellationToken ct = default)
    {
        await using var cmd = KomutHazirla(sql, parametreler);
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

    public async Task<T?> TekDegerAsync<T>(
        string sql,
        IReadOnlyDictionary<string, object?>? parametreler = null,
        CancellationToken ct = default)
    {
        await using var cmd = KomutHazirla(sql, parametreler);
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

    // -----------------------------------------------------------------------
    //  Yardımcılar
    // -----------------------------------------------------------------------

    private NpgsqlCommand KomutHazirla(string sql, IReadOnlyDictionary<string, object?>? parametreler)
    {
        if (_kaynak is null) throw new InvalidOperationException("ConnectionStrings:KarmobilPg ayarlanmamış.");
        var cmd = _kaynak.CreateCommand(sql);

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
