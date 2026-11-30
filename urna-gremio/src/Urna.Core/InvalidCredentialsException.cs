namespace Urna.Core;

/// <summary>
/// Senha incorreta (de qualquer um dos dois masters) ou banco corrompido.
/// A mensagem não revela qual das duas senhas falhou, de propósito.
/// </summary>
public sealed class InvalidCredentialsException : Exception
{
    public InvalidCredentialsException()
        : base("Senha incorreta ou dados da eleição corrompidos.")
    {
    }
}
