using Karmobil.Gateway.Depo;
using Karmobil.Gateway.Kaynak;
using Npgsql;

// Karmobil gateway. Kullanım:
//   Karmobil.Gateway.exe                   servis / konsol: ayarlardaki kaynaktan (Pasif) dinler, PostgreSQL'e yazar
//   Karmobil.Gateway.exe oynat <kayit.etl> netsh trace kaydını işleyip PostgreSQL'e yazar (geri oynatma testi)
// Bağlantı: ConnectionStrings:Postgres (geliştirmede user-secrets, sunucuda ortam değişkeni ConnectionStrings__Postgres).

var oynat = args.Length >= 2 && args[0] == "oynat" ? args[1] : null;

var builder = Host.CreateApplicationBuilder(oynat is null ? args : []);
builder.Services.AddWindowsService(o => o.ServiceName = "KarmobilGateway");
builder.Services.Configure<GatewayAyarlari>(builder.Configuration.GetSection("Gateway"));

var baglanti = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres tanımlı değil.");
builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(baglanti) { Name = "KarmobilGateway" }.Build());
builder.Services.AddSingleton<PgDepo>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PgDepo>());
builder.Services.AddSingleton<PaketIsleyici>();
if (oynat is null && OperatingSystem.IsWindows()) builder.Services.AddHostedService<PasifDinleyici>();

using var host = builder.Build();

if (oynat is null)
{
    await host.RunAsync();
    return;
}

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException(".etl geri oynatma yalnız Windows'ta.");
await host.StartAsync();
var isleyici = host.Services.GetRequiredService<PaketIsleyici>();
var depo = host.Services.GetRequiredService<PgDepo>();
var port = builder.Configuration.GetValue("Gateway:Port", 6080);
var (olay, islenen) = EtlOynatici.Oynat(oynat, port, isleyici);
await depo.BosalmasiniBekle(CancellationToken.None);
Console.WriteLine($"Olay: {EtlOynatici.Bicim(olay)}, port {port} parçası: {EtlOynatici.Bicim(islenen)}, " +
                  $"paket: {EtlOynatici.Bicim(isleyici.PaketSayisi)}, geçersiz UDP: {isleyici.GecersizSayisi}, yazılan: {EtlOynatici.Bicim(depo.Yazilan)}");
await host.StopAsync();
