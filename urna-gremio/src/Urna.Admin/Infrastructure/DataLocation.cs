using System.Security.AccessControl;
using System.Security.Principal;

namespace Urna.Admin.Infrastructure;

/// <summary>Pasta de dados da eleição e endurecimento de acesso (melhor esforço).</summary>
public static class DataLocation
{
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "UrnaGremio");

    /// <summary>
    /// Restringe a pasta a SYSTEM, Administradores e ao usuário atual (remove herança).
    /// Não é a defesa principal (o banco é criptografado); se falhar, segue sem erro.
    /// </summary>
    public static bool TryRestrictAccess(string directory)
    {
        try
        {
            var info = new DirectoryInfo(directory);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            void Allow(SecurityIdentifier sid) => security.AddAccessRule(new FileSystemAccessRule(
                sid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));

            Allow(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
            Allow(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            SecurityIdentifier? current = WindowsIdentity.GetCurrent().User;
            if (current is not null)
                Allow(current);

            info.SetAccessControl(security);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
