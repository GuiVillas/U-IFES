using Microsoft.Data.Sqlite;
using Urna.Core.Elections;
using Urna.Core.Security;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Slates;

/// <summary>
/// Cadastro de chapas (número, nome, slogan, foto e integrantes). Somente master, e somente com a
/// eleição em preparação. Cada alteração grava os dados e o log juntos.
/// </summary>
public sealed class SlateService
{
    private readonly ElectionVault _vault;
    private readonly UserService _users;

    public SlateService(ElectionVault vault, UserService users)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
    }

    private object Gate => _vault.SyncRoot;

    private SqliteConnection Db => _vault.Connection;

    // ------------------------------------------------------------------------------------------

    public SlateInfo Create(
        Session session, string number, string name, string? slogan = null,
        IEnumerable<SlateMember>? members = null, byte[]? photo = null, string? fiscal = null)
    {
        lock (Gate)
        {
            Prepare(session);

            string cleanNumber = SlateRules.NormalizeNumber(number, ReadDigits());
            string cleanName = SlateRules.NormalizeName(name);
            string? cleanSlogan = SlateRules.NormalizeSlogan(slogan);
            string? cleanFiscal = SlateRules.NormalizeFiscal(fiscal);
            IReadOnlyList<SlateMember> cleanMembers = SlateRules.NormalizeMembers(members);
            if (photo is not null)
                SlateRules.ValidatePhoto(photo);

            if (NumberExists(cleanNumber, exceptId: null))
                throw new InvalidOperationException("Já existe uma chapa com este número.");

            string now = Audit.AuditLog.FormatTime(DateTimeOffset.UtcNow);

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx,
                "INSERT INTO chapa (numero, nome, slogan, mesario_nome, foto, criada_em) VALUES ($n, $name, $slogan, $fiscal, $photo, $time);",
                ("$n", cleanNumber), ("$name", cleanName), ("$slogan", cleanSlogan), ("$fiscal", cleanFiscal),
                ("$photo", photo), ("$time", now));
            long id = SqlHelper.ScalarLong(Db, tx, "SELECT last_insert_rowid();");
            InsertMembers(tx, id, cleanMembers);
            _vault.Log.Append(tx, session.Login, "CHAPA_CRIADA",
                $"Número: {cleanNumber}; nome: {cleanName}; integrantes: {cleanMembers.Count}; " +
                $"foto: {(photo is null ? "não" : "sim")}.");
            tx.Commit();

            return ReadSlate(id)!;
        }
    }

    /// <summary>Altera número, nome, slogan e integrantes (substitui a lista). A foto não muda aqui: ver <see cref="SetPhoto"/>.</summary>
    public SlateInfo Update(
        Session session, long id, string number, string name, string? slogan = null,
        IEnumerable<SlateMember>? members = null, string? fiscal = null)
    {
        lock (Gate)
        {
            Prepare(session);

            SlateInfo old = ReadSlate(id) ?? throw new InvalidOperationException("Chapa não encontrada.");

            string cleanNumber = SlateRules.NormalizeNumber(number, ReadDigits());
            string cleanName = SlateRules.NormalizeName(name);
            string? cleanSlogan = SlateRules.NormalizeSlogan(slogan);
            string? cleanFiscal = SlateRules.NormalizeFiscal(fiscal);
            IReadOnlyList<SlateMember> cleanMembers = SlateRules.NormalizeMembers(members);

            if (NumberExists(cleanNumber, exceptId: id))
                throw new InvalidOperationException("Já existe uma chapa com este número.");

            string numberText = old.Number == cleanNumber ? cleanNumber : $"{old.Number} -> {cleanNumber}";
            string nameText = old.Name == cleanName ? cleanName : $"{old.Name} -> {cleanName}";

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx,
                "UPDATE chapa SET numero = $n, nome = $name, slogan = $slogan, mesario_nome = $fiscal WHERE id = $id;",
                ("$n", cleanNumber), ("$name", cleanName), ("$slogan", cleanSlogan), ("$fiscal", cleanFiscal), ("$id", id));
            SqlHelper.Exec(Db, tx, "DELETE FROM chapa_integrante WHERE chapa_id = $id;", ("$id", id));
            InsertMembers(tx, id, cleanMembers);
            _vault.Log.Append(tx, session.Login, "CHAPA_ALTERADA",
                $"Número: {numberText}; nome: {nameText}; integrantes: {cleanMembers.Count}.");
            tx.Commit();

            return ReadSlate(id)!;
        }
    }

    /// <summary>Define a foto da chapa; <c>null</c> remove a foto.</summary>
    public void SetPhoto(Session session, long id, byte[]? photo)
    {
        lock (Gate)
        {
            Prepare(session);

            SlateInfo slate = ReadSlate(id) ?? throw new InvalidOperationException("Chapa não encontrada.");
            if (photo is not null)
                SlateRules.ValidatePhoto(photo);

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "UPDATE chapa SET foto = $photo WHERE id = $id;", ("$photo", photo), ("$id", id));
            _vault.Log.Append(tx, session.Login, "CHAPA_FOTO",
                $"Chapa {slate.Number}: foto {(photo is null ? "removida" : "definida")}.");
            tx.Commit();
        }
    }

    public void Delete(Session session, long id)
    {
        lock (Gate)
        {
            Prepare(session);

            SlateInfo slate = ReadSlate(id) ?? throw new InvalidOperationException("Chapa não encontrada.");

            using SqliteTransaction tx = Db.BeginTransaction();
            SqlHelper.Exec(Db, tx, "DELETE FROM chapa WHERE id = $id;", ("$id", id)); // integrantes saem em cascata
            _vault.Log.Append(tx, session.Login, "CHAPA_REMOVIDA", $"Número: {slate.Number}; nome: {slate.Name}.");
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------------------------------
    // Leitura (somente master por enquanto)
    // ------------------------------------------------------------------------------------------

    public IReadOnlyList<SlateInfo> List(Session session)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageSlates);
            return ListInternal();
        }
    }

    internal IReadOnlyList<SlateInfo> ListInternal()
    {
        var ids = new List<long>();
        using (SqliteCommand cmd = Db.CreateCommand())
        {
            cmd.CommandText = "SELECT id FROM chapa ORDER BY numero ASC;";
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
                ids.Add(r.GetInt64(0));
        }

        return ids.Select(id => ReadSlate(id)!).ToList();
    }

    public SlateInfo? Get(Session session, long id)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageSlates);
            return ReadSlate(id);
        }
    }

    /// <summary>Bytes da foto (PNG ou JPEG) ou <c>null</c> se a chapa não tem foto.</summary>
    public byte[]? GetPhoto(Session session, long id)
    {
        lock (Gate)
        {
            _users.Authorize(session, Permission.ManageSlates);

            using SqliteCommand cmd = Db.CreateCommand();
            cmd.CommandText = "SELECT foto FROM chapa WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            using SqliteDataReader r = cmd.ExecuteReader();
            if (!r.Read())
                throw new InvalidOperationException("Chapa não encontrada.");
            return r.IsDBNull(0) ? null : r.GetFieldValue<byte[]>(0);
        }
    }

    // ------------------------------------------------------------------------------------------
    // Internos (sempre chamados dentro do lock e fora de transações abertas, exceto InsertMembers)
    // ------------------------------------------------------------------------------------------

    private void Prepare(Session session)
    {
        _users.Authorize(session, Permission.ManageSlates);
        ElectionStateMapping.RequirePreparation(Db);
    }

    private int ReadDigits() =>
        (int)SqlHelper.ScalarLong(Db, null, "SELECT digitos_chapa FROM eleicao WHERE id = 1;");

    private bool NumberExists(string number, long? exceptId) =>
        SqlHelper.ScalarLong(Db, null, "SELECT count(*) FROM chapa WHERE numero = $n AND id <> $id;",
            ("$n", number), ("$id", exceptId ?? -1)) > 0;

    private void InsertMembers(SqliteTransaction tx, long slateId, IReadOnlyList<SlateMember> members)
    {
        for (int i = 0; i < members.Count; i++)
        {
            SqlHelper.Exec(Db, tx,
                "INSERT INTO chapa_integrante (chapa_id, ordem, cargo, nome) VALUES ($slate, $order, $title, $name);",
                ("$slate", slateId), ("$order", i), ("$title", members[i].Title), ("$name", members[i].Name));
        }
    }

    private SlateInfo? ReadSlate(long id)
    {
        string? number = null;
        string? name = null;
        string? slogan = null;
        string? fiscal = null;
        bool hasPhoto = false;
        bool found = false;

        using (SqliteCommand cmd = Db.CreateCommand())
        {
            cmd.CommandText = "SELECT numero, nome, slogan, foto IS NOT NULL, mesario_nome FROM chapa WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            using SqliteDataReader r = cmd.ExecuteReader();
            if (r.Read())
            {
                found = true;
                number = r.GetString(0);
                name = r.GetString(1);
                slogan = r.IsDBNull(2) ? null : r.GetString(2);
                hasPhoto = r.GetInt64(3) == 1;
                fiscal = r.IsDBNull(4) ? null : r.GetString(4);
            }
        }

        if (!found)
            return null;

        var members = new List<SlateMember>();
        using (SqliteCommand cmd = Db.CreateCommand())
        {
            cmd.CommandText = "SELECT nome, cargo FROM chapa_integrante WHERE chapa_id = $id ORDER BY ordem ASC;";
            cmd.Parameters.AddWithValue("$id", id);
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
                members.Add(new SlateMember(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)));
        }

        return new SlateInfo(id, number!, name!, slogan, hasPhoto, members, fiscal);
    }
}
