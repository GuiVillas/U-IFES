using System.Text;

namespace Urna.Core.Voters;

/// <summary>Uma linha lógica do CSV (pode ocupar várias linhas do arquivo se tiver quebra entre aspas).</summary>
internal sealed record CsvRecord(int Line, IReadOnlyList<string> Cells);

/// <summary>Leitor de CSV simples e tolerante, para planilhas exportadas pelo Excel brasileiro.</summary>
internal static class CsvParser
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxRows = 20_000;

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly byte[] Utf16LittleEndianBom = [0xFF, 0xFE];
    private static readonly byte[] Utf16BigEndianBom = [0xFE, 0xFF];

    /// <summary>
    /// UTF-8 (com ou sem BOM) ou UTF-16 (com BOM). Se não for UTF-8 válido, assume Latin-1,
    /// que é o "ANSI" que o Excel brasileiro costuma gerar.
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaxBytes)
            throw new InvalidDataException("O arquivo é maior que 5 MB.");

        ReadOnlySpan<byte> span = bytes;

        if (span.StartsWith(Utf8Bom.AsSpan()))
            return new UTF8Encoding(false).GetString(span[Utf8Bom.Length..]);
        if (span.StartsWith(Utf16LittleEndianBom.AsSpan()))
            return Encoding.Unicode.GetString(span[Utf16LittleEndianBom.Length..]);
        if (span.StartsWith(Utf16BigEndianBom.AsSpan()))
            return Encoding.BigEndianUnicode.GetString(span[Utf16BigEndianBom.Length..]);

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(span);
        }
    }

    /// <summary>Escolhe entre ponto e vírgula, vírgula e tabulação pela primeira linha (o cabeçalho).</summary>
    public static char DetectDelimiter(string text)
    {
        int semicolons = 0, commas = 0, tabs = 0;
        bool inQuotes = false;

        foreach (char c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (!inQuotes)
            {
                if (c == '\n' || c == '\r')
                {
                    if (semicolons + commas + tabs > 0)
                        break;
                    continue; // ignora linhas vazias no começo
                }

                if (c == ';') semicolons++;
                else if (c == ',') commas++;
                else if (c == '\t') tabs++;
            }
        }

        if (semicolons == 0 && commas == 0 && tabs == 0)
            return ';';
        if (semicolons >= commas && semicolons >= tabs)
            return ';';
        return commas >= tabs ? ',' : '\t';
    }

    public static List<CsvRecord> Parse(string text, char delimiter)
    {
        ArgumentNullException.ThrowIfNull(text);

        var records = new List<CsvRecord>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool inQuotes = false;
        int line = 1;
        int recordStartLine = 1;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (c == '\n')
                        line++;
                    cell.Append(c);
                }
            }
            else if (c == '"' && cell.Length == 0)
            {
                inQuotes = true;
            }
            else if (c == delimiter)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;

                cells.Add(cell.ToString());
                cell.Clear();
                records.Add(new CsvRecord(recordStartLine, cells));
                cells = new List<string>();

                line++;
                recordStartLine = line;

                if (records.Count > MaxRows + 1000)
                    throw new InvalidDataException($"O arquivo tem linhas demais (limite: {MaxRows}).");
            }
            else
            {
                cell.Append(c);
            }
        }

        if (inQuotes)
            throw new InvalidDataException($"Aspas não fechadas no arquivo (a partir da linha {recordStartLine}).");

        if (cell.Length > 0 || cells.Count > 0)
        {
            cells.Add(cell.ToString());
            records.Add(new CsvRecord(recordStartLine, cells));
        }

        return records;
    }
}
