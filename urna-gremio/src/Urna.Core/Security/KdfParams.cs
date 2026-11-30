namespace Urna.Core.Security;

/// <summary>Parâmetros do Argon2id.</summary>
/// <param name="MemoryKb">Memória em KiB.</param>
/// <param name="Iterations">Número de passadas.</param>
/// <param name="Parallelism">Grau de paralelismo.</param>
public sealed record KdfParams(int MemoryKb, int Iterations, int Parallelism)
{
    /// <summary>Uso real: 64 MiB, 3 passadas, 2 threads (algumas centenas de ms num notebook comum).</summary>
    public static KdfParams Default { get; } = new(65536, 3, 2);

    /// <summary>Só para testes automatizados (rápido, NÃO usar em produção).</summary>
    public static KdfParams ForTests { get; } = new(1024, 1, 1);

    /// <summary>Valida os parâmetros, inclusive limites para não aceitar valores absurdos vindos de arquivo.</summary>
    public void Validate()
    {
        if (Parallelism < 1 || Parallelism > 16)
            throw new ArgumentOutOfRangeException(nameof(Parallelism), "Paralelismo fora do intervalo permitido (1 a 16).");
        if (Iterations < 1 || Iterations > 100)
            throw new ArgumentOutOfRangeException(nameof(Iterations), "Iterações fora do intervalo permitido (1 a 100).");
        if (MemoryKb < 8 * Parallelism || MemoryKb > 1_048_576)
            throw new ArgumentOutOfRangeException(nameof(MemoryKb), "Memória fora do intervalo permitido.");
    }
}
