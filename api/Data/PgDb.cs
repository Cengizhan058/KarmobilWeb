using Npgsql;

namespace Karmobil.Api.Data;

/// <summary>
/// Yeni gateway'in PostgreSQL veritabanı (salt okunur "web" rolü): konum ve cihaz_durum.
/// Bağlantı tanımlı değilse ya da sunucuya ulaşılamıyorsa çağıranlar eski MSSQL verisine döner;
/// ulaşılamadığında bir dakika boyunca yeniden denenmez (harita her 10 sn'de bir sorgular).
/// </summary>
public sealed class PgDb : IAsyncDisposable
{
    private static readonly TimeSpan BeklemeSuresi = TimeSpan.FromMinutes(1);
    private readonly NpgsqlDataSource? _kaynak;
    private readonly ILogger<PgDb> _log;
    private DateTime _hataSonrasiBekle = DateTime.MinValue;

    public PgDb(IConfiguration config, ILogger<PgDb> log)
    {
        _log = log;
        var cs = config.GetConnectionString("KarmobilPg");
        if (!string.IsNullOrWhiteSpace(cs))
        {
            var b = new NpgsqlConnectionStringBuilder(cs) { Timeout = 3, CommandTimeout = 15, ApplicationName = "karmobil-api" };
            _kaynak = NpgsqlDataSource.Create(b.ConnectionString);
        }
        Baslangic = config.GetValue<DateTime?>("YeniVeri:Baslangic");
    }

    /// <summary>Kullanılabilir mi (tanımlı ve son hatadan sonra bekleme süresi dolmuş).</summary>
    public bool Kullanilabilir => _kaynak is not null && DateTime.UtcNow >= _hataSonrasiBekle;

    /// <summary>Yeni gateway'in eksiksiz yazmaya başladığı an (yerel saat); geçmiş bundan sonrası için PostgreSQL'den okunur.</summary>
    public DateTime? Baslangic { get; }

    public async Task<List<Dictionary<string, object?>>?> SorguAsync(string sql, Action<NpgsqlParameterCollection> parametre, CancellationToken ct)
    {
        if (!Kullanilabilir) return null;
        try
        {
            await using var cmd = _kaynak!.CreateCommand(sql);
            parametre(cmd.Parameters);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var satirlar = new List<Dictionary<string, object?>>();
            while (await r.ReadAsync(ct))
            {
                var s = new Dictionary<string, object?>(r.FieldCount, StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < r.FieldCount; i++) s[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
                satirlar.Add(s);
            }
            return satirlar;
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException && !ct.IsCancellationRequested)
        {
            _hataSonrasiBekle = DateTime.UtcNow + BeklemeSuresi;
            _log.LogWarning(e, "PostgreSQL okunamadı; {Sure} boyunca eski veriyle devam.", BeklemeSuresi);
            return null;
        }
    }

    public ValueTask DisposeAsync() => _kaynak?.DisposeAsync() ?? ValueTask.CompletedTask;
}
