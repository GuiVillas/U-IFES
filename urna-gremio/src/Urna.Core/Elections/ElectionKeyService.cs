using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Urna.Core.Audit;
using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;
using Urna.Core.Voting;

namespace Urna.Core.Elections;

/// <summary>Parte pública da chave da eleição (a que vai para a urna).</summary>
public sealed record ElectionKeyInfo(byte[] PublicKey, string Fingerprint, string CreatedAt);

/// <summary>
/// Chave da eleição que sela os votos. A pública vai para a urna; a privada fica no banco <b>cifrada pelas senhas dos DOIS
/// masters</b> (como a chave do banco) e só é aberta na apuração. Gerar exige as duas senhas e só vale na preparação.
/// </summary>
public sealed class ElectionKeyService
{
    private const int SaltLength = 16;

    private readonly ElectionVault _vault;
    private readonly UserService _users;
    private readonly KdfParams _kdf;

    public ElectionKeyService(ElectionVault vault, UserService users, KdfParams? kdf = null)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _kdf = kdf ?? KdfParams.Default;
    }

    private object Gate => _vault.SyncRoot;

    private SqliteConnection Db => _vault.Connection;

    /// <summary>A chave pública e a impressão digital, ou <c>null</c> se ainda não foi gerada. Só master.</summary>
    public ElectionKeyInfo? Get(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ConfigureElection);
            return ReadInfo();
        }
    }

    /// <summary>Gera (ou refaz, na preparação) a chave da eleição. Exige as senhas dos dois masters, em qualquer ordem.</summary>
    public CeremonyResult Generate(Session session, string passwordA, string passwordB)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ConfigureElection);
            ElectionStateMapping.RequirePreparation(Db);

            (UserInfo first, UserInfo second) = _users.VerifyMasterPair(passwordA, passwordB);
            bool firstIsLower = first.Id < second.Id;
            string password1 = firstIsLower ? passwordA : passwordB;
            string password2 = firstIsLower ? passwordB : passwordA;

            (byte[] privateKey, byte[] publicKey) = SealedVote.GenerateKeyPair();
            byte[] salt1 = RandomNumberGenerator.GetBytes(SaltLength);
            byte[] salt2 = RandomNumberGenerator.GetBytes(SaltLength);
            byte[] wrapSalt = RandomNumberGenerator.GetBytes(32);
            byte[] wrapKey = KeyDerivation.DeriveElectionKeyWrap(password1, salt1, password2, salt2, wrapSalt, _kdf);

            byte[] nonce = RandomNumberGenerator.GetBytes(SealedVote.NonceLength);
            byte[] wrapped = new byte[SealedVote.NonceLength + SealedVote.PrivateKeyLength + SealedVote.TagLength];
            nonce.CopyTo(wrapped, 0);
            using (var aes = new AesGcm(wrapKey, SealedVote.TagLength))
            {
                aes.Encrypt(nonce, privateKey,
                    wrapped.AsSpan(SealedVote.NonceLength, SealedVote.PrivateKeyLength),
                    wrapped.AsSpan(SealedVote.NonceLength + SealedVote.PrivateKeyLength, SealedVote.TagLength),
                    publicKey);
            }

            CryptographicOperations.ZeroMemory(wrapKey);
            CryptographicOperations.ZeroMemory(privateKey);

            bool replacing = ReadInfo() is not null;
            string headBefore = _vault.Log.HeadHash();

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx,
                "INSERT INTO chave_eleicao (id, publica, privada_cifrada, salt1, salt2, salt_chave, kdf_memoria, " +
                "kdf_iteracoes, kdf_paralelismo, criada_em) VALUES (1, $pub, $priv, $s1, $s2, $sk, $m, $i, $p, $time) " +
                "ON CONFLICT(id) DO UPDATE SET publica = excluded.publica, privada_cifrada = excluded.privada_cifrada, " +
                "salt1 = excluded.salt1, salt2 = excluded.salt2, salt_chave = excluded.salt_chave, " +
                "kdf_memoria = excluded.kdf_memoria, kdf_iteracoes = excluded.kdf_iteracoes, " +
                "kdf_paralelismo = excluded.kdf_paralelismo, criada_em = excluded.criada_em;",
                ("$pub", publicKey), ("$priv", wrapped), ("$s1", salt1), ("$s2", salt2), ("$sk", wrapSalt),
                ("$m", _kdf.MemoryKb), ("$i", _kdf.Iterations), ("$p", _kdf.Parallelism),
                ("$time", AuditLog.FormatTime(DateTimeOffset.UtcNow)));
            _vault.Log.Append(tx, session.Login, replacing ? "CHAVE_ELEICAO_REFEITA" : "CHAVE_ELEICAO_GERADA",
                $"Confirmada por {first.Login} e {second.Login}. Impressão digital: {SealedVote.ShortFingerprint(publicKey)}. " +
                $"Hash do log antes desta ação: {headBefore}.");
            tx.Commit();

            return new CeremonyResult(_vault.Log.HeadHash(), first.Login, second.Login);
        }
    }

    /// <summary>
    /// Abre a chave privada (32 bytes) com as senhas dos dois masters. Usada na apuração (Fase 6) e nos testes.
    /// Quem chama deve zerar o resultado depois do uso. Fica registrado no log.
    /// </summary>
    public byte[] UnlockPrivateKey(Session session, string passwordA, string passwordB)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.OpenCloseElection);

            using SqliteCommand cmd = Db.CreateCommand();
            cmd.CommandText =
                "SELECT publica, privada_cifrada, salt1, salt2, salt_chave, kdf_memoria, kdf_iteracoes, kdf_paralelismo " +
                "FROM chave_eleicao WHERE id = 1;";
            using SqliteDataReader r = cmd.ExecuteReader();
            if (!r.Read())
                throw new InvalidOperationException("A chave da eleição ainda não foi gerada.");

            byte[] publicKey = r.GetFieldValue<byte[]>(0);
            byte[] wrapped = r.GetFieldValue<byte[]>(1);
            byte[] salt1 = r.GetFieldValue<byte[]>(2);
            byte[] salt2 = r.GetFieldValue<byte[]>(3);
            byte[] wrapSalt = r.GetFieldValue<byte[]>(4);
            var kdf = new KdfParams(r.GetInt32(5), r.GetInt32(6), r.GetInt32(7));
            r.Close();

            (UserInfo first, UserInfo second) = _users.VerifyMasterPair(passwordA, passwordB);
            bool firstIsLower = first.Id < second.Id;
            string password1 = firstIsLower ? passwordA : passwordB;
            string password2 = firstIsLower ? passwordB : passwordA;

            byte[] wrapKey = KeyDerivation.DeriveElectionKeyWrap(password1, salt1, password2, salt2, wrapSalt, kdf);
            byte[] privateKey = new byte[SealedVote.PrivateKeyLength];
            try
            {
                using var aes = new AesGcm(wrapKey, SealedVote.TagLength);
                aes.Decrypt(
                    wrapped.AsSpan(0, SealedVote.NonceLength),
                    wrapped.AsSpan(SealedVote.NonceLength, SealedVote.PrivateKeyLength),
                    wrapped.AsSpan(SealedVote.NonceLength + SealedVote.PrivateKeyLength, SealedVote.TagLength),
                    privateKey, publicKey);
            }
            catch (CryptographicException)
            {
                throw new InvalidDataException("A chave privada da eleição está adulterada.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(wrapKey);
            }

            _vault.Log.Append(session.Login, "CHAVE_ELEICAO_ABERTA",
                $"Chave privada aberta por {first.Login} e {second.Login}.");
            return privateKey;
        }
    }

    /// <summary>Há chave gerada? (leitura direta, sem permissão: usada pelas regras internas.)</summary>
    internal bool Exists() => ReadInfo() is not null;

    internal byte[]? ReadPublicKey() => ReadInfo()?.PublicKey;

    private ElectionKeyInfo? ReadInfo()
    {
        using SqliteCommand cmd = Db.CreateCommand();
        cmd.CommandText = "SELECT publica, criada_em FROM chave_eleicao WHERE id = 1;";
        using SqliteDataReader r = cmd.ExecuteReader();
        if (!r.Read())
            return null;

        byte[] publicKey = r.GetFieldValue<byte[]>(0);
        return new ElectionKeyInfo(publicKey, SealedVote.ShortFingerprint(publicKey), r.GetString(1));
    }
}
