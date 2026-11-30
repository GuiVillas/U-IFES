namespace Urna.Core.Security;

/// <summary>
/// Quem está logado. Só o <c>UserService</c> consegue criar uma sessão (construtor interno) e
/// cada serviço ainda confere no banco se o usuário continua ativo e com o mesmo perfil.
/// </summary>
public sealed class Session
{
    internal Session(long userId, string login, string name, Role role)
    {
        UserId = userId;
        Login = login;
        Name = name;
        Role = role;
    }

    public long UserId { get; }
    public string Login { get; }
    public string Name { get; }
    public Role Role { get; }

    public bool Can(Permission permission) => Permissions.Can(Role, permission);
}
