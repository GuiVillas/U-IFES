using System.Security.Cryptography;
using System.Text;

namespace Urna.Core.Security;

/// <summary>
/// Deriva a chave de 256 bits do banco a partir das senhas dos DOIS masters.
/// Nenhuma das duas senhas sozinha serve para abrir o banco.
/// </summary>
public static class KeyDerivation
{
    public const int KeyBytes = 32;

    private static readonly byte[] Info = Encoding.UTF8.GetBytes("urna-gremio/db-key/v1");
    private static readonly byte[] ElectionKeyInfo = Encoding.UTF8.GetBytes("urna-gremio/election-key-wrap/v1");

    /// <summary>
    /// Argon2id(senha1, salt1) || Argon2id(senha2, salt2) → HKDF-SHA256(dbSalt) → chave do banco.
    /// A ordem importa: a senha 1 é sempre a do Master 1 e a senha 2 a do Master 2.
    /// </summary>
    public static byte[] DeriveDatabaseKey(
        string password1, byte[] salt1,
        string password2, byte[] salt2,
        byte[] dbSalt, KdfParams parameters) =>
        Derive(password1, salt1, password2, salt2, dbSalt, parameters, Info);

    /// <summary>
    /// Chave que protege a chave privada da eleição: mesma ideia do banco (as duas senhas juntas), mas com outro
    /// contexto HKDF, para que as duas chaves nunca coincidam. Senha 1 = master de menor id.
    /// </summary>
    public static byte[] DeriveElectionKeyWrap(
        string password1, byte[] salt1,
        string password2, byte[] salt2,
        byte[] wrapSalt, KdfParams parameters) =>
        Derive(password1, salt1, password2, salt2, wrapSalt, parameters, ElectionKeyInfo);

    private static byte[] Derive(
        string password1, byte[] salt1,
        string password2, byte[] salt2,
        byte[] dbSalt, KdfParams parameters, byte[] info)
    {
        ArgumentNullException.ThrowIfNull(dbSalt);

        byte[] k1 = PasswordHasher.DeriveRaw(password1, salt1, parameters, KeyBytes);
        byte[] k2 = PasswordHasher.DeriveRaw(password2, salt2, parameters, KeyBytes);
        byte[] ikm = new byte[KeyBytes * 2];
        try
        {
            Buffer.BlockCopy(k1, 0, ikm, 0, KeyBytes);
            Buffer.BlockCopy(k2, 0, ikm, KeyBytes, KeyBytes);
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeyBytes, dbSalt, info);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(k1);
            CryptographicOperations.ZeroMemory(k2);
            CryptographicOperations.ZeroMemory(ikm);
        }
    }
}
