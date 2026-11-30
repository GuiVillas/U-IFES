using Urna.Core.Voters;

namespace Urna.Core.Tests;

public class VoterRulesTests
{
    [Theory]
    [InlineData("12341QWWER1234", "12341QWWER1234")]
    [InlineData("12341qwwer1234", "12341QWWER1234")]
    [InlineData("  abc-12.3_4/5 ", "ABC-12.3_4/5")]
    [InlineData("123", "123")]
    public void Valid_registrations_are_normalized_to_upper_case(string input, string expected)
    {
        Assert.True(VoterRules.TryNormalizeRegistration(input, out string normalized, out string error));
        Assert.Equal(expected, normalized);
        Assert.Equal(string.Empty, error);
        Assert.Equal(expected, VoterRules.NormalizeRegistration(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12")]
    [InlineData("ABC 123")]
    [InlineData("JOÃO123")]
    [InlineData("ABC#123")]
    [InlineData("ＡＢＣ１２３")] // largura total
    public void Invalid_registrations_are_rejected_with_a_reason(string? input)
    {
        Assert.False(VoterRules.TryNormalizeRegistration(input, out string normalized, out string error));
        Assert.Equal(string.Empty, normalized);
        Assert.NotEqual(string.Empty, error);
        Assert.Throws<ArgumentException>(() => VoterRules.NormalizeRegistration(input));
    }

    [Fact]
    public void Registration_length_limits()
    {
        Assert.True(VoterRules.TryNormalizeRegistration(new string('A', 30), out _, out _));
        Assert.False(VoterRules.TryNormalizeRegistration(new string('A', 31), out _, out _));
    }

    [Fact]
    public void Optional_fields_become_null_when_blank_and_are_trimmed()
    {
        Assert.Null(VoterRules.NormalizeName(null));
        Assert.Null(VoterRules.NormalizeName("   "));
        Assert.Equal("Maria", VoterRules.NormalizeName("  Maria "));
        Assert.Null(VoterRules.NormalizeTurma(""));
        Assert.Equal("3A", VoterRules.NormalizeTurma(" 3A "));
        Assert.Null(VoterRules.NormalizeJustification(" "));
    }

    [Fact]
    public void Optional_fields_have_length_limits()
    {
        Assert.NotNull(VoterRules.NormalizeName(new string('n', 100)));
        Assert.Throws<ArgumentException>(() => VoterRules.NormalizeName(new string('n', 101)));
        Assert.Throws<ArgumentException>(() => VoterRules.NormalizeTurma(new string('t', 31)));
        Assert.Throws<ArgumentException>(() => VoterRules.NormalizeJustification(new string('j', 301)));
    }
}
