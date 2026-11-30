using System.Security.Cryptography;
using Urna.Core.Security;

namespace Urna.Core.Tests;

public class KeyDerivationTests
{
    private static readonly KdfParams Fast = KdfParams.ForTests;
    private static readonly byte[] Salt1 = RandomNumberGenerator.GetBytes(16);
    private static readonly byte[] Salt2 = RandomNumberGenerator.GetBytes(16);
    private static readonly byte[] DbSalt = RandomNumberGenerator.GetBytes(32);

    private static byte[] Derive(string p1, string p2, byte[]? dbSalt = null) =>
        KeyDerivation.DeriveDatabaseKey(p1, Salt1, p2, Salt2, dbSalt ?? DbSalt, Fast);

    [Fact]
    public void Same_inputs_give_same_32_byte_key()
    {
        byte[] a = Derive("senha-um-1234", "senha-dois-5678");
        byte[] b = Derive("senha-um-1234", "senha-dois-5678");
        Assert.Equal(32, a.Length);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Changing_either_password_changes_the_key()
    {
        byte[] original = Derive("senha-um-1234", "senha-dois-5678");
        Assert.NotEqual(original, Derive("senha-um-1235", "senha-dois-5678"));
        Assert.NotEqual(original, Derive("senha-um-1234", "senha-dois-5679"));
    }

    [Fact]
    public void Swapping_the_passwords_changes_the_key()
    {
        byte[] original = Derive("senha-um-1234", "senha-dois-5678");
        Assert.NotEqual(original, Derive("senha-dois-5678", "senha-um-1234"));
    }

    [Fact]
    public void Different_database_salt_changes_the_key()
    {
        byte[] original = Derive("senha-um-1234", "senha-dois-5678");
        byte[] otherSalt = RandomNumberGenerator.GetBytes(32);
        Assert.NotEqual(original, Derive("senha-um-1234", "senha-dois-5678", otherSalt));
    }
}
