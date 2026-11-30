using Microsoft.Data.Sqlite;
using Urna.Core.Security;
using Urna.Core.Storage;

namespace Urna.Core.Tests;

/// <summary>Pasta temporária apagada no fim do teste.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "urna-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
    }

    public string Dir { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Dir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Relógio controlável pelos testes.</summary>
internal sealed class FakeClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    public DateTimeOffset Get() => Now;

    public void Advance(TimeSpan span) => Now += span;
}

internal static class TestVault
{
    public const string Pw1 = "senha-master-um-123";
    public const string Pw2 = "senha-master-dois-456";

    public static readonly MasterSetup Master1 = new("Ana Souza", "ana", Pw1);
    public static readonly MasterSetup Master2 = new("Bruno Lima", "bruno", Pw2);

    public static ElectionVault Create(string dir, Func<DateTimeOffset>? clock = null) =>
        ElectionVault.Create(dir, "Grêmio Teste", Master1, Master2, KdfParams.ForTests, clock);

    public static T Scalar<T>(ElectionVault vault, string sql)
    {
        using SqliteCommand cmd = vault.Connection.CreateCommand();
        cmd.CommandText = sql;
        object? result = cmd.ExecuteScalar();
        return (T)Convert.ChangeType(result!, typeof(T));
    }

    public static void Exec(ElectionVault vault, string sql)
    {
        using SqliteCommand cmd = vault.Connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
