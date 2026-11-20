using Karmobil.Gateway.Protokol;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// Aktif dinlemede Delphi'nin komut kuyruğu işinin karşılığı: MSSQL cihazkomut'ta STATUS = 0 olan satırları, oturumu açık
/// cihazlara gönderir ve STATUS = 1 yapar (Delphi gibi; TARIH değişmez). Oturumu olmayan cihazın satırı bekler.
/// Biçimi bilinen komutlar Yanit.Komut'ta; bilinmeyenler gönderilmez, beklemede kalır ve izlemede sayılır.
/// Ayrıca eski SQL Agent `fix` işindeki uyandir yordamının karşılığı (30 dk'da bir): aktif araçlardan kontağı açık,
/// son 5 dk içinde paket gelmiş ama son konumu 3 dk'dan eski olanlara SK (anlık konum) gönderir. Eskisi cihazkomut'taki
/// SK satırını STATUS = 0 yapıyordu (Delphi de gönderiyordu); burada doğrudan gönderilir, MSSQL'e yazılmaz.
/// </summary>
public sealed class KomutGonderici(IOptions<GatewayAyarlari> ayar, IConfiguration yapilandirma, Oturumlar oturumlar, PaketIsleyici isleyici,
    ILogger<KomutGonderici> log) : BackgroundService
{
    private static readonly TimeSpan Aralik = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan UyandirAraligi = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan UyandirKonumYasi = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan UyandirSinyalYasi = TimeSpan.FromMinutes(5);
    // Bundan uzun süredir paket gelmeyen cihazın adresi geçersiz sayılır (NAT eşlemesi düşmüş olabilir).
    private static readonly TimeSpan OturumOmru = TimeSpan.FromMinutes(10);

    private const string Bekleyenler = """
        SELECT ID, LTRIM(RTRIM(CIHAZID)) AS CIHAZID, LTRIM(RTRIM(KOMUT)) AS KOMUT, NUM1, NUM2, NUM3, NUM4
        FROM cihazkomut WITH (NOLOCK)
        WHERE STATUS = 0
        """;

    private const string Gonderildi = "UPDATE cihazkomut SET STATUS = 1 WHERE ID = @id AND STATUS = 0";

    private const string AktifAraclar = "SELECT LTRIM(RTRIM(CIHAZID)) AS CIHAZID FROM clients WITH (NOLOCK) WHERE STATUS = 1";

    private readonly string? _mssql = yapilandirma.GetConnectionString("Karmobil");
    private long _gonderilen, _uyandirilan;
    private DateTime _sonUyandir = DateTime.UtcNow;

    public bool Etkin => _mssql is not null && string.Equals(ayar.Value.Kaynak, "Aktif", StringComparison.OrdinalIgnoreCase);
    public long Gonderilen => Interlocked.Read(ref _gonderilen);
    public long Uyandirilan => Interlocked.Read(ref _uyandirilan);
    public DateTime? SonUyandirUtc { get; private set; }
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
            try
            {
                await Tur(ct);
                if (DateTime.UtcNow - _sonUyandir >= UyandirAraligi) { _sonUyandir = DateTime.UtcNow; await Uyandir(ct); }
                SonHata = null;
            }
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
        var satirlar = new List<(long Id, string Cihaz, string Komut, double[] Num)>();
        await using (var k = new SqlCommand(Bekleyenler, b))
        await using (var r = await k.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                if (r["CIHAZID"] is string c && cihazlar.Contains(c))
                    satirlar.Add((Convert.ToInt64(r["ID"]), c, r["KOMUT"] as string ?? "",
                        [Sayi(r["NUM1"]), Sayi(r["NUM2"]), Sayi(r["NUM3"]), Sayi(r["NUM4"])]));

        var bilinmeyen = new Dictionary<string, int>();
        foreach (var (id, cihaz, komut, n) in satirlar)
        {
            if (Yanit.Komut(komut, cihaz, n[0], n[1], n[2], n[3]) is not { } veri) { bilinmeyen[komut] = bilinmeyen.GetValueOrDefault(komut) + 1; continue; }
            if (!await oturumlar.Gonder(cihaz, veri, OturumOmru, ct)) continue;
            await using var g = new SqlCommand(Gonderildi, b);
            g.Parameters.AddWithValue("@id", id);
            await g.ExecuteNonQueryAsync(ct);
            Interlocked.Increment(ref _gonderilen);
        }
        Bilinmeyen = bilinmeyen;
    }

    private static double Sayi(object o) => o is DBNull or null ? 0 : Convert.ToDouble(o);

    private async Task Uyandir(CancellationToken ct)
    {
        var simdi = DateTime.UtcNow;
        var adaylar = isleyici.KontagiAcik()
            .Where(x => x.KonumUtc is not { } t || simdi - t > UyandirKonumYasi)
            .Select(x => x.Cihaz).ToList();
        if (adaylar.Count == 0) { SonUyandirUtc = simdi; return; }

        var aktif = new HashSet<string>();
        await using (var b = new SqlConnection(_mssql))
        {
            await b.OpenAsync(ct);
            await using var k = new SqlCommand(AktifAraclar, b);
            await using var r = await k.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) if (r["CIHAZID"] is string c) aktif.Add(c);
        }

        var n = 0;
        foreach (var cihaz in adaylar.Where(aktif.Contains))
            if (Yanit.Komut("SK", cihaz) is { } veri && await oturumlar.Gonder(cihaz, veri, UyandirSinyalYasi, ct)) n++;
        Interlocked.Add(ref _uyandirilan, n);
        SonUyandirUtc = simdi;
        if (n > 0) log.LogInformation("Uyandırma: {Adet} araca SK gönderildi.", n);
    }
}
