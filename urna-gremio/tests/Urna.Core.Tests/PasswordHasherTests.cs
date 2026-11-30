using Urna.Core.Security;

namespace Urna.Core.Tests;

public class PasswordHasherTests
{
    private static readonly KdfParams Fast = KdfParams.ForTests;

    [Fact]
    public void Hash_then_verify_succeeds()
    {
        string hash = PasswordHasher.Hash("uma-senha-forte-1", Fast);
        Assert.True(PasswordHasher.Verify("uma-senha-forte-1", hash));
    }

    [Fact]
    public void Verify_with_wrong_password_fails()
    {
        string hash = PasswordHasher.Hash("uma-senha-forte-1", Fast);
        Assert.False(PasswordHasher.Verify("uma-senha-forte-2", hash));
        Assert.False(PasswordHasher.Verify("", hash));
    }

    [Fact]
    public void Same_password_produces_different_hashes_because_of_salt()
    {
        string a = PasswordHasher.Hash("uma-senha-forte-1", Fast);
        string b = PasswordHasher.Hash("uma-senha-forte-1", Fast);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Stored_hash_never_contains_the_password()
    {
        const string password = "uma-senha-forte-1";
        string hash = PasswordHasher.Hash(password, Fast);
        Assert.StartsWith("argon2id$", hash);
        Assert.DoesNotContain(password, hash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("texto-qualquer")]
    [InlineData("argon2id$x$y$z")]
    [InlineData("argon2id$m=1024,t=1,p=1$!!$!!")]
    [InlineData("argon2id$m=1024,t=1$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("argon2id$m=999999999,t=1,p=1$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Verify_with_malformed_hash_returns_false(string encoded)
    {
        Assert.False(PasswordHasher.Verify("qualquer", encoded));
    }

    [Fact]
    public void Verify_with_null_hash_returns_false()
    {
        Assert.False(PasswordHasher.Verify("qualquer", null));
    }

    [Fact]
    public void Empty_password_is_rejected_when_hashing_and_never_verifies()
    {
        Assert.ThrowsAny<ArgumentException>(() => PasswordHasher.Hash("", Fast));
        Assert.False(PasswordHasher.Verify("", "argon2id$m=1024,t=1,p=1$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="));
    }

    [Fact]
    public void Unicode_composed_and_decomposed_forms_are_equivalent()
    {
        string composed = "café-senha-1";      // é em um único caractere
        string decomposed = "café-senha-1";  // e + acento combinante
        string hash = PasswordHasher.Hash(composed, Fast);
        Assert.True(PasswordHasher.Verify(decomposed, hash));
    }

    [Fact]
    public void DeriveRaw_is_deterministic_and_depends_on_salt()
    {
        byte[] salt1 = new byte[16];
        byte[] salt2 = new byte[16];
        salt2[0] = 1;

        byte[] a = PasswordHasher.DeriveRaw("senha", salt1, Fast, 32);
        byte[] b = PasswordHasher.DeriveRaw("senha", salt1, Fast, 32);
        byte[] c = PasswordHasher.DeriveRaw("senha", salt2, Fast, 32);

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}
