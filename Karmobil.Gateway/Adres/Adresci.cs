using System.Diagnostics;
using Karmobil.Gateway.Kaynak;
using Microsoft.Extensions.Options;

namespace Karmobil.Gateway.Adres;

/// <summary>
/// Konumların adres metni (eski konumlar.KONUM karşılığı). Harita açılışta arka planda yüklenir (~2 sn, ~200 MB);
/// yüklenene kadar ya da dosya yoksa adres boş kalır. Dosya: Gateway:AdresHaritasi (varsayılan uygulama klasöründe
/// Map\default.map; eski gateway'in Map klasörü olduğu gibi kopyalanır).
/// </summary>
public sealed class Adresci(IOptions<GatewayAyarlari> ayar, ILogger<Adresci> log) : BackgroundService
{
    private AdresHaritasi? _harita;

    public bool Hazir => _harita is not null;
    // Eski ayarlarda Windows ayracı (Map\default.map) olabilir; Linux'ta da çalışsın.
    public string Dosya { get; } = Path.GetFullPath(ayar.Value.AdresHaritasi.Replace('\\', '/'), AppContext.BaseDirectory);
    public string? Hata { get; private set; }
    public int KayitSayisi => _harita?.KayitSayisi ?? 0;

    public string? Bul(double enlem, double boylam) => _harita?.Bul(enlem, boylam)?.Adres;

    protected override Task ExecuteAsync(CancellationToken ct) => Task.Run(() =>
    {
        if (!File.Exists(Dosya))
        {
            Hata = "Harita dosyası yok";
            log.LogWarning("Adres haritası bulunamadı ({Dosya}); konumlar adressiz yazılacak.", Dosya);
            return;
        }
        try
        {
            var sw = Stopwatch.StartNew();
            _harita = AdresHaritasi.Yukle(Dosya);
            log.LogInformation("Adres haritası yüklendi: {Kayit} yol parçası, {Adres} adres, {Sure} ms.", _harita.KayitSayisi, _harita.AdresSayisi, sw.ElapsedMilliseconds);
        }
        catch (Exception e)
        {
            Hata = e.Message;
            log.LogError(e, "Adres haritası yüklenemedi ({Dosya}).", Dosya);
        }
    }, ct);
}
