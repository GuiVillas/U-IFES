using System.Security.Cryptography;
using System.Text.Json;
using Urna.Core.Security;

namespace Urna.Core.Storage;

/// <summary>
/// Arquivo <c>eleicao.meta</c>: salts e parâmetros do KDF. NÃO é secreto, mas sem ele o banco não abre.
/// Fazer backup junto com o <c>eleicao.db</c>.
/// </summary>
public sealed class VaultMeta
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public int Version { get; set; } = 1;
    public int MemoryKb { get; set; }
    public int Iterations { get; set; }
    public int Parallelism { get; set; }
    public byte[] Salt1 { get; set; } = [];
    public byte[] Salt2 { get; set; } = [];
    public byte[] DbSalt { get; set; } = [];

    public KdfParams ToKdfParams() => new(MemoryKb, Iterations, Parallelism);

    internal static VaultMeta CreateNew(KdfParams kdf) => new()
    {
        MemoryKb = kdf.MemoryKb,
        Iterations = kdf.Iterations,
        Parallelism = kdf.Parallelism,
        Salt1 = RandomNumberGenerator.GetBytes(16),
        Salt2 = RandomNumberGenerator.GetBytes(16),
        DbSalt = RandomNumberGenerator.GetBytes(32),
    };

    public static VaultMeta Load(string path)
    {
        VaultMeta? meta;
        try
        {
            meta = JsonSerializer.Deserialize<VaultMeta>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Arquivo de metadados da eleição inválido.");
        }

        if (meta is null || meta.Version != 1 ||
            meta.Salt1.Length < 16 || meta.Salt2.Length < 16 || meta.DbSalt.Length < 16)
            throw new InvalidDataException("Arquivo de metadados da eleição inválido.");

        try
        {
            meta.ToKdfParams().Validate();
        }
        catch (ArgumentException)
        {
            throw new InvalidDataException("Arquivo de metadados da eleição inválido.");
        }

        return meta;
    }

    /// <summary>Grava de forma atômica (arquivo temporário + troca).</summary>
    public void Save(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
