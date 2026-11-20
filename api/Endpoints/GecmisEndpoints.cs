using System.Globalization;
using System.Text.RegularExpressions;
using Karmobil.Api.Auth;
using Karmobil.Api.Data;
using Karmobil.Api.Models;

namespace Karmobil.Api.Endpoints;

/// <summary>
/// Geçmiş izleme (eski: reports005g9.js report_past + data/_raporKonum.asp).
/// Saklı yordam aynen kullanılır; satır yorumlama kuralları _raporKonum.asp'den taşındı.
/// "Park halindeki konumları grupla" artık arayüzde yapılır; API duraklamaları ayrıca döner.
/// </summary>
public static class GecmisEndpoints
{
    // Eski form: tarih aralığı 1 aydan fazla olamaz (fark > 32 gün hata).
    private const int AzamiGun = 32;
    private static readonly Regex KontrolKarakteri = new("[\u0080-\u009F​-‏﻿]", RegexOptions.Compiled);

    public static void MapGecmis(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/gecmis", async (
            int aracId, DateTime baslangic, DateTime bitis, bool? poi,
            HttpContext http, OturumServisi oturum, SqlDb db, PgDb pg, CancellationToken ct) =>
        {
            var k = await oturum.KullaniciAlAsync(http.User, ct);
            if (k is null) return Results.Unauthorized();
            if (!k.Raporlar) return Results.Json(new { error = "Rapor yetkiniz yok." }, statusCode: StatusCodes.Status403Forbidden);

            if (bitis <= baslangic) return Results.BadRequest(new { error = "Bitiş, başlangıçtan sonra olmalı." });
            if ((bitis - baslangic).TotalDays > AzamiGun) return Results.BadRequest(new { error = "Tarih aralığı 1 aydan fazla olamaz." });

            var gecmis = await HesaplaAsync(k, aracId, baslangic, bitis, poi == true, db, pg, ct);
            return gecmis is null ? Results.NotFound(new { error = "Araç bulunamadı." }) : Results.Ok(gecmis);
        })
        .WithTags("Geçmiş")
        .RequireAuthorization();
    }

    /// <summary>Aracın geçmişi (yeni arayüz ve mobil uygulamanın eski geçmiş adresi ortak). Araç kullanıcının değilse null.</summary>
    internal static async Task<GecmisDto?> HesaplaAsync(
        OturumKullanici k, int aracId, DateTime baslangic, DateTime bitis, bool poi, SqlDb db, PgDb pg, CancellationToken ct)
    {
        // Yordam aracın kullanıcıya ait olduğunu denetlemiyor; burada denetlenir.
        var arac = await db.TekSatirAsync(Sql.AracDetay, new Dictionary<string, object?> { ["aracId"] = aracId, ["kullaniciId"] = k.Id }, ct);
        if (arac is null) return null;
        var cihazId = (arac["CIHAZID"] as string ?? "").Trim();

        var p = new Dictionary<string, object?>
        {
            ["cihazId"] = cihazId,
            ["t1"] = baslangic.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["t2"] = bitis.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["kullaniciId"] = k.Id,
        };

        var yordam = poi ? Sql.GecmisKonumlarPoi : Sql.GecmisKonumlar;
        // Toplam mesafe: yeni gateway kapsıyorsa PostgreSQL'den (sayaç farkı), değilse dbo.mesafeHesapla.
        var mesafe = await PgOzet.AralikMesafeAsync(pg, cihazId, baslangic, bitis, ct)
            ?? await db.TekDegerAsync<object>(Sql.AralikMesafe, p, ct);

        // Yeni gateway'in kapsadığı aralıkta noktalar PostgreSQL'den (doğru GPS saati); eski satırlar adres/sürücü/ısı/kadran için.
        List<Dictionary<string, object?>>? satirlar = null;
        if (pg.Baslangic is { } yeniBaslangic && baslangic >= yeniBaslangic && pg.Kullanilabilir)
        {
            var pGenis = new Dictionary<string, object?>(p) { ["t2"] = bitis.AddMinutes(5).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
            var eski = await db.SorguAsync(yordam, pGenis, ct);
            satirlar = (await PgGecmis.OkuAsync(pg, cihazId, baslangic, bitis, eski, ct))?
                .OrderBy(s => (DateTime)s["TARIH"]!).ThenBy(s => Convert.ToInt64(s["ID"], CultureInfo.InvariantCulture)).ToList();
        }
        if (satirlar is null)
        {
            // Yordam yalnız TARIH'e göre sıralar; aynı saniyedeki kayıtlar veritabanına giriş sırasıyla (ID) dizilir.
            satirlar = (await db.SorguAsync(yordam, p, ct))
                .OrderBy(s => (DateTime)s["TARIH"]!).ThenBy(s => Convert.ToInt64(s["ID"], CultureInfo.InvariantCulture)).ToList();
            var kayitli = (await db.SorguAsync(Sql.GecmisKayitliIdler, p, ct)).Select(s => Convert.ToInt64(s["ID"], CultureInfo.InvariantCulture)).ToHashSet();
            satirlar = SirayaKoy(satirlar, kayitli);
        }

        var noktalar = new List<GecmisNoktaDto>(satirlar.Count);
        var suruculer = new Dictionary<string, string?>();
        string? surucu = null;

        foreach (var s in satirlar)
        {
            var kod = (s["RAPORKODU"] as string ?? "").Trim();
            if (kod == "VI")
            {
                var kart = (s["SITUATIONS"] as string ?? "").Trim();
                if (!suruculer.TryGetValue(kart, out surucu))
                {
                    surucu = Bos(await db.TekDegerAsync<string>(Sql.SurucuBul, new Dictionary<string, object?> { ["kullaniciId"] = k.Id.ToString(), ["kart"] = kart }, ct));
                    suruculer[kart] = surucu;
                }
            }
            if (kod == "G1") surucu = null;

            var hiz = Convert.ToInt32(s["HIZ"] ?? 0, CultureInfo.InvariantCulture);
            if (hiz < 6) hiz = 0;

            noktalar.Add(new GecmisNoktaDto(
                Id: Convert.ToInt64(s["ID"], CultureInfo.InvariantCulture),
                Zaman: (DateTime)s["TARIH"]!,
                Lat: Convert.ToDouble(s["Y"], CultureInfo.InvariantCulture),
                Lon: Convert.ToDouble(s["X"], CultureInfo.InvariantCulture),
                Hiz: hiz,
                Yon: s["YON"] is null ? 0 : Convert.ToDouble(s["YON"], CultureInfo.InvariantCulture),
                Kontak: Convert.ToInt32(s["KONTAK"] ?? 0, CultureInfo.InvariantCulture) == 1,
                RaporKodu: kod,
                Durum: DurumMetni(kod, hiz),
                Alarm: Bos(s["alarm"] as string),
                Adres: Temizle(Bos(s["konumx"] as string)),
                Surucu: surucu,
                Isi: s["ISI"] is null ? null : Convert.ToDouble(s["ISI"], CultureInfo.InvariantCulture),
                KadranKm: s["kadranm"] is null ? null : Convert.ToDouble(s["kadranm"], CultureInfo.InvariantCulture)));
        }

        SapmalariIsaretle(noktalar);

        return new GecmisDto(
            AracId: aracId,
            Plaka: (arac["PLAKA"] as string ?? "").Trim(),
            Baslangic: baslangic,
            Bitis: bitis,
            ToplamKm: mesafe is null ? 0 : Math.Round(Convert.ToDouble(mesafe, CultureInfo.InvariantCulture) / 1000, 2),
            AzamiHiz: noktalar.Count == 0 ? 0 : noktalar.Max(n => n.Hiz),
            Noktalar: noktalar,
            Duraklar: Duraklar(noktalar));
    }

    // Eski gateway canlı kayıtlara GPS saatini değil kendi işleme saatini yazar; yoğunlukta dakikalarca geç kalır.
    // Belleğe alınıp sonradan gönderilen kayıtlara (TRANSNO 999) ise GPS saati yazılır. TARIH'e göre sıralayınca
    // geç damgalanmış canlı kayıtlar ileri kayar, çizgi geri dönüp zikzak çizer. Bu yüzden iki dizi ayrı birleştirilir:
    // canlılar geliş (ID) sırasıyla, kayıtlılar GPS saatiyle. Zaman kesin karar vermiyorsa son noktaya yakın olan alınır.
    private static readonly TimeSpan AzamiGecikme = TimeSpan.FromMinutes(3);

    private static List<Dictionary<string, object?>> SirayaKoy(List<Dictionary<string, object?>> satirlar, HashSet<long> kayitli)
    {
        if (kayitli.Count == 0) return satirlar;
        long Id(Dictionary<string, object?> s) => Convert.ToInt64(s["ID"], CultureInfo.InvariantCulture);
        DateTime Zaman(Dictionary<string, object?> s) => (DateTime)s["TARIH"]!;
        double Uzaklik(Dictionary<string, object?> a, Dictionary<string, object?> b) => Mesafe(
            Convert.ToDouble(a["Y"], CultureInfo.InvariantCulture), Convert.ToDouble(a["X"], CultureInfo.InvariantCulture),
            Convert.ToDouble(b["Y"], CultureInfo.InvariantCulture), Convert.ToDouble(b["X"], CultureInfo.InvariantCulture));

        var canli = satirlar.Where(s => !kayitli.Contains(Id(s))).OrderBy(Id).ToList();
        var bellek = satirlar.Where(s => kayitli.Contains(Id(s))).ToList();   // TARIH (GPS) sırasında gelir
        var sonuc = new List<Dictionary<string, object?>>(satirlar.Count);
        int i = 0, j = 0;
        while (i < canli.Count || j < bellek.Count)
        {
            bool canliAl;
            if (j >= bellek.Count) canliAl = true;
            else if (i >= canli.Count) canliAl = false;
            else if (Zaman(canli[i]) <= Zaman(bellek[j])) canliAl = true;                       // damga gerçek zamandan önce olamaz
            else if (Zaman(bellek[j]) < Zaman(canli[i]) - AzamiGecikme || sonuc.Count == 0) canliAl = false;
            else canliAl = Uzaklik(sonuc[^1], canli[i]) <= Uzaklik(sonuc[^1], bellek[j]);
            sonuc.Add(canliAl ? canli[i++] : bellek[j++]);
        }

        // Canlı kaydın gerçek zamanı damgasından sonra olamaz: sonraki noktadan geç görünen canlı kayıt ona çekilir.
        for (var k = sonuc.Count - 2; k >= 0; k--)
            if (!kayitli.Contains(Id(sonuc[k])) && Zaman(sonuc[k]) > Zaman(sonuc[k + 1]))
                sonuc[k]["TARIH"] = Zaman(sonuc[k + 1]);
        return sonuc;
    }

    // _raporKonum.asp d_txt kuralı.
    private static string DurumMetni(string kod, int hiz) => kod switch
    {
        "AH" => "Hız alarmı",
        "G2" => "Kontak açıldı",
        "G1" => "Kontak kapandı",
        "VK" => "Anlık konum isteği",
        "AA" => "Panik alarmı",
        "XI" => "Isı alarmı",
        "XR" => "Rölanti alarmı",
        _ => hiz == 0 ? "Park halinde" : "Hareket halinde",
    };

    // Ardışık hız=0 kayıtları bir duraklama; eski "X dakika durdu" satırının karşılığı.
    private const int AzamiArdisikSapma = 2;
    private const double SicramaMetre = 1500;

    /// <summary>
    /// Sıçrama kayıtlarını işaretler: 1-2 ardışık nokta hem önceki hem sonraki geçerli noktaya en az 1,5 km uzaksa ve bu
    /// iki komşu birbirine yakınsa (aradaki dolambacın %35'inden kısa) bu noktalar sapmadır. Cihaz bazı kayıtları yanlış
    /// saat ya da eski konumla gönderiyor; zamana göre sıralanınca eski sitede de haritada zikzak çiziyordu.
    /// Kayıt saatleri güvenilmez olduğundan (toplu gönderimde saniye içinde sıkışıyor) yalnız konuma bakılır;
    /// üç ve daha uzun gidiş-dönüşler gerçek yol olabileceği için dokunulmaz.
    /// </summary>
    private static void SapmalariIsaretle(List<GecmisNoktaDto> n)
    {
        var onceki = 0; // son geçerli nokta
        for (var i = 1; i < n.Count - 1; i++)
        {
            var a = n[onceki];
            var bulundu = false;
            for (var uz = 1; uz <= AzamiArdisikSapma && i + uz < n.Count; uz++)
            {
                var son = n[i + uz];
                var uzak = true;
                double yol = Mesafe(a.Lat, a.Lon, n[i].Lat, n[i].Lon);
                for (var x = i; x < i + uz; x++)
                {
                    uzak &= Mesafe(a.Lat, a.Lon, n[x].Lat, n[x].Lon) >= SicramaMetre && Mesafe(son.Lat, son.Lon, n[x].Lat, n[x].Lon) >= SicramaMetre;
                    yol += Mesafe(n[x].Lat, n[x].Lon, n[x + 1].Lat, n[x + 1].Lon);
                }
                if (uzak && Mesafe(a.Lat, a.Lon, son.Lat, son.Lon) <= yol * 0.35)
                {
                    for (var x = i; x < i + uz; x++) n[x] = n[x] with { Sapma = true };
                    i += uz;            // dönülen nokta geçerli
                    onceki = i;
                    bulundu = true;
                    break;
                }
            }
            if (!bulundu) onceki = i;
        }
    }

    internal static double Mesafe(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371000;
        double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    // Eski gateway park halindeki aracın paketlerini çoğunlukla yazmaz: araç durunca saatlerce kayıt olmayabilir.
    // İki kayıt arasında bu kadar boşluk varsa ve araç neredeyse yer değiştirmemişse aradaki süre de duraklamadır.
    private static readonly TimeSpan BoslukDurakSuresi = TimeSpan.FromMinutes(3);
    private const double BoslukDurakMetre = 300;

    /// <summary>i → i+1 arası duraklama mı: kayıt hız 0 ya da uzun veri boşluğu + yerinde kalma.</summary>
    private static bool DuragAn(List<GecmisNoktaDto> n, int i) =>
        n[i].Hiz == 0 ||
        (i + 1 < n.Count && n[i + 1].Zaman - n[i].Zaman >= BoslukDurakSuresi && Mesafe(n[i].Lat, n[i].Lon, n[i + 1].Lat, n[i + 1].Lon) <= BoslukDurakMetre);

    private static List<DuraklamaDto> Duraklar(List<GecmisNoktaDto> noktalar)
    {
        var sonuc = new List<DuraklamaDto>();
        var i = 0;
        while (i < noktalar.Count)
        {
            if (!DuragAn(noktalar, i)) { i++; continue; }
            var bas = i;
            while (i + 1 < noktalar.Count && DuragAn(noktalar, i + 1)) i++;
            // Duraklama, sonraki hareket kaydına kadar sürer (yoksa son kayda kadar).
            var bitisZamani = i + 1 < noktalar.Count ? noktalar[i + 1].Zaman : noktalar[i].Zaman;
            var dakika = (int)Math.Max(1, Math.Round((bitisZamani - noktalar[bas].Zaman).TotalMinutes));
            var n = noktalar[bas];
            sonuc.Add(new DuraklamaDto(n.Zaman, bitisZamani, dakika, n.Lat, n.Lon, n.Adres, n.Kontak));
            i++;
        }
        return sonuc;
    }

    private static string? Bos(string? v)
    {
        var t = v?.Trim();
        return string.IsNullOrEmpty(t) || t == "-" || t.Equals("<null>", StringComparison.OrdinalIgnoreCase) ? null : t;
    }

    private static string? Temizle(string? v) => v is null ? null : KontrolKarakteri.Replace(v.Normalize(), "");
}
