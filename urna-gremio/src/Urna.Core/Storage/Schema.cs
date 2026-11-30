using Microsoft.Data.Sqlite;

namespace Urna.Core.Storage;

/// <summary>Estrutura do banco (versão 1).</summary>
internal static class Schema
{
    public const int CurrentVersion = 1;

    private const string Sql = """
        CREATE TABLE eleicao (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            nome TEXT NOT NULL,
            estado TEXT NOT NULL DEFAULT 'PREPARACAO'
                CHECK (estado IN ('PREPARACAO', 'ABERTA', 'ENCERRADA', 'APURADA')),
            exibir_nome_mesario INTEGER NOT NULL DEFAULT 1 CHECK (exibir_nome_mesario IN (0, 1)),
            permitir_inclusao_na_hora INTEGER NOT NULL DEFAULT 1 CHECK (permitir_inclusao_na_hora IN (0, 1)),
            permitir_voto_branco INTEGER NOT NULL DEFAULT 1 CHECK (permitir_voto_branco = 1),
            digitos_chapa INTEGER NOT NULL DEFAULT 2 CHECK (digitos_chapa BETWEEN 1 AND 6),
            criada_em TEXT NOT NULL
        );

        CREATE TABLE usuario (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            nome TEXT NOT NULL,
            login TEXT NOT NULL UNIQUE COLLATE NOCASE,
            senha_hash TEXT NOT NULL,
            perfil TEXT NOT NULL CHECK (perfil IN ('MASTER', 'MESARIO', 'AUDITOR')),
            ativo INTEGER NOT NULL DEFAULT 1 CHECK (ativo IN (0, 1)),
            tentativas_falhas INTEGER NOT NULL DEFAULT 0,
            bloqueado_ate TEXT,
            criado_em TEXT NOT NULL
        );

        CREATE TABLE chapa (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            numero TEXT NOT NULL UNIQUE,
            nome TEXT NOT NULL,
            slogan TEXT,
            mesario_nome TEXT,
            foto BLOB,
            criada_em TEXT NOT NULL
        );

        CREATE TABLE chapa_integrante (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            chapa_id INTEGER NOT NULL REFERENCES chapa(id) ON DELETE CASCADE,
            ordem INTEGER NOT NULL,
            cargo TEXT,
            nome TEXT NOT NULL
        );

        CREATE TABLE eleitor (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            matricula TEXT NOT NULL UNIQUE COLLATE NOCASE,
            nome TEXT,
            turma TEXT,
            extras_json TEXT,
            origem TEXT NOT NULL CHECK (origem IN ('IMPORTADO', 'MANUAL', 'NA_HORA')),
            status TEXT NOT NULL DEFAULT 'APTO' CHECK (status IN ('APTO', 'LIBERADO', 'VOTOU', 'INAPTO')),
            justificativa TEXT,
            criado_em TEXT NOT NULL
        );

        CREATE TABLE liberacao (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            eleitor_id INTEGER NOT NULL REFERENCES eleitor(id),
            bilhete BLOB NOT NULL UNIQUE,
            criada_em TEXT NOT NULL,
            expira_em TEXT NOT NULL,
            situacao TEXT NOT NULL DEFAULT 'ATIVA' CHECK (situacao IN ('ATIVA', 'CONCLUIDA', 'CANCELADA'))
        );

        CREATE TABLE urna_pareamento (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            chave BLOB NOT NULL,
            criada_em TEXT NOT NULL
        );

        CREATE TABLE chave_eleicao (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            publica BLOB NOT NULL,
            privada_cifrada BLOB NOT NULL,
            salt1 BLOB NOT NULL,
            salt2 BLOB NOT NULL,
            salt_chave BLOB NOT NULL,
            kdf_memoria INTEGER NOT NULL,
            kdf_iteracoes INTEGER NOT NULL,
            kdf_paralelismo INTEGER NOT NULL,
            criada_em TEXT NOT NULL
        );

        CREATE TABLE apuracao (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            json TEXT NOT NULL,
            apurada_em TEXT NOT NULL
        );

        CREATE TABLE log_auditoria (
            seq INTEGER PRIMARY KEY,
            data_hora TEXT NOT NULL,
            usuario TEXT NOT NULL,
            acao TEXT NOT NULL,
            detalhes TEXT NOT NULL,
            hash_anterior BLOB NOT NULL,
            hash BLOB NOT NULL
        );

        CREATE TRIGGER log_auditoria_sem_update
        BEFORE UPDATE ON log_auditoria
        BEGIN
            SELECT RAISE(ABORT, 'O log de auditoria é imutável.');
        END;

        CREATE TRIGGER log_auditoria_sem_delete
        BEFORE DELETE ON log_auditoria
        BEGIN
            SELECT RAISE(ABORT, 'O log de auditoria é imutável.');
        END;

        PRAGMA user_version = 1;
        """;

    public static void Apply(SqliteConnection connection)
    {
        using SqliteTransaction tx = connection.BeginTransaction();
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = Sql;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
}
