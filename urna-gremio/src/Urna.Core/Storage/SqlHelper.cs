using Microsoft.Data.Sqlite;

namespace Urna.Core.Storage;

/// <summary>Atalhos para comandos SQL parametrizados (nunca concatenar texto do usuário no SQL).</summary>
internal static class SqlHelper
{
    public static void Exec(
        SqliteConnection connection, SqliteTransaction? tx, string sql,
        params (string Name, object? Value)[] args)
    {
        using SqliteCommand cmd = Build(connection, tx, sql, args);
        cmd.ExecuteNonQuery();
    }

    public static object? Scalar(
        SqliteConnection connection, SqliteTransaction? tx, string sql,
        params (string Name, object? Value)[] args)
    {
        using SqliteCommand cmd = Build(connection, tx, sql, args);
        object? value = cmd.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public static long ScalarLong(
        SqliteConnection connection, SqliteTransaction? tx, string sql,
        params (string Name, object? Value)[] args) =>
        Convert.ToInt64(Scalar(connection, tx, sql, args));

    private static SqliteCommand Build(
        SqliteConnection connection, SqliteTransaction? tx, string sql, (string Name, object? Value)[] args)
    {
        SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach ((string name, object? value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }
}
