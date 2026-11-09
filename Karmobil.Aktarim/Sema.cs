using Microsoft.Data.SqlClient;
using NpgsqlTypes;

namespace Karmobil.Aktarim;

public sealed record Kolon(string Ad, string MsTur, int Uzunluk, byte Hassasiyet, byte Olcek, bool BosOlabilir)
{
    public string PgAd => Ad.ToLowerInvariant();

    /// <summary>PostgreSQL tipi ve COPY sırasında kullanılacak NpgsqlDbType.</summary>
    public (string Tip, NpgsqlDbType Db) Pg => MsTur switch
    {
        "bigint" => ("bigint", NpgsqlDbType.Bigint),
        "int" => ("integer", NpgsqlDbType.Integer),
        "smallint" or "tinyint" => ("smallint", NpgsqlDbType.Smallint),
        "bit" => ("boolean", NpgsqlDbType.Boolean),
        "float" => ("double precision", NpgsqlDbType.Double),
        "real" => ("real", NpgsqlDbType.Real),
        "decimal" or "numeric" => ($"numeric({Hassasiyet},{Olcek})", NpgsqlDbType.Numeric),
        "money" or "smallmoney" => ("numeric(19,4)", NpgsqlDbType.Numeric),
        "datetime" or "datetime2" or "smalldatetime" => ("timestamp", NpgsqlDbType.Timestamp),
        "date" => ("date", NpgsqlDbType.Date),
        "time" => ("time", NpgsqlDbType.Time),
        "datetimeoffset" => ("timestamptz", NpgsqlDbType.TimestampTz),
        "uniqueidentifier" => ("uuid", NpgsqlDbType.Uuid),
        "binary" or "varbinary" or "image" or "timestamp" => ("bytea", NpgsqlDbType.Bytea),
        _ => ("text", NpgsqlDbType.Text), // char/varchar/nchar/nvarchar/text/ntext/xml/geography/geometry/sql_variant
    };

    /// <summary>SQL Server SELECT ifadesi: uzamsal tipler metne (WKT) çevrilir.</summary>
    public string MsSecim => MsTur is "geography" or "geometry"
        ? $"[{Ad}].STAsText() AS [{Ad}]"
        : MsTur is "sql_variant" or "hierarchyid" or "xml" ? $"CAST([{Ad}] AS nvarchar(max)) AS [{Ad}]" : $"[{Ad}]";
}

public sealed record Tablo(string MsSema, string Ad, List<Kolon> Kolonlar, List<string> Anahtar)
{
    /// <summary>dbo dışındaki şemalarda ad şema önekiyle (db_owner.geometry_columns → db_owner_geometry_columns).</summary>
    public string PgAd => (MsSema == "dbo" ? Ad : MsSema + "_" + Ad).ToLowerInvariant();
    public string MsAd => $"[{MsSema}].[{Ad}]";
}

public static class Sema
{
    public static async Task<List<Tablo>> Oku(SqlConnection ms)
    {
        const string kolonSql = """
            SELECT SCHEMA_NAME(t.schema_id) + '.' + t.name, c.name, TYPE_NAME(c.system_type_id), c.max_length, c.precision, c.scale, c.is_nullable
            FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id
            WHERE t.is_ms_shipped = 0
            ORDER BY t.name, c.column_id
            """;
        const string anahtarSql = """
            SELECT SCHEMA_NAME(t.schema_id) + '.' + t.name, c.name
            FROM sys.tables t
            JOIN sys.indexes i ON i.object_id = t.object_id AND i.is_primary_key = 1
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            ORDER BY t.name, ic.key_ordinal
            """;
        var tablolar = new Dictionary<string, Tablo>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = new SqlCommand(kolonSql, ms))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
            {
                var ad = r.GetString(0);
                if (!tablolar.TryGetValue(ad, out var t))
                {
                    var nokta = ad.IndexOf('.');
                    tablolar[ad] = t = new Tablo(ad[..nokta], ad[(nokta + 1)..], [], []);
                }
                t.Kolonlar.Add(new Kolon(r.GetString(1), r.IsDBNull(2) ? "sql_variant" : r.GetString(2), r.GetInt16(3), r.GetByte(4), r.GetByte(5), r.GetBoolean(6)));
            }
        await using (var cmd = new SqlCommand(anahtarSql, ms))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
                if (tablolar.TryGetValue(r.GetString(0), out var t)) t.Anahtar.Add(r.GetString(1));
        return [.. tablolar.Values];
    }

    public static string Q(string ad) => "\"" + ad.Replace("\"", "\"\"") + "\"";

    /// <summary>eski şemasında tablo DDL'i. Konum tablosu tarihe göre aylık bölümlenir.</summary>
    public static string Olustur(Tablo t, bool bolumlu)
    {
        var kolonlar = string.Join(",\n  ", t.Kolonlar.Select(k => $"{Q(k.PgAd)} {k.Pg.Tip}"));
        return $"CREATE TABLE IF NOT EXISTS eski.{Q(t.PgAd)} (\n  {kolonlar}\n)" + (bolumlu ? " PARTITION BY RANGE (tarih)" : "");
    }
}
