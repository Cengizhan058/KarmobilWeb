using System.Data;
using Microsoft.Data.SqlClient;
using Npgsql;
using NpgsqlTypes;

namespace Karmobil.Aktarim;

/// <summary>SQL Server okuyucusundan PostgreSQL'e ikili COPY ile satır aktarır.</summary>
public static class Kopyalayici
{
    /// <param name="izlenen">Verilirse bu kolonun okunan en büyük tarih değeri de döner (konum: son TARIH).</param>
    public static async Task<(long Satir, DateTime? EnBuyuk)> Kopyala(SqlDataReader r, Tablo t, NpgsqlConnection pg, CancellationToken ct, string? izlenen = null)
    {
        var kolonListe = string.Join(", ", t.Kolonlar.Select(k => Sema.Q(k.PgAd)));
        var turler = t.Kolonlar.Select(k => k.Pg.Db).ToArray();
        var iz = izlenen is null ? -1 : t.Kolonlar.FindIndex(k => k.PgAd == izlenen);
        DateTime? enBuyuk = null;
        long n = 0;
        await using var copy = await pg.BeginBinaryImportAsync($"COPY eski.{Sema.Q(t.PgAd)} ({kolonListe}) FROM STDIN (FORMAT BINARY)", ct);
        while (await r.ReadAsync(ct))
        {
            await copy.StartRowAsync(ct);
            for (var i = 0; i < turler.Length; i++)
            {
                if (r.IsDBNull(i)) { await copy.WriteNullAsync(ct); continue; }
                var v = r.GetValue(i);
                if (i == iz && v is DateTime dt && (enBuyuk is null || dt > enBuyuk)) enBuyuk = dt;
                await Yaz(copy, v, turler[i], ct);
            }
            n++;
        }
        await copy.CompleteAsync(ct);
        return (n, enBuyuk);
    }

    private static Task Yaz(NpgsqlBinaryImporter c, object v, NpgsqlDbType tur, CancellationToken ct) => tur switch
    {
        NpgsqlDbType.Text => c.WriteAsync(Metin(v), tur, ct),
        NpgsqlDbType.Smallint => c.WriteAsync(Convert.ToInt16(v), tur, ct),
        NpgsqlDbType.Integer => c.WriteAsync(Convert.ToInt32(v), tur, ct),
        NpgsqlDbType.Bigint => c.WriteAsync(Convert.ToInt64(v), tur, ct),
        NpgsqlDbType.Double => c.WriteAsync(Convert.ToDouble(v), tur, ct),
        NpgsqlDbType.Real => c.WriteAsync(Convert.ToSingle(v), tur, ct),
        NpgsqlDbType.Numeric => c.WriteAsync(Convert.ToDecimal(v), tur, ct),
        NpgsqlDbType.Boolean => c.WriteAsync(Convert.ToBoolean(v), tur, ct),
        NpgsqlDbType.Timestamp => c.WriteAsync(DateTime.SpecifyKind((DateTime)v, DateTimeKind.Unspecified), tur, ct),
        NpgsqlDbType.Date => c.WriteAsync(v is DateTime d ? DateOnly.FromDateTime(d) : (DateOnly)v, tur, ct),
        NpgsqlDbType.Time => c.WriteAsync((TimeSpan)v, tur, ct),
        NpgsqlDbType.TimestampTz => c.WriteAsync(((DateTimeOffset)v).UtcDateTime, tur, ct),
        NpgsqlDbType.Uuid => c.WriteAsync((Guid)v, tur, ct),
        NpgsqlDbType.Bytea => c.WriteAsync((byte[])v, tur, ct),
        _ => c.WriteAsync(Metin(v), NpgsqlDbType.Text, ct),
    };

    // PostgreSQL metninde NUL karakteri olamaz.
    private static string Metin(object v) => (v as string ?? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "").Replace("\0", "");
}
