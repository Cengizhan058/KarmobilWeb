using System.Net;
using Karmobil.Gateway.Protokol;

namespace Karmobil.Gateway.Depo;

/// <summary>Kaynaktan (pasif dinleme, soket, geri oynatma) gelen paket ve geliş bilgisi.</summary>
public sealed record GelenPaket(Paket Paket, DateTime AlindiUtc, string Proto, IPAddress? Ip, int Port);
