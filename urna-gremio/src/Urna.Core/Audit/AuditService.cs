using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Audit;

/// <summary>Leitura do log de auditoria e verificação de integridade, com checagem de permissão.</summary>
public sealed class AuditService
{
    private readonly ElectionVault _vault;
    private readonly UserService _users;

    public AuditService(ElectionVault vault, UserService users)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
    }

    /// <summary>Todos os registros, do mais antigo ao mais novo. Não grava nada no log.</summary>
    public IReadOnlyList<LogEntry> List(Session session)
    {
        lock (_vault.SyncRoot)
        {
            _users.Authorize(session, Permission.ViewLog);
            return _vault.Log.Read();
        }
    }

    /// <summary>
    /// Registra o pedido de verificação (<c>LOG_VERIFICADO</c>) e recalcula toda a cadeia.
    /// O hash da cabeça devolvido já inclui o registro do próprio pedido.
    /// </summary>
    public LogVerification Verify(Session session)
    {
        lock (_vault.SyncRoot)
        {
            _users.Authorize(session, Permission.ViewLog);
            _vault.Log.Append(session.Login, "LOG_VERIFICADO", "Verificação de integridade do log solicitada.");
            return _vault.Log.Verify();
        }
    }
}
