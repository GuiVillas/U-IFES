using System.Text;
using Urna.Core.Voters;

namespace Urna.Core.Tests;

public class VoterImporterTests
{
    private static ImportPreview Run(string csv, params string[] existing) =>
        VoterImporter.Analyze(
            Encoding.UTF8.GetBytes(csv),
            new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase));

    private static string Lines(params string[] lines) => string.Join("\r\n", lines);

    // ------------------------------------------------------------------ caminho feliz

    [Fact]
    public void Reads_registration_name_and_turma()
    {
        ImportPreview preview = Run(Lines(
            "matricula;nome;turma",
            "12341QWWER1234;Maria;3A",
            "99999ABC0001;João;3B"));

        Assert.Equal(2, preview.TotalRows);
        Assert.Equal(2, preview.ValidCount);
        Assert.Empty(preview.Problems);
        Assert.False(preview.HasErrors);

        ImportRow first = preview.Valid[0];
        Assert.Equal(2, first.Line);
        Assert.Equal("12341QWWER1234", first.Registration);
        Assert.Equal("Maria", first.Name);
        Assert.Equal("3A", first.Turma);
        Assert.Empty(first.Extras);
    }

    [Fact]
    public void Header_names_accept_accents_case_spaces_and_commas()
    {
        ImportPreview preview = Run(Lines(
            "Matrícula,Nome Completo,Turma",
            "abc123,Ana,1A"));

        ImportRow row = Assert.Single(preview.Valid);
        Assert.Equal("ABC123", row.Registration);
        Assert.Equal("Ana", row.Name);
        Assert.Equal("1A", row.Turma);
    }

    [Fact]
    public void Header_aliases_work()
    {
        ImportPreview preview = Run(Lines("MAT;ALUNO", "abc123;Ana"));
        ImportRow row = Assert.Single(preview.Valid);
        Assert.Equal("ABC123", row.Registration);
        Assert.Equal("Ana", row.Name);
    }

    [Fact]
    public void Only_the_registration_column_is_required()
    {
        ImportPreview preview = Run(Lines("matricula", "ABC123", "ABC124"));
        Assert.Equal(2, preview.ValidCount);
        Assert.All(preview.Valid, r => Assert.Null(r.Name));
    }

    [Fact]
    public void Other_columns_become_extras_and_empty_values_are_skipped()
    {
        ImportPreview preview = Run(Lines(
            "matricula;nome;curso;turno",
            "AAA111;Ana;Informática;Manhã",
            "AAA112;Bia;;Tarde"));

        Assert.Equal("Informática", preview.Valid[0].Extras["curso"]);
        Assert.Equal("Manhã", preview.Valid[0].Extras["turno"]);
        Assert.False(preview.Valid[1].Extras.ContainsKey("curso"));
        Assert.Equal("Tarde", preview.Valid[1].Extras["turno"]);
    }

    [Fact]
    public void Quoted_names_may_contain_the_delimiter()
    {
        ImportPreview preview = Run(Lines("matricula;nome", "ABC123;\"Silva; Maria\""));
        Assert.Equal("Silva; Maria", Assert.Single(preview.Valid).Name);
    }

    [Fact]
    public void Latin1_and_bom_files_are_read()
    {
        byte[] latin1 = Encoding.Latin1.GetBytes("matrícula;nome\r\nABC123;João");
        ImportPreview a = VoterImporter.Analyze(latin1, new HashSet<string>());
        Assert.Equal("João", Assert.Single(a.Valid).Name);

        byte[] bom = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("matricula;nome\r\nABC123;Ana")];
        ImportPreview b = VoterImporter.Analyze(bom, new HashSet<string>());
        Assert.Equal("ABC123", Assert.Single(b.Valid).Registration);
    }

    [Fact]
    public void Blank_lines_are_skipped_but_line_numbers_are_kept()
    {
        ImportPreview preview = Run("matricula\r\n\r\nABC123\r\n\r\nABC124");

        Assert.Equal(2, preview.TotalRows);
        Assert.Equal(new[] { 3, 5 }, preview.Valid.Select(r => r.Line).ToArray());
    }

    [Fact]
    public void Header_only_file_has_no_rows()
    {
        ImportPreview preview = Run("matricula;nome");
        Assert.Equal(0, preview.TotalRows);
        Assert.Empty(preview.Valid);
        Assert.False(preview.HasErrors);
    }

    // ------------------------------------------------------------------ problemas por linha

    [Fact]
    public void Invalid_rows_are_reported_with_line_and_reason()
    {
        ImportPreview preview = Run(Lines(
            "matricula;nome",
            ";Maria",
            "AB;Ana",
            "JOÃO1;Fulano",
            $"OK1234;{new string('n', 101)}"));

        Assert.Equal(0, preview.ValidCount);
        Assert.Equal(4, preview.ErrorCount);
        Assert.True(preview.HasErrors);
        Assert.All(preview.Problems, p => Assert.Equal(ImportProblemKind.Invalid, p.Kind));
        Assert.Equal(new[] { 2, 3, 4, 5 }, preview.Problems.Select(p => p.Line).ToArray());
        Assert.Contains("vazia", preview.Problems[0].Message);
    }

    [Fact]
    public void Valid_rows_survive_next_to_invalid_ones()
    {
        ImportPreview preview = Run(Lines("matricula", "ABC123", "A B", "ABC124"));

        Assert.Equal(new[] { "ABC123", "ABC124" }, preview.Valid.Select(r => r.Registration).ToArray());
        Assert.Single(preview.Problems);
    }

    [Fact]
    public void Repeated_registration_in_the_file_is_flagged_on_the_later_line()
    {
        ImportPreview preview = Run(Lines(
            "matricula;nome",
            "AAA111;Ana",
            "BBB222;Bia",
            "aaa111;Outra"));

        Assert.Equal(2, preview.ValidCount);
        ImportProblem problem = Assert.Single(preview.Problems);
        Assert.Equal(ImportProblemKind.DuplicateInFile, problem.Kind);
        Assert.Equal(4, problem.Line);
        Assert.Contains("linha 2", problem.Message);
        Assert.True(preview.HasErrors);
    }

    [Fact]
    public void Already_registered_voters_are_ignored_and_are_not_errors()
    {
        ImportPreview preview = Run(Lines("matricula", "EXIST001", "NEW0001"), "exist001");

        Assert.Equal(new[] { "NEW0001" }, preview.Valid.Select(r => r.Registration).ToArray());
        Assert.Equal(1, preview.AlreadyRegisteredCount);
        Assert.Equal(0, preview.ErrorCount);
        Assert.False(preview.HasErrors);
        Assert.Equal(ImportProblemKind.AlreadyRegistered, preview.Problems[0].Kind);
    }

    [Fact]
    public void Cells_beyond_the_header_are_an_error_only_when_not_blank()
    {
        ImportPreview preview = Run(Lines(
            "matricula;nome",
            "ABC123;Ana;Sobrou",
            "ABC124;Bia;"));

        Assert.Equal(new[] { "ABC124" }, preview.Valid.Select(r => r.Registration).ToArray());
        ImportProblem problem = Assert.Single(preview.Problems);
        Assert.Equal(2, problem.Line);
        Assert.Contains("colunas", problem.Message);
    }

    [Fact]
    public void Too_long_extra_value_is_an_error_on_that_row()
    {
        ImportPreview preview = Run(Lines(
            "matricula;obs",
            $"ABC123;{new string('x', 201)}",
            "ABC124;ok"));

        Assert.Single(preview.Valid);
        Assert.Single(preview.Problems);
    }

    // ------------------------------------------------------------------ erros que impedem ler o arquivo

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n  \r\n")]
    public void Empty_file_is_rejected(string csv)
    {
        Assert.Throws<InvalidDataException>(() => Run(csv));
    }

    [Fact]
    public void Missing_registration_column_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => Run(Lines("nome;turma", "Ana;3A")));
    }

    [Fact]
    public void Too_many_extra_columns_is_rejected()
    {
        string header = "matricula;" + string.Join(';', Enumerable.Range(1, 21).Select(i => $"c{i}"));
        Assert.Throws<InvalidDataException>(() => Run(header));
    }

    [Fact]
    public void Too_many_rows_is_rejected_but_the_limit_itself_is_accepted()
    {
        string Build(int count) =>
            "matricula\r\n" + string.Join("\r\n", Enumerable.Range(1, count).Select(i => $"ABC{i:D6}"));

        Assert.Equal(CsvParser.MaxRows, Run(Build(CsvParser.MaxRows)).ValidCount);
        Assert.Throws<InvalidDataException>(() => Run(Build(CsvParser.MaxRows + 1)));
    }

    // ------------------------------------------------------------------ extras em JSON

    [Fact]
    public void Extras_round_trip_through_json()
    {
        var extras = new Dictionary<string, string> { ["curso"] = "Informática", ["turno"] = "Manhã" };

        string? json = VoterImporter.SerializeExtras(extras);
        var back = VoterImporter.ParseExtras(json);

        Assert.Equal(2, back.Count);
        Assert.Equal("Informática", back["curso"]);
        Assert.Equal("Manhã", back["turno"]);
    }

    [Fact]
    public void Empty_extras_are_stored_as_null_and_bad_json_reads_as_empty()
    {
        Assert.Null(VoterImporter.SerializeExtras(null));
        Assert.Null(VoterImporter.SerializeExtras(new Dictionary<string, string>()));
        Assert.Empty(VoterImporter.ParseExtras(null));
        Assert.Empty(VoterImporter.ParseExtras("isto não é json"));
    }

    [Fact]
    public void Extras_limits_are_enforced()
    {
        Assert.Throws<ArgumentException>(() => VoterImporter.SerializeExtras(
            new Dictionary<string, string> { ["k"] = new string('v', 201) }));
        Assert.Throws<ArgumentException>(() => VoterImporter.SerializeExtras(
            new Dictionary<string, string> { [new string('k', 51)] = "v" }));
        Assert.Throws<ArgumentException>(() => VoterImporter.SerializeExtras(
            Enumerable.Range(1, 21).ToDictionary(i => $"c{i}", i => "v")));
    }
}
