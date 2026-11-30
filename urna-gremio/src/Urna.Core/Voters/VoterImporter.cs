using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Urna.Core.Voters;

/// <summary>Uma linha válida da planilha, pronta para ser importada.</summary>
public sealed record ImportRow(
    int Line,
    string Registration,
    string? Name,
    string? Turma,
    IReadOnlyDictionary<string, string> Extras);

public enum ImportProblemKind
{
    /// <summary>Dado inválido na linha (matrícula, tamanho, colunas a mais...).</summary>
    Invalid,

    /// <summary>A matrícula já apareceu antes no próprio arquivo.</summary>
    DuplicateInFile,

    /// <summary>A matrícula já está cadastrada (será ignorada, não é erro do arquivo).</summary>
    AlreadyRegistered,
}

public sealed record ImportProblem(int Line, string? Registration, ImportProblemKind Kind, string Message);

/// <summary>
/// Resultado da leitura do CSV, <b>sem gravar nada</b>. O master decide: importar só as linhas válidas
/// ou corrigir a planilha e reimportar.
/// </summary>
public sealed record ImportPreview(int TotalRows, IReadOnlyList<ImportRow> Valid, IReadOnlyList<ImportProblem> Problems)
{
    public int ValidCount => Valid.Count;

    /// <summary>Linhas com erro de verdade (inválidas ou repetidas no arquivo).</summary>
    public int ErrorCount => Problems.Count(p => p.Kind != ImportProblemKind.AlreadyRegistered);

    public int AlreadyRegisteredCount => Problems.Count(p => p.Kind == ImportProblemKind.AlreadyRegistered);

    public bool HasErrors => ErrorCount > 0;
}

public sealed record ImportResult(int Imported, int SkippedAlreadyRegistered, int NotImportedBecauseOfErrors);

internal static class VoterImporter
{
    private static readonly HashSet<string> RegistrationKeys = ["matricula", "mat", "matr", "registro"];
    private static readonly HashSet<string> NameKeys = ["nome", "nomecompleto", "aluno"];
    private const string TurmaKey = "turma";

    /// <summary>
    /// Lê o CSV. <paramref name="existing"/> são as matrículas já cadastradas (em maiúsculas).
    /// Erros que impedem ler o arquivo inteiro (vazio, sem coluna de matrícula, grande demais) viram
    /// <see cref="InvalidDataException"/>; erros de linha ficam em <see cref="ImportPreview.Problems"/>.
    /// </summary>
    public static ImportPreview Analyze(byte[] fileBytes, ISet<string> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);

        string text = CsvParser.Decode(fileBytes);
        char delimiter = CsvParser.DetectDelimiter(text);
        List<CsvRecord> records = CsvParser.Parse(text, delimiter);

        int headerIndex = records.FindIndex(r => !IsBlank(r));
        if (headerIndex < 0)
            throw new InvalidDataException("O arquivo está vazio.");

        CsvRecord header = records[headerIndex];
        int registrationIndex = -1, nameIndex = -1, turmaIndex = -1;
        var extraColumns = new List<(int Index, string Name)>();

        for (int i = 0; i < header.Cells.Count; i++)
        {
            string raw = header.Cells[i].Trim();
            if (raw.Length == 0)
                continue;

            string key = HeaderKey(raw);
            if (registrationIndex < 0 && RegistrationKeys.Contains(key))
                registrationIndex = i;
            else if (nameIndex < 0 && NameKeys.Contains(key))
                nameIndex = i;
            else if (turmaIndex < 0 && key == TurmaKey)
                turmaIndex = i;
            else
                extraColumns.Add((i, raw));
        }

        if (registrationIndex < 0)
            throw new InvalidDataException("Não encontrei a coluna \"matricula\" na primeira linha do arquivo.");
        if (extraColumns.Count > VoterRules.MaxExtraColumns)
            throw new InvalidDataException($"O arquivo tem colunas extras demais (limite: {VoterRules.MaxExtraColumns}).");
        if (extraColumns.Any(c => c.Name.Length > VoterRules.MaxExtraKeyLength))
            throw new InvalidDataException($"O nome de uma coluna passa de {VoterRules.MaxExtraKeyLength} caracteres.");

        List<CsvRecord> rows = records.Skip(headerIndex + 1).Where(r => !IsBlank(r)).ToList();
        if (rows.Count > CsvParser.MaxRows)
            throw new InvalidDataException($"O arquivo tem linhas demais (limite: {CsvParser.MaxRows}).");

        var valid = new List<ImportRow>();
        var problems = new List<ImportProblem>();
        var seenInFile = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (CsvRecord row in rows)
        {
            string rawRegistration = Cell(row, registrationIndex);

            if (HasCellsBeyondHeader(row, header.Cells.Count))
            {
                problems.Add(Invalid(row.Line, rawRegistration, "A linha tem mais colunas do que o cabeçalho."));
                continue;
            }

            if (!VoterRules.TryNormalizeRegistration(rawRegistration, out string registration, out string error))
            {
                problems.Add(Invalid(row.Line, rawRegistration, error));
                continue;
            }

            string? name;
            string? turma;
            Dictionary<string, string> extras;
            try
            {
                name = VoterRules.NormalizeName(Cell(row, nameIndex));
                turma = VoterRules.NormalizeTurma(Cell(row, turmaIndex));
                extras = BuildExtras(row, extraColumns);
            }
            catch (ArgumentException ex)
            {
                problems.Add(Invalid(row.Line, registration, ex.Message));
                continue;
            }

            if (seenInFile.TryGetValue(registration, out int firstLine))
            {
                problems.Add(new ImportProblem(row.Line, registration, ImportProblemKind.DuplicateInFile,
                    $"Matrícula repetida no arquivo (já aparece na linha {firstLine})."));
                continue;
            }

            seenInFile[registration] = row.Line;

            if (existing.Contains(registration))
            {
                problems.Add(new ImportProblem(row.Line, registration, ImportProblemKind.AlreadyRegistered,
                    "Matrícula já cadastrada (será ignorada)."));
                continue;
            }

            valid.Add(new ImportRow(row.Line, registration, name, turma, extras));
        }

        return new ImportPreview(rows.Count, valid, problems);
    }

    /// <summary>Converte os dados extras em JSON (ou <c>null</c> se não houver), conferindo os limites.</summary>
    public static string? SerializeExtras(IReadOnlyDictionary<string, string>? extras)
    {
        if (extras is null || extras.Count == 0)
            return null;

        if (extras.Count > VoterRules.MaxExtraColumns)
            throw new ArgumentException($"No máximo {VoterRules.MaxExtraColumns} dados extras por eleitor.");

        var copy = new Dictionary<string, string>();
        foreach ((string key, string value) in extras)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > VoterRules.MaxExtraKeyLength)
                throw new ArgumentException("Nome de dado extra inválido.");
            if (value is null || value.Length > VoterRules.MaxExtraValueLength)
                throw new ArgumentException($"O valor de \"{key}\" é longo demais (máximo {VoterRules.MaxExtraValueLength}).");
            copy[key] = value;
        }

        return JsonSerializer.Serialize(copy);
    }

    public static IReadOnlyDictionary<string, string> ParseExtras(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>();

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    // ------------------------------------------------------------------------------------------

    private static ImportProblem Invalid(int line, string? registration, string message)
    {
        string? shown = string.IsNullOrWhiteSpace(registration)
            ? null
            : (registration.Length > 40 ? registration[..40] : registration);
        return new ImportProblem(line, shown, ImportProblemKind.Invalid, message);
    }

    private static bool IsBlank(CsvRecord record) => record.Cells.All(string.IsNullOrWhiteSpace);

    private static string Cell(CsvRecord record, int index) =>
        index >= 0 && index < record.Cells.Count ? record.Cells[index].Trim() : string.Empty;

    private static bool HasCellsBeyondHeader(CsvRecord record, int headerCount)
    {
        for (int i = headerCount; i < record.Cells.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(record.Cells[i]))
                return true;
        }

        return false;
    }

    private static Dictionary<string, string> BuildExtras(CsvRecord row, List<(int Index, string Name)> columns)
    {
        var extras = new Dictionary<string, string>();
        foreach ((int index, string name) in columns)
        {
            string value = Cell(row, index);
            if (value.Length == 0)
                continue;
            if (value.Length > VoterRules.MaxExtraValueLength)
                throw new ArgumentException(
                    $"O valor da coluna \"{name}\" é longo demais (máximo {VoterRules.MaxExtraValueLength}).");
            extras[name] = value;
        }

        return extras;
    }

    /// <summary>"Matrícula", " MATRICULA " e "matricula" viram a mesma chave (minúsculas, sem acento e sem símbolos).</summary>
    private static string HeaderKey(string header)
    {
        string decomposed = header.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }
}
