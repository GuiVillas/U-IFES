using Urna.Core.Elections;
using Urna.Core.Slates;
using Urna.Core.Users;

namespace Urna.Core.Tests;

public class SlateServiceTests
{
    private static readonly SlateMember[] Team =
    [
        new SlateMember("Maria Silva", "Presidente"),
        new SlateMember("João Souza", "Vice-presidente"),
        new SlateMember("Ana Lima"),
    ];

    // ------------------------------------------------------------------ criar e ler

    [Fact]
    public void Master_creates_a_slate_with_members_and_photo()
    {
        using var env = new ElectionFixture();
        byte[] photo = TestImages.Png();

        SlateInfo created = env.Slates.Create(env.Ana, "07", "  Chapa Esperança ", " Juntos! ", Team, photo);

        Assert.Equal("07", created.Number);
        Assert.Equal("Chapa Esperança", created.Name);
        Assert.Equal("Juntos!", created.Slogan);
        Assert.True(created.HasPhoto);
        Assert.Equal(3, created.Members.Count);
        Assert.Equal(new SlateMember("Maria Silva", "Presidente"), created.Members[0]);
        Assert.Equal(new SlateMember("Ana Lima", null), created.Members[2]);
        Assert.Equal(photo, env.Slates.GetPhoto(env.Ana, created.Id));
        Assert.Equal(1, env.LogCount("CHAPA_CRIADA"));
    }

    [Fact]
    public void Slate_without_optional_data_is_fine()
    {
        using var env = new ElectionFixture();

        SlateInfo created = env.Slates.Create(env.Ana, "01", "Chapa Simples");

        Assert.Null(created.Slogan);
        Assert.False(created.HasPhoto);
        Assert.Empty(created.Members);
        Assert.Null(env.Slates.GetPhoto(env.Ana, created.Id));
    }

    [Fact]
    public void Leading_zero_is_kept_and_list_is_sorted_by_number()
    {
        using var env = new ElectionFixture();
        env.Slates.Create(env.Ana, "10", "Dez");
        env.Slates.Create(env.Ana, "01", "Um");
        env.Slates.Create(env.Ana, " 05 ", "Cinco");

        var list = env.Slates.List(env.Ana);
        Assert.Equal(new[] { "01", "05", "10" }, list.Select(s => s.Number).ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1")]
    [InlineData("001")]
    [InlineData("ab")]
    [InlineData("0a")]
    [InlineData("00")]
    [InlineData("１２")] // algarismos de largura total, não são 0-9
    public void Invalid_numbers_are_rejected(string number)
    {
        using var env = new ElectionFixture();
        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, number, "Chapa"));
        Assert.Equal(0, env.SlateCount());
    }

    [Fact]
    public void Duplicate_number_is_rejected()
    {
        using var env = new ElectionFixture();
        env.Slates.Create(env.Ana, "01", "Primeira");

        Assert.Throws<InvalidOperationException>(() => env.Slates.Create(env.Ana, "01", "Segunda"));
        Assert.Equal(1, env.SlateCount());
    }

    [Fact]
    public void Name_slogan_and_members_are_validated_and_nothing_is_saved_on_error()
    {
        using var env = new ElectionFixture();

        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "01", " "));
        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "01", new string('a', 101)));
        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "01", "Ok", new string('s', 201)));
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Slates.Create(env.Ana, "01", "Ok", null, [new SlateMember(" ")]));
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Slates.Create(env.Ana, "01", "Ok", null, [new SlateMember("Fulano", new string('c', 61))]));
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Slates.Create(env.Ana, "01", "Ok", null,
                Enumerable.Range(1, 31).Select(i => new SlateMember($"Pessoa {i}"))));

        Assert.Equal(0, env.SlateCount());
        Assert.Equal(0L, TestVault.Scalar<long>(env.Vault, "SELECT count(*) FROM chapa_integrante;"));
    }

    [Fact]
    public void Thirty_members_are_accepted()
    {
        using var env = new ElectionFixture();
        var thirty = Enumerable.Range(1, 30).Select(i => new SlateMember($"Pessoa {i}")).ToList();

        SlateInfo created = env.Slates.Create(env.Ana, "01", "Grande", null, thirty);
        Assert.Equal(30, created.Members.Count);
    }

    // ------------------------------------------------------------------ foto

    [Fact]
    public void Slate_fiscal_name_is_optional_trimmed_and_updatable()
    {
        using var env = new ElectionFixture();

        SlateInfo without = env.Slates.Create(env.Ana, "01", "Sem fiscal");
        Assert.Null(without.Fiscal);

        SlateInfo with = env.Slates.Create(env.Ana, "02", "Com fiscal", null, null, null, "  Maria Souza  ");
        Assert.Equal("Maria Souza", with.Fiscal);

        SlateInfo updated = env.Slates.Update(env.Ana, with.Id, "02", "Com fiscal", null, null, "João Lima");
        Assert.Equal("João Lima", updated.Fiscal);
        Assert.Equal("João Lima", env.Slates.Get(env.Ana, with.Id)!.Fiscal);

        SlateInfo cleared = env.Slates.Update(env.Ana, with.Id, "02", "Com fiscal", null, null, "   ");
        Assert.Null(cleared.Fiscal);
    }

    [Fact]
    public void Slate_fiscal_name_has_a_length_limit()
    {
        using var env = new ElectionFixture();

        string tooLong = new('A', SlateRules.MaxFiscalNameLength + 1);
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Slates.Create(env.Ana, "01", "Chapa", null, null, null, tooLong));
        Assert.Equal(0, env.SlateCount());
    }

    [Fact]
    public void Png_and_jpeg_photos_are_accepted()
    {
        using var env = new ElectionFixture();
        Assert.True(env.Slates.Create(env.Ana, "01", "Png", null, null, TestImages.Png()).HasPhoto);
        Assert.True(env.Slates.Create(env.Ana, "02", "Jpeg", null, null, TestImages.Jpeg()).HasPhoto);
    }

    [Fact]
    public void Photo_size_limit_is_enforced()
    {
        using var env = new ElectionFixture();

        env.Slates.Create(env.Ana, "01", "No limite", null, null, TestImages.Png(SlateRules.MaxPhotoBytes));
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Slates.Create(env.Ana, "02", "Passou", null, null, TestImages.Png(SlateRules.MaxPhotoBytes + 1)));
        Assert.Equal(1, env.SlateCount());
    }

    [Fact]
    public void Photo_must_really_be_png_or_jpeg()
    {
        using var env = new ElectionFixture();
        byte[] text = System.Text.Encoding.UTF8.GetBytes("isto é um texto, não uma imagem .png");

        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "01", "Falsa", null, null, text));
        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "01", "Vazia", null, null, []));
        Assert.Equal(0, env.SlateCount());
    }

    [Fact]
    public void SetPhoto_defines_replaces_and_removes()
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Chapa");

        env.Slates.SetPhoto(env.Ana, slate.Id, TestImages.Png());
        Assert.True(env.Slates.Get(env.Ana, slate.Id)!.HasPhoto);

        byte[] other = TestImages.Jpeg(2000);
        env.Slates.SetPhoto(env.Ana, slate.Id, other);
        Assert.Equal(other, env.Slates.GetPhoto(env.Ana, slate.Id));

        env.Slates.SetPhoto(env.Ana, slate.Id, null);
        Assert.False(env.Slates.Get(env.Ana, slate.Id)!.HasPhoto);
        Assert.Equal(3, env.LogCount("CHAPA_FOTO"));
    }

    [Fact]
    public void SetPhoto_rejects_invalid_photo_and_unknown_slate()
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Chapa", null, null, TestImages.Png());

        Assert.ThrowsAny<ArgumentException>(() => env.Slates.SetPhoto(env.Ana, slate.Id, [1, 2, 3]));
        Assert.Throws<InvalidOperationException>(() => env.Slates.SetPhoto(env.Ana, 9999, TestImages.Png()));
        Assert.True(env.Slates.Get(env.Ana, slate.Id)!.HasPhoto); // foto antiga intacta
    }

    // ------------------------------------------------------------------ alterar e remover

    [Fact]
    public void Update_changes_fields_replaces_members_and_keeps_the_photo()
    {
        using var env = new ElectionFixture();
        byte[] photo = TestImages.Png();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Antiga", "Slogan antigo", Team, photo);

        SlateInfo updated = env.Slates.Update(env.Ana, slate.Id, "03", "Nova", null,
            [new SlateMember("Carlos", "Presidente")]);

        Assert.Equal("03", updated.Number);
        Assert.Equal("Nova", updated.Name);
        Assert.Null(updated.Slogan);
        Assert.Single(updated.Members);
        Assert.Equal(photo, env.Slates.GetPhoto(env.Ana, slate.Id));
    }

    [Fact]
    public void Update_may_keep_the_same_number_but_not_take_another_slates_number()
    {
        using var env = new ElectionFixture();
        SlateInfo one = env.Slates.Create(env.Ana, "01", "Um");
        env.Slates.Create(env.Ana, "02", "Dois");

        env.Slates.Update(env.Ana, one.Id, "01", "Um renomeada");
        Assert.Throws<InvalidOperationException>(() => env.Slates.Update(env.Ana, one.Id, "02", "Um"));
        Assert.Equal("01", env.Slates.Get(env.Ana, one.Id)!.Number);
    }

    [Fact]
    public void Update_of_unknown_slate_throws()
    {
        using var env = new ElectionFixture();
        Assert.Throws<InvalidOperationException>(() => env.Slates.Update(env.Ana, 9999, "01", "Nada"));
    }

    [Fact]
    public void Update_with_invalid_data_changes_nothing()
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Original", null, Team);

        Assert.ThrowsAny<ArgumentException>(() =>
            env.Slates.Update(env.Ana, slate.Id, "9", "Inválida", null, Team));
        Assert.ThrowsAny<ArgumentException>(() =>
            env.Slates.Update(env.Ana, slate.Id, "02", "Ok", null, [new SlateMember("")]));

        SlateInfo unchanged = env.Slates.Get(env.Ana, slate.Id)!;
        Assert.Equal("01", unchanged.Number);
        Assert.Equal("Original", unchanged.Name);
        Assert.Equal(3, unchanged.Members.Count);
    }

    [Fact]
    public void Delete_removes_the_slate_and_its_members()
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Chapa", null, Team);

        env.Slates.Delete(env.Ana, slate.Id);

        Assert.Null(env.Slates.Get(env.Ana, slate.Id));
        Assert.Equal(0, env.SlateCount());
        Assert.Equal(0L, TestVault.Scalar<long>(env.Vault, "SELECT count(*) FROM chapa_integrante;"));
        Assert.Equal(1, env.LogCount("CHAPA_REMOVIDA"));
        Assert.Throws<InvalidOperationException>(() => env.Slates.Delete(env.Ana, slate.Id));
    }

    [Fact]
    public void Number_can_be_reused_after_the_slate_is_deleted()
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Primeira");
        env.Slates.Delete(env.Ana, slate.Id);

        Assert.Equal("01", env.Slates.Create(env.Ana, "01", "Segunda").Number);
    }

    // ------------------------------------------------------------------ permissões

    [Fact]
    public void Mesario_and_auditor_cannot_touch_slates()
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Chapa");
        var mesario = env.LoginMesario();
        var auditor = env.LoginAuditor();

        foreach (var session in new[] { mesario, auditor })
        {
            Assert.Throws<AccessDeniedException>(() => env.Slates.Create(session, "02", "Outra"));
            Assert.Throws<AccessDeniedException>(() => env.Slates.Update(session, slate.Id, "01", "Mudou"));
            Assert.Throws<AccessDeniedException>(() => env.Slates.SetPhoto(session, slate.Id, null));
            Assert.Throws<AccessDeniedException>(() => env.Slates.Delete(session, slate.Id));
            Assert.Throws<AccessDeniedException>(() => env.Slates.List(session));
            Assert.Throws<AccessDeniedException>(() => env.Slates.Get(session, slate.Id));
            Assert.Throws<AccessDeniedException>(() => env.Slates.GetPhoto(session, slate.Id));
        }

        Assert.Equal(1, env.SlateCount());
        Assert.Equal("Chapa", env.Slates.Get(env.Ana, slate.Id)!.Name);
        Assert.Equal(14, env.LogCount("ACESSO_NEGADO"));
    }

    // ------------------------------------------------------------------ travamento

    [Theory]
    [InlineData("ABERTA")]
    [InlineData("ENCERRADA")]
    [InlineData("APURADA")]
    public void Slates_are_locked_once_the_election_is_no_longer_in_preparation(string state)
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Chapa");
        env.SetState(state);

        Assert.Throws<ElectionLockedException>(() => env.Slates.Create(env.Ana, "02", "Nova"));
        Assert.Throws<ElectionLockedException>(() => env.Slates.Update(env.Ana, slate.Id, "01", "Mudou"));
        Assert.Throws<ElectionLockedException>(() => env.Slates.SetPhoto(env.Ana, slate.Id, TestImages.Png()));
        Assert.Throws<ElectionLockedException>(() => env.Slates.Delete(env.Ana, slate.Id));

        // Leitura continua funcionando.
        Assert.Single(env.Slates.List(env.Ana));
        Assert.Equal("Chapa", env.Slates.Get(env.Ana, slate.Id)!.Name);
    }

    // ------------------------------------------------------------------ dígitos variáveis

    [Fact]
    public void Number_length_follows_the_election_setting()
    {
        using var env = new ElectionFixture();
        env.Settings.SetBallotDigits(env.Ana, 3);

        Assert.Equal("007", env.Slates.Create(env.Ana, "007", "Três dígitos").Number);
        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "07", "Curto"));
        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "0007", "Longo"));
    }

    [Fact]
    public void One_digit_numbers_work_too()
    {
        using var env = new ElectionFixture();
        env.Settings.SetBallotDigits(env.Ana, 1);

        Assert.Equal("5", env.Slates.Create(env.Ana, "5", "Cinco").Number);
        Assert.ThrowsAny<ArgumentException>(() => env.Slates.Create(env.Ana, "0", "Zero"));
    }

    // ------------------------------------------------------------------ log

    [Fact]
    public void Log_records_number_changes_and_never_the_photo()
    {
        using var env = new ElectionFixture();
        SlateInfo slate = env.Slates.Create(env.Ana, "01", "Chapa", null, null, TestImages.Png());
        env.Slates.Update(env.Ana, slate.Id, "03", "Chapa");

        var entries = env.Vault.Log.Read();
        Assert.Contains(entries, e => e.Acao == "CHAPA_ALTERADA" && e.Detalhes.Contains("01 -> 03"));
        Assert.All(entries, e => Assert.True(e.Detalhes.Length < 300));
        Assert.True(env.Vault.Log.Verify().Ok);
    }
}
