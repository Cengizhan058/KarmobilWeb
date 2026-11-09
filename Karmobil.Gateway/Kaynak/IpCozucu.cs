using System.Buffers.Binary;
using System.Net;

namespace Karmobil.Gateway.Kaynak;

/// <summary>Ham IPv4 paketinden (Ethernet başlığı olmadan) TCP/UDP bilgisi ve yükü.</summary>
public readonly record struct IpParcasi(
    string Proto, IPAddress Kaynak, int KaynakPort, IPAddress Hedef, int HedefPort,
    uint Sira, bool Syn, bool Fin, bool Rst, ReadOnlyMemory<byte> Yuk)
{
    public static bool Coz(ReadOnlyMemory<byte> paket, out IpParcasi sonuc)
    {
        sonuc = default;
        var b = paket.Span;
        if (b.Length < 20 || (b[0] >> 4) != 4) return false;
        var ihl = (b[0] & 0x0F) * 4;
        var toplam = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(b[2..]), b.Length);
        // Parçalanmış (fragment) IP paketleri desteklenmez; cihaz paketleri küçük olduğundan beklenmez.
        if ((BinaryPrimitives.ReadUInt16BigEndian(b[6..]) & 0x3FFF) != 0) return false;
        var proto = b[9];
        var kaynak = new IPAddress(b.Slice(12, 4));
        var hedef = new IPAddress(b.Slice(16, 4));
        var t = ihl;
        if (proto == 17 && toplam >= t + 8)
        {
            sonuc = new IpParcasi("UDP", kaynak, BinaryPrimitives.ReadUInt16BigEndian(b[t..]), hedef,
                BinaryPrimitives.ReadUInt16BigEndian(b[(t + 2)..]), 0, false, false, false, paket[(t + 8)..toplam]);
            return true;
        }
        if (proto == 6 && toplam >= t + 20)
        {
            var veriBas = t + (b[t + 12] >> 4) * 4;
            if (veriBas > toplam) return false;
            var bayrak = b[t + 13];
            sonuc = new IpParcasi("TCP", kaynak, BinaryPrimitives.ReadUInt16BigEndian(b[t..]), hedef,
                BinaryPrimitives.ReadUInt16BigEndian(b[(t + 2)..]), BinaryPrimitives.ReadUInt32BigEndian(b[(t + 4)..]),
                (bayrak & 0x02) != 0, (bayrak & 0x01) != 0, (bayrak & 0x04) != 0, paket[veriBas..toplam]);
            return true;
        }
        return false;
    }
}
