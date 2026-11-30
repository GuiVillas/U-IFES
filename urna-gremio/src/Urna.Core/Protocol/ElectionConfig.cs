using System.Buffers.Binary;
using System.Text;
using Urna.Core.Voting;

namespace Urna.Core.Protocol;

public sealed record ConfigMember(string Name, string Title);

/// <summary>Chapa como a urna a mostra. <see cref="Photo"/> é vazia quando a chapa não tem foto.</summary>
public sealed record ConfigSlate(string Number, string Name, string Slogan, byte[] Photo, IReadOnlyList<ConfigMember> Members);

/// <summary>
/// Tudo que a urna precisa saber da eleição: chapas, número de dígitos e a chave pública que sela os votos.
/// Formato binário em PROTOCOL.md (seção "Configuração"); é enviado em pedaços com conferência de SHA-256.
/// </summary>
public sealed record ElectionConfig(
    string ElectionName, int BallotDigits, byte[] PublicKey, IReadOnlyList<ConfigSlate> Slates)
{
    public const byte FormatVersion = 1;
    public const int MaxTotalLength = 32 * 1024 * 1024;
    public const int MaxPhotoLength = 8 * 1024 * 1024;
    public const int MaxStringBytes = 2000;
    public const int MaxMembers = 255;
    public const int MaxSlates = 1000;

    public byte[] Fingerprint => SealedVote.Fingerprint(PublicKey);

    public byte[] Serialize()
    {
        using var stream = new MemoryStream();
        stream.WriteByte(FormatVersion);
        stream.WriteByte(checked((byte)BallotDigits));
        stream.Write(PublicKey);
        WriteString(stream, ElectionName);
        WriteU16(stream, Slates.Count);
        foreach (ConfigSlate slate in Slates)
        {
            WriteString(stream, slate.Number);
            WriteString(stream, slate.Name);
            WriteString(stream, slate.Slogan);
            WriteInt32(stream, slate.Photo.Length);
            stream.Write(slate.Photo);
            stream.WriteByte(checked((byte)slate.Members.Count));
            foreach (ConfigMember member in slate.Members)
            {
                WriteString(stream, member.Name);
                WriteString(stream, member.Title);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Lê e valida. Lança <see cref="InvalidDataException"/> se algo estiver fora do formato ou das regras.</summary>
    public static ElectionConfig Parse(ReadOnlySpan<byte> data)
    {
        int at = 0;
        Need(data, at, 2);
        if (data[0] != FormatVersion)
            throw new InvalidDataException("Versão da configuração desconhecida.");
        int digits = data[1];
        if (digits < 1 || digits > SealedVote.MaxNumberDigits)
            throw new InvalidDataException("Quantidade de dígitos inválida.");
        at = 2;

        Need(data, at, SealedVote.PublicKeyLength);
        byte[] publicKey = data.Slice(at, SealedVote.PublicKeyLength).ToArray();
        at += SealedVote.PublicKeyLength;

        string name = ReadString(data, ref at);
        int count = ReadU16(data, ref at);
        if (count < 1 || count > MaxSlates)
            throw new InvalidDataException("Quantidade de chapas inválida.");

        var slates = new List<ConfigSlate>(count);
        var numbers = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            string number = ReadString(data, ref at);
            if (number.Length != digits || !number.All(c => c is >= '0' and <= '9') || !numbers.Add(number))
                throw new InvalidDataException("Número de chapa inválido ou repetido.");

            string slateName = ReadString(data, ref at);
            if (slateName.Length == 0)
                throw new InvalidDataException("Chapa sem nome.");
            string slogan = ReadString(data, ref at);

            int photoLength = ReadInt32(data, ref at);
            if (photoLength < 0 || photoLength > MaxPhotoLength)
                throw new InvalidDataException("Foto com tamanho inválido.");
            Need(data, at, photoLength);
            byte[] photo = data.Slice(at, photoLength).ToArray();
            at += photoLength;

            Need(data, at, 1);
            int memberCount = data[at++];
            var members = new List<ConfigMember>(memberCount);
            for (int m = 0; m < memberCount; m++)
            {
                string memberName = ReadString(data, ref at);
                string title = ReadString(data, ref at);
                members.Add(new ConfigMember(memberName, title));
            }

            slates.Add(new ConfigSlate(number, slateName, slogan, photo, members));
        }

        if (at != data.Length)
            throw new InvalidDataException("Sobraram bytes no fim da configuração.");

        return new ElectionConfig(name, digits, publicKey, slates);
    }

    /// <summary>Procura uma chapa pelo número digitado; <c>null</c> se não existe (voto nulo).</summary>
    public ConfigSlate? FindSlate(string number) => Slates.FirstOrDefault(s => s.Number == number);

    private static void WriteString(Stream stream, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
        if (bytes.Length > MaxStringBytes)
            throw new ArgumentException("Texto grande demais para a configuração.");
        WriteU16(stream, bytes.Length);
        stream.Write(bytes);
    }

    private static void WriteU16(Stream stream, int value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, checked((ushort)value));
        stream.Write(buffer);
    }

    private static void WriteInt32(Stream stream, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void Need(ReadOnlySpan<byte> data, int at, int count)
    {
        if (count < 0 || at < 0 || at > data.Length || data.Length - at < count)
            throw new InvalidDataException("Configuração incompleta ou malformada.");
    }

    private static int ReadU16(ReadOnlySpan<byte> data, ref int at)
    {
        Need(data, at, 2);
        int value = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
        at += 2;
        return value;
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, ref int at)
    {
        Need(data, at, 4);
        int value = BinaryPrimitives.ReadInt32BigEndian(data[at..]);
        at += 4;
        return value;
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int at)
    {
        int length = ReadU16(data, ref at);
        if (length > MaxStringBytes)
            throw new InvalidDataException("Texto grande demais na configuração.");
        Need(data, at, length);
        try
        {
            string value = new UTF8Encoding(false, true).GetString(data.Slice(at, length));
            at += length;
            return value;
        }
        catch (ArgumentException)
        {
            throw new InvalidDataException("Texto inválido (UTF-8) na configuração.");
        }
    }
}
