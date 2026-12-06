namespace Karmobil.Gateway.Protokol;

/// <summary>
/// TCP cihazları kendini 17 haneyle tanıtıyor (ör. 86685405331183680); eski tablolardaki cihaz numarası
/// (clients.CIHAZID) bunun 6.-15. haneleri (4053311836). Delphi gateway veritabanına bu numarayla yazıyordu;
/// yeni gateway yazmadığı için 2026-11-25 geçişinden sonra TCP araçlarının verisi sitede görünmüyordu.
/// Cihaza giden yanıtlarda ve oturumlarda ham kimlik kullanılmaya devam eder.
/// </summary>
public static class CihazKimligi
{
    public static string Kayit(string ham) =>
        ham.Length == 17 && ham.All(char.IsAsciiDigit) ? ham.Substring(5, 10) : ham;
}
