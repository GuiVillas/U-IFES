namespace Urna.Core.Security;

/// <summary>Perfis de acesso dos usuários do notebook.</summary>
public enum Role
{
    /// <summary>Comissão Eleitoral. Só existem dois, criados na instalação.</summary>
    Master,

    /// <summary>Só autoriza o voto digitando a matrícula.</summary>
    Mesario,

    /// <summary>Somente leitura: log e relatórios.</summary>
    Auditor,
}

internal static class RoleMapping
{
    public static string ToDb(Role role) => role switch
    {
        Role.Master => "MASTER",
        Role.Mesario => "MESARIO",
        Role.Auditor => "AUDITOR",
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };

    public static Role FromDb(string value) => value switch
    {
        "MASTER" => Role.Master,
        "MESARIO" => Role.Mesario,
        "AUDITOR" => Role.Auditor,
        _ => throw new InvalidDataException($"Perfil desconhecido no banco: {value}"),
    };
}
