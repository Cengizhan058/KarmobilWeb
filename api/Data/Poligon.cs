using System.Globalization;

namespace Karmobil.Api.Data;

/// <summary>Eski regions.NOKTALAR bölgeleri (gateway'deki alarm servisiyle aynı çözüm ve test).</summary>
public static class Poligon
{
    /// <summary>NOKTALAR: "boylamxenlem_boylamxenlem_..." (son köşeden sonra da "_").</summary>
    public static List<(double Boylam, double Enlem)> Coz(string? noktalar)
    {
        var kose = new List<(double, double)>();
        foreach (var p in (noktalar ?? "").Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var xy = p.Split('x');
            if (xy.Length == 2 && double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                && double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                kose.Add((x, y));
        }
        return kose;
    }

    /// <summary>Işın kesişimi ile nokta poligonun içinde mi (düzlemde, eski bolgedeMi3 gibi); üçten az köşe = hayır.</summary>
    public static bool Icinde(IReadOnlyList<(double Boylam, double Enlem)> kose, double boylam, double enlem)
    {
        if (kose.Count < 3) return false;
        var icinde = false;
        for (int i = 0, j = kose.Count - 1; i < kose.Count; j = i++)
        {
            var (xi, yi) = kose[i];
            var (xj, yj) = kose[j];
            if ((yi > enlem) != (yj > enlem) && boylam < (xj - xi) * (enlem - yi) / (yj - yi) + xi) icinde = !icinde;
        }
        return icinde;
    }
}
