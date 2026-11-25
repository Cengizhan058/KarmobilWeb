namespace Karmobil.Gateway.Kaynak;

/// <summary>
/// Geçişten sonra (Gateway:EskiVeri = Postgres) eski clients tablosunun son durum alanlarını cihaz_durum'dan 15 saniyede bir
/// günceller; eskide bunları Delphi ve konumlar tetikleyicisi yazıyordu (EskiVeri.ClientsEsitle). MSSQL modunda çalışmaz.
/// </summary>
public sealed class ClientsEsitleyici(EskiVeri eski, ILogger<ClientsEsitleyici> log) : BackgroundService
{
    private static readonly TimeSpan Aralik = TimeSpan.FromSeconds(15);

    public DateTime? SonCalisma { get; private set; }
    public int SonGuncellenen { get; private set; }
    public (DateTime Zaman, string Mesaj)? SonHata { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!eski.Postgres || !eski.Tanimli) return;
        log.LogInformation("clients son durum eşitlemesi açık ({Aralik} sn).", Aralik.TotalSeconds);
        using var zamanlayici = new PeriodicTimer(Aralik);
        do
        {
            try
            {
                SonGuncellenen = await eski.ClientsEsitle(ct);
                SonCalisma = DateTime.UtcNow;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                SonHata = (DateTime.UtcNow, e.Message);
                log.LogWarning(e, "clients eşitlemesi başarısız.");
            }
        } while (await zamanlayici.WaitForNextTickAsync(ct));
    }
}
