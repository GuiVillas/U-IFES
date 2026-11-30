using Urna.Core.Security;

namespace Urna.Core.Tests;

public class PermissionsTests
{
    [Fact]
    public void Master_has_every_permission()
    {
        foreach (Permission permission in Enum.GetValues<Permission>())
            Assert.True(Permissions.Can(Role.Master, permission), $"Master deveria ter {permission}");
    }

    [Fact]
    public void Mesario_can_only_authorize_voters()
    {
        foreach (Permission permission in Enum.GetValues<Permission>())
        {
            bool expected = permission == Permission.AuthorizeVoter;
            Assert.Equal(expected, Permissions.Can(Role.Mesario, permission));
        }
    }

    [Fact]
    public void Auditor_can_only_view_the_log()
    {
        foreach (Permission permission in Enum.GetValues<Permission>())
        {
            bool expected = permission == Permission.ViewLog;
            Assert.Equal(expected, Permissions.Can(Role.Auditor, permission));
        }
    }

    [Theory]
    [InlineData("ana", "ana")]
    [InlineData("  Ana.Souza ", "ana.souza")]
    [InlineData("MESARIO_01", "mesario_01")]
    [InlineData("a-b", "a-b")]
    public void Valid_logins_are_normalized(string input, string expected)
    {
        Assert.True(LoginRules.TryNormalize(input, out string normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("com espaço")]
    [InlineData("acentuação")]
    [InlineData("a@b.com")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 33 caracteres
    public void Invalid_logins_are_rejected(string? input)
    {
        Assert.False(LoginRules.TryNormalize(input, out _));
        Assert.Throws<ArgumentException>(() => LoginRules.Normalize(input));
    }
}
