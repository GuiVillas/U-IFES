namespace Urna.Core.Slates;

/// <summary>Integrante de uma chapa (ex.: cargo "Presidente", nome "Maria").</summary>
public sealed record SlateMember(string Name, string? Title = null);

/// <summary>Dados de uma chapa (a foto é lida à parte, com <c>GetPhoto</c>).</summary>
public sealed record SlateInfo(
    long Id,
    string Number,
    string Name,
    string? Slogan,
    bool HasPhoto,
    IReadOnlyList<SlateMember> Members,
    string? Fiscal = null);

/// <summary>Regras de validação dos dados de uma chapa.</summary>
public static class SlateRules
{
    public const int MaxNameLength = 100;
    public const int MaxSloganLength = 200;
    public const int MaxFiscalNameLength = 100;
    public const int MaxMemberNameLength = 100;
    public const int MaxTitleLength = 60;
    public const int MaxMembers = 30;
    public const int MaxPhotoBytes = 5 * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];

    /// <summary>
    /// O número tem exatamente <paramref name="digits"/> dígitos de 0 a 9 (zero à esquerda é mantido)
    /// e não pode ser só zeros.
    /// </summary>
    public static string NormalizeNumber(string? number, int digits)
    {
        string value = (number ?? string.Empty).Trim();

        if (value.Length != digits || !value.All(char.IsAsciiDigit))
            throw new ArgumentException($"O número da chapa deve ter exatamente {digits} dígito(s), somente de 0 a 9.");

        if (value.All(c => c == '0'))
            throw new ArgumentException("O número da chapa não pode ser só zeros.");

        return value;
    }

    public static string NormalizeName(string? name)
    {
        string value = (name ?? string.Empty).Trim();
        if (value.Length == 0)
            throw new ArgumentException("O nome da chapa é obrigatório.");
        if (value.Length > MaxNameLength)
            throw new ArgumentException($"O nome da chapa pode ter no máximo {MaxNameLength} caracteres.");
        return value;
    }

    public static string? NormalizeSlogan(string? slogan)
    {
        string value = (slogan ?? string.Empty).Trim();
        if (value.Length == 0)
            return null;
        if (value.Length > MaxSloganLength)
            throw new ArgumentException($"O slogan pode ter no máximo {MaxSloganLength} caracteres.");
        return value;
    }

    /// <summary>Nome do mesário/fiscal da chapa (opcional): é quem assina o relatório final por ela.</summary>
    public static string? NormalizeFiscal(string? fiscal)
    {
        string value = (fiscal ?? string.Empty).Trim();
        if (value.Length == 0)
            return null;
        if (value.Length > MaxFiscalNameLength)
            throw new ArgumentException($"O nome do mesário da chapa pode ter no máximo {MaxFiscalNameLength} caracteres.");
        return value;
    }

    public static IReadOnlyList<SlateMember> NormalizeMembers(IEnumerable<SlateMember>? members)
    {
        var result = new List<SlateMember>();
        if (members is null)
            return result;

        foreach (SlateMember member in members)
        {
            if (member is null)
                throw new ArgumentException("Integrante inválido.");

            string name = (member.Name ?? string.Empty).Trim();
            if (name.Length == 0)
                throw new ArgumentException("O nome de cada integrante é obrigatório.");
            if (name.Length > MaxMemberNameLength)
                throw new ArgumentException($"O nome de um integrante pode ter no máximo {MaxMemberNameLength} caracteres.");

            string? title = string.IsNullOrWhiteSpace(member.Title) ? null : member.Title.Trim();
            if (title is not null && title.Length > MaxTitleLength)
                throw new ArgumentException($"O cargo de um integrante pode ter no máximo {MaxTitleLength} caracteres.");

            result.Add(new SlateMember(name, title));
        }

        if (result.Count > MaxMembers)
            throw new ArgumentException($"Uma chapa pode ter no máximo {MaxMembers} integrantes.");

        return result;
    }

    /// <summary>Foto PNG ou JPEG de até 5 MB (a tela já entrega a foto recortada e reduzida). O formato é conferido pelo conteúdo, não pela extensão.</summary>
    public static void ValidatePhoto(byte[] photo)
    {
        ArgumentNullException.ThrowIfNull(photo);

        if (photo.Length == 0)
            throw new ArgumentException("A foto está vazia.");
        if (photo.Length > MaxPhotoBytes)
            throw new ArgumentException($"A foto pode ter no máximo {MaxPhotoBytes / (1024 * 1024)} MB.");

        if (!HasSupportedImageSignature(photo))
            throw new ArgumentException("A foto precisa ser um arquivo PNG ou JPEG.");
    }

    /// <summary>Confere pelo conteúdo (e não pela extensão) se o arquivo é PNG ou JPEG.</summary>
    public static bool HasSupportedImageSignature(byte[] photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        return photo.AsSpan().StartsWith(PngSignature.AsSpan()) || photo.AsSpan().StartsWith(JpegSignature.AsSpan());
    }
}
