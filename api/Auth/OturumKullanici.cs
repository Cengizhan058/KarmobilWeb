namespace Karmobil.Api.Auth;

/// <summary>
/// Yetkiler users tablosundaki bayrak kolonlarından gelir (logincheck.asp ile aynı anlam):
/// YA araç yönetimi, YG grup yönetimi, YR raporlar, YP cihaz programlama,
/// YH şifre/kullanıcı ayarları, YW harita, YC komut.
/// </summary>
public sealed record OturumKullanici(
    int Id,
    string KullaniciAdi,
    string? AdSoyad,
    string Seviye,
    string? FirmaKodu,
    bool AracYonetimi,
    bool GrupYonetimi,
    bool Raporlar,
    bool CihazProgramlama,
    bool KullaniciAyarlari,
    bool Harita,
    bool Komut,
    bool Supervisor,
    int AltKullaniciLimiti,
    bool AkilliBlokaj,
    // Gider takibi açık (clients.FMS = 1) en az bir aracı var mı (eski _menubarge.asp: yoksa Gider Yönetimi kapalı).
    bool GiderYonetimi,
    // DVR adresi girilmiş aracı var mı (eski menüde DVR-Kamera yalnız o zaman görünürdü; boş adresler eskiden sayılıyordu).
    bool DvrVar,
    HaritaSiniri? HaritaSiniri,
    string? Tema,
    // Görünüm tercihleri (users.GORUNUM / ARACLARIGRUPLA / KOPUKLARIFILTRE).
    // Etiket: 0 plaka, 1 cihaz ID, 2 sürücü, 3 hız.
    int Etiket,
    bool AraclariGrupla,
    bool ArizalilariGizle,
    // Yönetici paneli yetki kodları (users.ADMINRIGHTS, yalnız USERLEVEL 'a'): CE/CD/CS araç ekle/düzenle/sil, CA abonelik,
    // CK araca kullanıcı atama, PRO PTS/FMS, HE/HD/HS kullanıcı, FE/FD/FS firma, YY yönetici yetkileri vb. (eski admins/AdminAyar.asp).
    IReadOnlyList<string> YoneticiYetkileri,
    // Yönetici "kullanıcı olarak giriş" yaptıysa yöneticinin kullanıcı adı (arayüzde "yöneticiye dön" şeridi için).
    string? VekilYonetici);

public sealed record HaritaSiniri(double X1, double Y1, double X2, double Y2);
