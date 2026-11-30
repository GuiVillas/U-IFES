namespace Urna.Core.Security;

/// <summary>Ações protegidas por permissão.</summary>
public enum Permission
{
    ManageUsers,
    ConfigureElection,
    ManageSlates,
    ManageVoters,
    ViewLog,
    AuthorizeVoter,
    OpenCloseElection,
    AddVoterOnSite,
}

/// <summary>
/// Matriz de permissões (um único lugar). Observação: abrir/encerrar a votação exige os DOIS masters;
/// isso é regra de procedimento tratada na fase da cerimônia, não aqui.
/// </summary>
public static class Permissions
{
    public static bool Can(Role role, Permission permission) => role switch
    {
        Role.Master => true,
        Role.Mesario => permission == Permission.AuthorizeVoter,
        Role.Auditor => permission == Permission.ViewLog,
        _ => false,
    };
}
