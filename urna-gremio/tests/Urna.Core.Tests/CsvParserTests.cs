using System.Text;
using Urna.Core.Voters;

namespace Urna.Core.Tests;

public class CsvParserTests
{
    // ------------------------------------------------------------------ decodificação

    [Fact]
    public void Utf8_without_bom_is_decoded()
    {
        Assert.Equal("João;Maria", CsvParser.Decode(Encoding.UTF8.GetBytes("João;Maria")));
    }

    [Fact]
    public void Utf8_bom_is_removed()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("João")];
        Assert.Equal("João", CsvParser.Decode(bytes));
    }

    [Fact]
    public void Latin1_files_from_excel_are_decoded()
    {
        byte[] bytes = Encoding.Latin1.GetBytes("João;Conceição");
        Assert.Equal("João;Conceição", CsvParser.Decode(bytes));
    }

    [Fact]
    public void Utf16_with_bom_is_decoded()
    {
        byte[] bytes = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\tb")];
        Assert.Equal("a\tb", CsvParser.Decode(bytes));
    }

    [Fact]
    public void Files_over_5_mb_are_rejected()
    {
        Assert.Throws<InvalidDataException>(() => CsvParser.Decode(new byte[CsvParser.MaxBytes + 1]));
    }

    // ------------------------------------------------------------------ separador

    [Theory]
    [InlineData("a;b;c\n1;2;3", ';')]
    [InlineData("a,b,c\n1,2,3", ',')]
    [InlineData("a\tb\tc\n1\t2\t3", '\t')]
    [InlineData("matricula", ';')]
    [InlineData("\n\na,b", ',')]
    [InlineData("\"a,b\";c", ';')]
    public void Delimiter_is_detected_from_the_header_line(string text, char expected)
    {
        Assert.Equal(expected, CsvParser.DetectDelimiter(text));
    }

    // ------------------------------------------------------------------ leitura

    private static string[][] Cells(string text, char delimiter) =>
        CsvParser.Parse(text, delimiter).Select(r => r.Cells.ToArray()).ToArray();

    [Fact]
    public void Simple_records_with_any_line_ending()
    {
        string[][] rows = Cells("a;b\r\nc;d\ne;f\rg;h", ';');

        Assert.Equal(4, rows.Length);
        Assert.Equal(new[] { "a", "b" }, rows[0]);
        Assert.Equal(new[] { "c", "d" }, rows[1]);
        Assert.Equal(new[] { "e", "f" }, rows[2]);
        Assert.Equal(new[] { "g", "h" }, rows[3]);
    }

    [Fact]
    public void Trailing_newline_does_not_create_an_extra_record()
    {
        Assert.Single(CsvParser.Parse("a;b\n", ';'));
        Assert.Single(CsvParser.Parse("a;b", ';'));
    }

    [Fact]
    public void Empty_cells_are_kept()
    {
        Assert.Equal(new[] { "a", "", "c", "" }, Cells("a;;c;", ';')[0]);
    }

    [Fact]
    public void Quoted_cells_can_contain_the_delimiter_quotes_and_line_breaks()
    {
        string[][] rows = Cells("\"Silva; Maria\";\"disse \"\"oi\"\"\";\"linha1\nlinha2\"", ';');

        Assert.Single(rows);
        Assert.Equal(new[] { "Silva; Maria", "disse \"oi\"", "linha1\nlinha2" }, rows[0]);
    }

    [Fact]
    public void Line_numbers_follow_the_file_even_with_breaks_inside_quotes_and_blank_lines()
    {
        var records = CsvParser.Parse("a;b\n\"x\ny\";z\nlast;row", ';');

        Assert.Equal(3, records.Count);
        Assert.Equal(1, records[0].Line);
        Assert.Equal(2, records[1].Line);
        Assert.Equal(4, records[2].Line);

        var withBlank = CsvParser.Parse("a\n\nb", ';');
        Assert.Equal(new[] { 1, 2, 3 }, withBlank.Select(r => r.Line).ToArray());
    }

    [Fact]
    public void Unclosed_quote_is_an_error()
    {
        Assert.Throws<InvalidDataException>(() => CsvParser.Parse("a;\"b\nc;d", ';'));
    }
}
