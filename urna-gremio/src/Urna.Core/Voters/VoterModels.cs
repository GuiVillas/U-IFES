namespace Urna.Core.Voters;

/// <summary>Como o eleitor entrou na lista.</summary>
public enum VoterOrigin
{
    Imported,
    Manual,
    OnSite,
}

/// <summary>Situação do eleitor. Só <see cref="Eligible"/> pode ser liberado para votar.</summary>
public enum VoterStatus
{
    Eligible,
    Released,
    Voted,
    Ineligible,
}

/// <summary>Dados de um eleitor.</summary>
public sealed record VoterInfo(
    long Id,
    string Registration,
    string? Name,
    string? Turma,
    VoterOrigin Origin,
    VoterStatus Status,
    string? Justification,
    IReadOnlyDictionary<string, string> Extras);

/// <summary>Contagens da lista de eleitores.</summary>
public sealed record VoterCounts(int Total, int Eligible, int Released, int Voted, int Ineligible, int OnSite);

internal static class VoterMapping
{
    public static string ToDb(VoterOrigin origin) => origin switch
    {
        VoterOrigin.Imported => "IMPORTADO",
        VoterOrigin.Manual => "MANUAL",
        VoterOrigin.OnSite => "NA_HORA",
        _ => throw new ArgumentOutOfRangeException(nameof(origin)),
    };

    public static VoterOrigin OriginFromDb(string value) => value switch
    {
        "IMPORTADO" => VoterOrigin.Imported,
        "MANUAL" => VoterOrigin.Manual,
        "NA_HORA" => VoterOrigin.OnSite,
        _ => throw new InvalidDataException($"Origem de eleitor desconhecida no banco: {value}"),
    };

    public static string ToDb(VoterStatus status) => status switch
    {
        VoterStatus.Eligible => "APTO",
        VoterStatus.Released => "LIBERADO",
        VoterStatus.Voted => "VOTOU",
        VoterStatus.Ineligible => "INAPTO",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    public static VoterStatus StatusFromDb(string value) => value switch
    {
        "APTO" => VoterStatus.Eligible,
        "LIBERADO" => VoterStatus.Released,
        "VOTOU" => VoterStatus.Voted,
        "INAPTO" => VoterStatus.Ineligible,
        _ => throw new InvalidDataException($"Situação de eleitor desconhecida no banco: {value}"),
    };
}
