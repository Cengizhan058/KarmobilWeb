using Karmobil.Gateway.Protokol;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// Aktif dinlemede Delphi'nin komut kuyruğu işinin karşılığı: MSSQL cihazkomut'ta STATUS = 0 olan satırları, oturumu açık
/// cihazlara gönderir ve STATUS = 1 yapar (Delphi gibi; TARIH değişmez). Oturumu olmayan cihazın satırı bekler.
/// Biçimi bilinen komutlar Yanit.Komut'ta; bilinmeyenler gönderilmez, beklemede kalır ve izlemede sayılır.
/// </summary>
public sealed class KomutGonderici(IOptions<GatewayAyarlari> ayar, IConfiguration yapilandirma, Oturumlar oturumlar, ILogger<KomutGonderici> log) : BackgroundService
{
    private static readonly TimeSpan Aralik = TimeSpan.FromSeconds(3);
    // Bundan uzun süredir paket gelmeyen cihazın adresi geçersiz sayılır (NAT eşlemesi düşmüş olabilir).
    private static readonly TimeSpan OturumOmru = TimeSpan.FromMinutes(10);

    private const string Bekleyenler = """
        SELECT ID, LTRIM(RTRIM(CIHAZID)) AS CIHAZID, LTRIM(RTRIM(KOMUT)) AS KOMUT
        FROM cihazkomut WITH (NOLOCK)
        WHERE STATUS = 0
        """;

    private const string Gonderildi = "UPDATE cihazkomut SET STATUS = 1 WHERE ID = @id AND STATUS = 0";

    private readonly string? _mssql = yapilandirma.GetConnectionString("Karmobil");
    private long _gonderilen;

    public bool Etkin => _mssql is not null && string.Equals(ayar.Value.Kaynak, "Aktif", StringComparison.OrdinalIgnoreCase);
    public long Gonderilen => Interlocked.Read(ref _gonderilen);
    /// <summary>Son turda biçimi bilinmediği için bekletilen komutlar (KOMUT → adet).</summary>
    public IReadOnlyDictionary<string, int> Bilinmeyen { get; private set; } = new Dictionary<string, int>();
    public (DateTime Zaman, string Mesaj)? SonHata { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!string.Equals(ayar.Value.Kaynak, "Aktif", StringComparison.OrdinalIgnoreCase)) return;
        if (_mssql is null) { log.LogWarning("Komut gönderimi kapalı (ConnectionStrings:Karmobil tanımlı değil)."); return; }
        using var zamanlayici = new PeriodicTimer(Aralik);
        while (await zamanlayici.WaitForNextTickAsync(ct))
        {
            try { await Tur(ct); SonHata = null; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                SonHata = (DateTime.UtcNow, e.Message);
                log.LogWarning(e, "Komut kuyruğu okunamadı.");
            }
        }
    }

    private async Task Tur(CancellationToken ct)
    {
        var cihazlar = oturumlar.Acik(OturumOmru);
        if (cihazlar.Count == 0) return;
        await using var b = new SqlConnection(_mssql);
        await b.OpenAsync(ct);

        // Bekleyen satırlar az (bağlanmayan cihazlarınkiler dahil ~200); süzme burada (SQL Server 2012'de STRING_SPLIT yok).
        var satirlar = new List<(long Id, string Cihaz, string Komut)>();
        await using (var k = new SqlCommand(Bekleyenler, b))
        await using (var r = await k.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                if (r["CIHAZID"] is string c && cihazlar.Contains(c)) satirlar.Add((Convert.ToInt64(r["ID"]), c, r["KOMUT"] as string ?? ""));

        var bilinmeyen = new Dictionary<string, int>();
        foreach (var (id, cihaz, komut) in satirlar)
        {
            if (Yanit.Komut(komut, cihaz) is not { } veri) { bilinmeyen[komut] = bilinmeyen.GetValueOrDefault(komut) + 1; continue; }
            if (!await oturumlar.Gonder(cihaz, veri, OturumOmru, ct)) continue;
            await using var g = new SqlCommand(Gonderildi, b);
            g.Parameters.AddWithValue("@id", id);
            await g.ExecuteNonQueryAsync(ct);
            Interlocked.Increment(ref _gonderilen);
        }
        Bilinmeyen = bilinmeyen;
    }
}
