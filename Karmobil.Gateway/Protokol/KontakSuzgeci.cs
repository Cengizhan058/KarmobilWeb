namespace Karmobil.Gateway.Protokol;

/// <summary>
/// Eski gateway'in kontak süzgeci (KONTAKFILTRE): kontak kapalıyken konum paketlerini konumlar'a yazmaz, yalnız kontak
/// kapandıktan sonraki ilkini yazar; clients'taki son konum da bu yüzden park yerinde kalır. Park halindeki GPS kayması
/// anlamsız hız taşır (10 Kasım: kontak kapalı 5.697 satır hız ≥ 5, en yüksek 488 km/s). Ham veri (konum tablosu) süzülmez;
/// son durum ve alarmlar bununla süzülür, site raporları aynısını PgGecmis'te uygular. G1/G2/AT/E0/E1 süzülmez.
/// </summary>
public static class KontakSuzgeci
{
    private static readonly HashSet<string> Kodlar = ["VZ", "VD", "VR", "VM", "VH", "VS", "AH", "AV"];

    /// <summary>Eski gateway bu satırı yazmazdı. oncekiKontak: cihazın bir önceki konum paketinin kontağı (bilinmiyorsa null).</summary>
    public static bool Suzulur(string kod, bool kontak, bool? oncekiKontak) => !kontak && oncekiKontak == false && Kodlar.Contains(kod);
}
