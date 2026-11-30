using Microsoft.Data.Sqlite;
using Urna.Core.Storage;

namespace Urna.Core.Elections;

/// <summary>Fases da eleição. Só em <see cref="Preparation"/> os cadastros e configurações podem mudar.</summary>
public enum ElectionState
{
    Preparation,
    Open,
    Closed,
    Counted,
}

/// <summary>A eleição não está mais em preparação: cadastros e configurações estão travados.</summary>
public sealed class ElectionLockedException : Exception
{
    public ElectionLockedException()
        : base("A eleição não está em preparação: cadastros e configurações estão travados.")
    {
    }
}

internal static class ElectionStateMapping
{
    public static ElectionState FromDb(string value) => value switch
    {
        "PREPARACAO" => ElectionState.Preparation,
        "ABERTA" => ElectionState.Open,
        "ENCERRADA" => ElectionState.Closed,
        "APURADA" => ElectionState.Counted,
        _ => throw new InvalidDataException($"Estado de eleição desconhecido no banco: {value}"),
    };

    /// <summary>Lê o estado atual. Chamar fora de transações abertas.</summary>
    public static ElectionState Read(SqliteConnection connection)
    {
        object? value = SqlHelper.Scalar(connection, null, "SELECT estado FROM eleicao WHERE id = 1;");
        return FromDb((string)value!);
    }

    public static void RequirePreparation(SqliteConnection connection)
    {
        if (Read(connection) != ElectionState.Preparation)
            throw new ElectionLockedException();
    }
}
