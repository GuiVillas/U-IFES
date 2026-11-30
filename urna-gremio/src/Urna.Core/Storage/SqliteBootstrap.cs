namespace Urna.Core.Storage;

/// <summary>Inicializa o SQLite (com SQLCipher) uma única vez por processo.</summary>
internal static class SqliteBootstrap
{
    private static readonly object Gate = new();
    private static bool _initialized;

    public static void EnsureInitialized()
    {
        lock (Gate)
        {
            if (_initialized)
                return;

            SQLitePCL.Batteries_V2.Init();
            _initialized = true;
        }
    }
}
