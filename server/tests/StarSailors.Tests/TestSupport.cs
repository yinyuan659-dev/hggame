using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;

namespace StarSailors.Tests;

/// <summary>各测试共用的数据库小工具：执行原始 SQL、建 gm_table_row 并写入数值表夹具。</summary>
internal static class TestSupport
{
    public static async Task ExecAsync(string conn, string sql)
    {
        await using var c = new NpgsqlConnection(conn);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>建客户端数值表（结构与 tools/import_tabledata.py 建的一致）。</summary>
    public static Task CreateTableRowTableAsync(string conn) => ExecAsync(conn,
        "CREATE TABLE gm_table_row (id bigserial PRIMARY KEY, table_name text NOT NULL, row_index integer NOT NULL, data_json jsonb NOT NULL)");

    /// <summary>往 gm_table_row 写入一批行（表名, 整行 JSON）。</summary>
    public static async Task InsertTableRowsAsync(string conn, IReadOnlyList<(string Table, string Json)> rows)
    {
        await using var c = new NpgsqlConnection(conn);
        await c.OpenAsync();
        for (int i = 0; i < rows.Count; i++)
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO gm_table_row (table_name, row_index, data_json) VALUES (@t, @i, @j::jsonb)";
            cmd.Parameters.AddWithValue("t", rows[i].Table);
            cmd.Parameters.AddWithValue("i", i);
            cmd.Parameters.AddWithValue("j", rows[i].Json);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
