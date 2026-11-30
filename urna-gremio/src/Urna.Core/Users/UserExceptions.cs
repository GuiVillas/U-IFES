namespace Urna.Core.Users;

/// <summary>O usuário não tem permissão (ou a sessão não vale mais).</summary>
public sealed class AccessDeniedException : Exception
{
    public AccessDeniedException()
        : base("Acesso negado para esta operação.")
    {
    }
}

/// <summary>Login ou senha incorretos. A mensagem não diz qual dos dois está errado.</summary>
public class AuthenticationFailedException : Exception
{
    public AuthenticationFailedException()
        : base("Login ou senha incorretos.")
    {
    }

    protected AuthenticationFailedException(string message)
        : base(message)
    {
    }
}

/// <summary>Usuário bloqueado temporariamente por excesso de tentativas erradas.</summary>
public sealed class AccountLockedException : AuthenticationFailedException
{
    public AccountLockedException(DateTimeOffset lockedUntil)
        : base("Usuário bloqueado temporariamente por excesso de tentativas.")
    {
        LockedUntil = lockedUntil;
    }

    public DateTimeOffset LockedUntil { get; }
}
