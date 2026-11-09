using Karmobil.Gateway.Depo;
using Karmobil.Gateway.Izleme;
using Karmobil.Gateway.Kaynak;
using Npgsql;

// Karmobil gateway. Kullanım:
//   Karmobil.Gateway.exe                   servis / konsol: ayarlardaki kaynaktan (Pasif) dinler, PostgreSQL'e yazar;
//                                          izleme sayfası Gateway:IzlemeAdresi (varsayılan http://0.0.0.0:8090, yalnız iç ağ)
//   Karmobil.Gateway.exe oynat <kayit.etl> netsh trace kaydını işleyip PostgreSQL'e yazar (geri oynatma testi)
// Bağlantı: ConnectionStrings:Postgres (geliştirmede user-secrets, sunucuda appsettings.Production.json).

var oynat = args.Length >= 2 && args[0] == "oynat" ? args[1] : null;

var builder = WebApplication.CreateBuilder(oynat is null ? args : []);
builder.Services.AddWindowsService(o => o.ServiceName = "KarmobilGateway");
builder.Services.Configure<GatewayAyarlari>(builder.Configuration.GetSection("Gateway"));
builder.WebHost.UseUrls(oynat is null ? builder.Configuration["Gateway:IzlemeAdresi"] ?? "http://0.0.0.0:8090" : "http://127.0.0.1:0");

var baglanti = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres tanımlı değil.");
builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(baglanti) { Name = "KarmobilGateway" }.Build());
builder.Services.AddSingleton<PgDepo>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PgDepo>());
builder.Services.AddSingleton<Izleyici>();
builder.Services.AddSingleton<PaketIsleyici>();
if (oynat is null && OperatingSystem.IsWindows()) builder.Services.AddHostedService<PasifDinleyici>();

var app = builder.Build();
app.MapIzleme();

if (oynat is null)
{
    await app.RunAsync();
    return;
}

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException(".etl geri oynatma yalnız Windows'ta.");
await app.StartAsync();
var isleyici = app.Services.GetRequiredService<PaketIsleyici>();
var depo = app.Services.GetRequiredService<PgDepo>();
var port = builder.Configuration.GetValue("Gateway:Port", 6080);
var (olay, islenen) = EtlOynatici.Oynat(oynat, port, isleyici);
await depo.BosalmasiniBekle(CancellationToken.None);
Console.WriteLine($"Olay: {EtlOynatici.Bicim(olay)}, port {port} parçası: {EtlOynatici.Bicim(islenen)}, " +
                  $"paket: {EtlOynatici.Bicim(isleyici.PaketSayisi)}, geçersiz UDP: {isleyici.GecersizSayisi}, yazılan: {EtlOynatici.Bicim(depo.Yazilan)}");
await app.StopAsync();
