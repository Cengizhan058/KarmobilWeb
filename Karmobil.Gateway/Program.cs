using Karmobil.Gateway.Alarm;
using Karmobil.Gateway.Depo;
using Karmobil.Gateway.Izleme;
using Karmobil.Gateway.Kaynak;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

// Karmobil gateway. Kullanım:
//   Karmobil.Gateway.exe                   servis / konsol: ayarlardaki kaynaktan (Pasif / Aktif) dinler, PostgreSQL'e yazar;
//                                          izleme sayfası Gateway:IzlemeAdresi (varsayılan http://0.0.0.0:8090, yalnız iç ağ)
//   Karmobil.Gateway.exe oynat <kayit.etl> netsh trace kaydını işleyip PostgreSQL'e yazar (geri oynatma testi)
//   Karmobil.Gateway.exe alarm-dene <t1> <t2> aralığın konumlarıyla üretilecek alarmları listeler (yazmaz; saatler UTC)
// Bağlantı: ConnectionStrings:Postgres (geliştirmede user-secrets, sunucuda appsettings.Production.json).
// Eski tablolar (komut kuyruğu, alarm ayarları ve alıcılar): Gateway:EskiVeri = MsSql (ConnectionStrings:Karmobil, geçişe kadar)
// ya da Postgres (aynı PostgreSQL'in eski şeması). Tanımlı değilse komut gönderimi ve alarm servisi çalışmaz.
// Windows'ta Windows servisi, Linux'ta systemd servisi olarak çalışır.

var oynat = args.Length >= 2 && args[0] == "oynat" ? args[1] : null;
var alarmDene = args.Length >= 3 && args[0] == "alarm-dene";

var builder = WebApplication.CreateBuilder(oynat is null && !alarmDene ? args : []);
builder.Services.AddWindowsService(o => o.ServiceName = "KarmobilGateway");
builder.Services.AddSystemd();
builder.Services.Configure<GatewayAyarlari>(builder.Configuration.GetSection("Gateway"));
builder.WebHost.UseUrls(oynat is null ? builder.Configuration["Gateway:IzlemeAdresi"] ?? "http://0.0.0.0:8090" : "http://127.0.0.1:0");

var baglanti = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres tanımlı değil.");
builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(baglanti) { Name = "KarmobilGateway" }.Build());
builder.Services.AddSingleton<Karmobil.Gateway.Adres.Adresci>().AddHostedService(sp => sp.GetRequiredService<Karmobil.Gateway.Adres.Adresci>());
builder.Services.AddSingleton<PgDepo>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PgDepo>());
builder.Services.AddSingleton<Izleyici>();
builder.Services.AddSingleton<PaketIsleyici>();
builder.Services.AddSingleton<Oturumlar>();
builder.Services.AddSingleton<EskiVeri>();
if (oynat is null && OperatingSystem.IsWindows()) builder.Services.AddHostedService<PasifDinleyici>();
if (oynat is null)
{
    builder.Services.AddSingleton<AktifDinleyici>().AddHostedService(sp => sp.GetRequiredService<AktifDinleyici>());
    builder.Services.AddSingleton<KomutGonderici>().AddHostedService(sp => sp.GetRequiredService<KomutGonderici>());
    builder.Services.AddSingleton<ClientsEsitleyici>().AddHostedService(sp => sp.GetRequiredService<ClientsEsitleyici>());
}
builder.Services.AddSingleton<AlarmIzleyici>();
if (oynat is null) builder.Services.AddHostedService(sp => sp.GetRequiredService<AlarmIzleyici>());

if (alarmDene)
{
    var a = new AlarmIzleyici(new NpgsqlDataSourceBuilder(baglanti).Build(), new EskiVeri(builder.Configuration, NullLogger<EskiVeri>.Instance),
        builder.Configuration, NullLogger<AlarmIzleyici>.Instance);
    var bas = DateTime.Parse(args[1], null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
    var bit = DateTime.Parse(args[2], null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
    foreach (var x in await a.Dene(bas, bit, CancellationToken.None))
        Console.WriteLine($"{x.Tarih.ToLocalTime():yyyy-MM-dd HH:mm:ss}|{a.Plaka(x.CihazId)}|{x.Kod}|{x.Baslik}|{x.Konum.Hiz}|{x.Konum.Kontak}");
    return;
}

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
