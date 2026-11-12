using System.Threading.Channels;
using Npgsql;
using NpgsqlTypes;

namespace Karmobil.Gateway.Depo;

/// <summary>
/// Paketleri kuyruktan toplu olarak PostgreSQL'e yazar: ham_paket ve konum COPY ile, cihaz_durum tek UPSERT ile.
/// Veritabanı geçici olarak erişilemezse kuyruk dolana kadar bekletir ve yeniden dener; paket kaybı günlüğe yazılır.
/// </summary>
public sealed class PgDepo(NpgsqlDataSource kaynak, Adres.Adresci adresci, ILogger<PgDepo> log) : BackgroundService
{
    private const int KuyrukBoyu = 200_000, TopluBoy = 2_000;
    private readonly Channel<GelenPaket> _kuyruk = Channel.CreateBounded<GelenPaket>(
        new BoundedChannelOptions(KuyrukBoyu) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public long Yazilan { get; private set; }
    public int Bekleyen => _kuyruk.Reader.Count;
    public DateTime? SonYazma { get; private set; }
    public (DateTime Zaman, string Mesaj)? SonHata { get; private set; }

    public void Ekle(GelenPaket p)
    {
        if (!_kuyruk.Writer.TryWrite(p)) log.LogWarning("Kuyruk dolu, paket atıldı: {Cihaz} {Kod}", p.Paket.CihazId, p.Paket.Kod);
    }

    /// <summary>Geri oynatmada: kuyruk boşalana kadar bekler.</summary>
    public async Task BosalmasiniBekle(CancellationToken ct)
    {
        while (_kuyruk.Reader.Count > 0 && !ct.IsCancellationRequested) await Task.Delay(100, ct);
        await Task.Delay(300, ct);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var sonBolum = DateOnly.MinValue;
        var toplu = new List<GelenPaket>(TopluBoy);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var bugun = DateOnly.FromDateTime(DateTime.UtcNow);
                if (bugun != sonBolum) { await BolumleriHazirla(bugun, ct); sonBolum = bugun; }

                if (toplu.Count == 0)
                {
                    if (!await _kuyruk.Reader.WaitToReadAsync(ct)) break;
                    await Task.Delay(250, ct); // kısa süre topla
                    while (toplu.Count < TopluBoy && _kuyruk.Reader.TryRead(out var p)) toplu.Add(p);
                }
                await Yaz(toplu, ct);
                Yazilan += toplu.Count;
                SonYazma = DateTime.UtcNow;
                toplu.Clear();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                SonHata = (DateTime.UtcNow, e.Message);
                log.LogError(e, "Veritabanına yazılamadı ({Adet} paket bekliyor), 5 sn sonra yeniden denenecek.", toplu.Count + _kuyruk.Reader.Count);
                await Task.Delay(5000, ct);
            }
        }
    }

    /// <summary>Açılışta cihazların son konumları (AT türetmesi için).</summary>
    public async Task<List<(string Cihaz, Protokol.KonumVerisi Konum)>> SonKonumlar(CancellationToken ct)
    {
        var liste = new List<(string, Protokol.KonumVerisi)>();
        await using var cmd = kaynak.CreateCommand("SELECT cihaz_id, boylam, enlem, coalesce(hiz,0), konum_tarih, coalesce(yon,0), coalesce(uydu,0), coalesce(km,0), coalesce(kontak,false) FROM cihaz_durum WHERE konum_tarih IS NOT NULL");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add((r.GetString(0), new Protokol.KonumVerisi(r.GetDouble(1), r.GetDouble(2), r.GetInt16(3) / Protokol.KonumVerisi.KnotKmS,
                DateTime.SpecifyKind(r.GetDateTime(4), DateTimeKind.Utc), r.GetInt16(5), r.GetInt16(6), r.GetDouble(7), null, r.GetBoolean(8))));
        return liste;
    }

    private async Task BolumleriHazirla(DateOnly bugun, CancellationToken ct)
    {
        await using var cmd = kaynak.CreateCommand("SELECT bolum_hazirla(@a::date), bolum_hazirla(@b::date), bolum_hazirla(@c::date)");
        var ay = new DateOnly(bugun.Year, bugun.Month, 1);
        cmd.Parameters.AddWithValue("a", ay.AddMonths(-1));
        cmd.Parameters.AddWithValue("b", ay);
        cmd.Parameters.AddWithValue("c", ay.AddMonths(1));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // konum.adres ve cihaz_durum.adres kolonları (sema.sql) eklenmişse adres yazılır; eklenince yeniden başlatmadan
    // devreye girsin diye 10 dakikada bir yeniden bakılır.
    private bool _adresKolonu;
    private DateTime _adresKontrol = DateTime.MinValue;

    public bool AdresYaziliyor => _adresKolonu && adresci.Hazir;

    private async Task<bool> AdresKolonu(NpgsqlConnection bag, CancellationToken ct)
    {
        if (DateTime.UtcNow < _adresKontrol) return _adresKolonu;
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'adres' AND table_name IN ('konum', 'cihaz_durum')", bag);
        _adresKolonu = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) == 2;
        _adresKontrol = DateTime.UtcNow.AddMinutes(10);
        return _adresKolonu;
    }

    private async Task Yaz(List<GelenPaket> toplu, CancellationToken ct)
    {
        await using var bag = await kaynak.OpenConnectionAsync(ct);
        var adresli = await AdresKolonu(bag, ct);
        await using var tx = await bag.BeginTransactionAsync(ct);

        await using (var ham = await bag.BeginBinaryImportAsync(
            "COPY ham_paket (alindi, proto, kaynak_ip, kaynak_port, kod, sira, cihaz_id, veri) FROM STDIN (FORMAT BINARY)", ct))
        {
            foreach (var g in toplu)
            {
                if (g.Paket.Turetilmis) continue; // ham hali zaten AT paketi olarak yazıldı
                await ham.StartRowAsync(ct);
                await ham.WriteAsync(g.AlindiUtc, NpgsqlDbType.TimestampTz, ct);
                await ham.WriteAsync(g.Proto, NpgsqlDbType.Char, ct);
                await Bos(ham, g.Ip, NpgsqlDbType.Inet, ct);
                await ham.WriteAsync(g.Port, NpgsqlDbType.Integer, ct);
                await ham.WriteAsync(g.Paket.Kod, NpgsqlDbType.Text, ct);
                await Bos(ham, g.Paket.Sira, NpgsqlDbType.Integer, ct);
                await ham.WriteAsync(g.Paket.CihazId, NpgsqlDbType.Text, ct);
                await ham.WriteAsync(g.Paket.Ham.Replace('\0', ' '), NpgsqlDbType.Text, ct);
            }
            await ham.CompleteAsync(ct);
        }

        var konumlar = toplu.Where(g => g.Paket.Konum is not null).ToList();
        if (konumlar.Count > 0)
        {
            await using var kc = await bag.BeginBinaryImportAsync(
                $"COPY konum (cihaz_id, tarih, alindi, rapor_kodu, sira, enlem, boylam, hiz, hiz_knot, yon, uydu, km, yukseklik, kontak, ip, durum, alarm{(adresli ? ", adres" : "")}) FROM STDIN (FORMAT BINARY)", ct);
            foreach (var g in konumlar)
            {
                var k = g.Paket.Konum!;
                await kc.StartRowAsync(ct);
                await kc.WriteAsync(g.Paket.CihazId, NpgsqlDbType.Text, ct);
                await kc.WriteAsync(k.TarihUtc, NpgsqlDbType.TimestampTz, ct);
                await kc.WriteAsync(g.AlindiUtc, NpgsqlDbType.TimestampTz, ct);
                await kc.WriteAsync(g.Paket.Kod, NpgsqlDbType.Text, ct);
                await Bos(kc, g.Paket.Sira, NpgsqlDbType.Integer, ct);
                await kc.WriteAsync(k.Enlem, NpgsqlDbType.Double, ct);
                await kc.WriteAsync(k.Boylam, NpgsqlDbType.Double, ct);
                await kc.WriteAsync((short)Math.Clamp(k.HizKmS, 0, short.MaxValue), NpgsqlDbType.Smallint, ct);
                await kc.WriteAsync((float)k.HizKnot, NpgsqlDbType.Real, ct);
                await kc.WriteAsync(k.YonDerece, NpgsqlDbType.Smallint, ct);
                await kc.WriteAsync((short)k.Uydu, NpgsqlDbType.Smallint, ct);
                await kc.WriteAsync(k.Km, NpgsqlDbType.Double, ct);
                await Bos(kc, k.Yukseklik is null ? null : (float?)k.Yukseklik, NpgsqlDbType.Real, ct);
                await kc.WriteAsync(k.Kontak, NpgsqlDbType.Boolean, ct);
                await Bos(kc, g.Ip, NpgsqlDbType.Inet, ct);
                await Bos(kc, g.Paket.Durum, NpgsqlDbType.Text, ct);
                await Bos(kc, g.Paket.Alarm, NpgsqlDbType.Text, ct);
                if (adresli) await Bos(kc, adresci.Bul(k.Enlem, k.Boylam), NpgsqlDbType.Text, ct);
            }
            await kc.CompleteAsync(ct);
        }

        await DurumGuncelle(bag, toplu, adresli, ct);
        await tx.CommitAsync(ct);
    }

    // Her cihaz için toplu içindeki en son bilgi tek satırda birleştirilir; konum yalnız daha yeniyse ilerler.
    private static readonly string DurumSql = DurumSqlAdressiz
        .Replace("aku, guncellendi)", "aku, adres, guncellendi)").Replace("@aku)", "@aku, @adres)")
        .Replace("gsm = COALESCE", "adres = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.adres ELSE d.adres END, gsm = COALESCE");

    private const string DurumSqlAdressiz = """
        INSERT INTO cihaz_durum AS d (cihaz_id, son_sinyal, proto, ip, port, son_kod, konum_tarih, enlem, boylam, hiz, yon, kontak, km, uydu, gsm, imsi, model, surum, aku, guncellendi)
        SELECT * , now() FROM unnest(@cihaz, @sinyal, @proto, @ip, @port, @kod, @ktarih, @enlem, @boylam, @hiz, @yon, @kontak, @km, @uydu, @gsm, @imsi, @model, @surum, @aku)
        ON CONFLICT (cihaz_id) DO UPDATE SET
            son_sinyal = GREATEST(d.son_sinyal, EXCLUDED.son_sinyal),
            proto = EXCLUDED.proto, ip = EXCLUDED.ip, port = EXCLUDED.port, son_kod = EXCLUDED.son_kod,
            konum_tarih = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.konum_tarih ELSE d.konum_tarih END,
            enlem  = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.enlem  ELSE d.enlem  END,
            boylam = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.boylam ELSE d.boylam END,
            hiz    = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.hiz    ELSE d.hiz    END,
            yon    = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.yon    ELSE d.yon    END,
            kontak = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.kontak ELSE d.kontak END,
            km     = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.km     ELSE d.km     END,
            uydu   = CASE WHEN EXCLUDED.konum_tarih > d.konum_tarih OR d.konum_tarih IS NULL THEN EXCLUDED.uydu   ELSE d.uydu   END,
            gsm = COALESCE(EXCLUDED.gsm, d.gsm), imsi = COALESCE(EXCLUDED.imsi, d.imsi),
            model = COALESCE(EXCLUDED.model, d.model), surum = COALESCE(EXCLUDED.surum, d.surum), aku = COALESCE(EXCLUDED.aku, d.aku),
            guncellendi = now()
        """;

    // Cihaz başına son konum paketinin kontağı (kontak süzgeci için; açılışta bilinmez, ilk paket konumu ilerletir).
    private readonly Dictionary<string, bool> _sonKontak = [];

    private async Task DurumGuncelle(NpgsqlConnection bag, List<GelenPaket> toplu, bool adresli, CancellationToken ct)
    {
        var durum = new Dictionary<string, Durum>();
        foreach (var g in toplu)
        {
            var p = g.Paket;
            if (p.Turetilmis) continue; // son durum yalnız cihazdan gelen paketlerle ilerler
            if (!durum.TryGetValue(p.CihazId, out var d)) durum[p.CihazId] = d = new Durum();
            d.Sinyal = g.AlindiUtc > d.Sinyal ? g.AlindiUtc : d.Sinyal;
            d.Proto = g.Proto; d.Ip = g.Ip; d.Port = g.Port; d.Kod = p.Kod;
            if (p.Konum is { } k && (d.Konum is null || k.TarihUtc >= d.Konum.TarihUtc))
            {
                // Kontak kapalı park kayması son konumu oynatmasın (eski clients gibi; bkz. KontakSuzgeci).
                var suzulur = Protokol.KontakSuzgeci.Suzulur(p.Kod, k.Kontak, _sonKontak.TryGetValue(p.CihazId, out var sk) ? sk : null);
                _sonKontak[p.CihazId] = k.Kontak;
                if (!suzulur) d.Konum = k;
            }
            switch (p.Kod)
            {
                case "VN" when p.Alanlar.Length > 0: d.Gsm = p.Alanlar[0].Trim(); break;
                case "VA" when p.Alanlar.Length > 0: d.Imsi = p.Alanlar[0].Trim(); break;
                case "VV" when p.Alanlar.Length > 1: d.Model = p.Alanlar[0].Trim(); d.Surum = p.Alanlar[1].Trim(); break;
                case "GB": d.Aku = string.Join('|', p.Alanlar); break;
            }
        }

        var l = durum.ToList();
        await using var cmd = new NpgsqlCommand(adresli ? DurumSql : DurumSqlAdressiz, bag);
        cmd.Parameters.Add(Dizi("cihaz", l.Select(x => x.Key), NpgsqlDbType.Text));
        cmd.Parameters.Add(Dizi("sinyal", l.Select(x => x.Value.Sinyal), NpgsqlDbType.TimestampTz));
        cmd.Parameters.Add(Dizi("proto", l.Select(x => x.Value.Proto), NpgsqlDbType.Char));
        cmd.Parameters.Add(Dizi("ip", l.Select(x => x.Value.Ip), NpgsqlDbType.Inet));
        cmd.Parameters.Add(Dizi("port", l.Select(x => x.Value.Port), NpgsqlDbType.Integer));
        cmd.Parameters.Add(Dizi("kod", l.Select(x => x.Value.Kod), NpgsqlDbType.Text));
        cmd.Parameters.Add(Dizi("ktarih", l.Select(x => x.Value.Konum?.TarihUtc), NpgsqlDbType.TimestampTz));
        cmd.Parameters.Add(Dizi("enlem", l.Select(x => x.Value.Konum?.Enlem), NpgsqlDbType.Double));
        cmd.Parameters.Add(Dizi("boylam", l.Select(x => x.Value.Konum?.Boylam), NpgsqlDbType.Double));
        cmd.Parameters.Add(Dizi("hiz", l.Select(x => x.Value.Konum is { } k ? (short?)Math.Clamp(k.HizKmS, 0, short.MaxValue) : null), NpgsqlDbType.Smallint));
        cmd.Parameters.Add(Dizi("yon", l.Select(x => x.Value.Konum?.YonDerece), NpgsqlDbType.Smallint));
        cmd.Parameters.Add(Dizi("kontak", l.Select(x => x.Value.Konum?.Kontak), NpgsqlDbType.Boolean));
        cmd.Parameters.Add(Dizi("km", l.Select(x => x.Value.Konum?.Km), NpgsqlDbType.Double));
        cmd.Parameters.Add(Dizi("uydu", l.Select(x => x.Value.Konum is { } k ? (short?)k.Uydu : null), NpgsqlDbType.Smallint));
        cmd.Parameters.Add(Dizi("gsm", l.Select(x => x.Value.Gsm), NpgsqlDbType.Text));
        cmd.Parameters.Add(Dizi("imsi", l.Select(x => x.Value.Imsi), NpgsqlDbType.Text));
        cmd.Parameters.Add(Dizi("model", l.Select(x => x.Value.Model), NpgsqlDbType.Text));
        cmd.Parameters.Add(Dizi("surum", l.Select(x => x.Value.Surum), NpgsqlDbType.Text));
        cmd.Parameters.Add(Dizi("aku", l.Select(x => x.Value.Aku), NpgsqlDbType.Text));
        if (adresli) cmd.Parameters.Add(Dizi("adres", l.Select(x => x.Value.Konum is { } k ? adresci.Bul(k.Enlem, k.Boylam) : null), NpgsqlDbType.Text));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static NpgsqlParameter Dizi<T>(string ad, IEnumerable<T> degerler, NpgsqlDbType tur) =>
        new(ad, NpgsqlDbType.Array | tur) { Value = degerler.Select(v => (object?)v ?? DBNull.Value).ToArray() };

    private static Task Bos<T>(NpgsqlBinaryImporter imp, T? deger, NpgsqlDbType tur, CancellationToken ct) =>
        deger is null ? imp.WriteNullAsync(ct) : imp.WriteAsync(deger, tur, ct);

    private sealed class Durum
    {
        public DateTime Sinyal;
        public string Proto = "";
        public System.Net.IPAddress? Ip;
        public int Port;
        public string Kod = "";
        public Protokol.KonumVerisi? Konum;
        public string? Gsm, Imsi, Model, Surum, Aku;
    }
}
