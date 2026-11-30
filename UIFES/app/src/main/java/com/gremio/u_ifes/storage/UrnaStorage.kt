package com.gremio.u_ifes.storage

import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import com.gremio.u_ifes.protocol.CryptoPrimitives
import com.gremio.u_ifes.protocol.ElectionConfig
import com.gremio.u_ifes.protocol.PairingKey
import com.gremio.u_ifes.protocol.SealedVote
import java.io.File

/**
 * Armazenamento local da Urna Android (AGENTS.md §5.5 e Fase 4d):
 * - Guarda a chave de pareamento e a configuração da eleição (chapas + chave pública).
 * - Guarda os votos selados (125 bytes) em tabela SQLite cujo ID é um BLOB aleatório de 16 bytes
 *   (WITHOUT ROWID, ordenado pelo ID aleatório) e SEM coluna de data/horário, garantindo que
 *   a ordem de gravação na urna nunca possa ser cruzada com a ordem de liberação no notebook.
 */
class UrnaStorage(context: Context) : SQLiteOpenHelper(context, "urna_votos.db", null, 1) {
    private val prefs = context.getSharedPreferences("urna_prefs", Context.MODE_PRIVATE)
    private val configFile = File(context.filesDir, "election_config.bin")

    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL(
            """
            CREATE TABLE votos_selados (
                id_aleatorio BLOB PRIMARY KEY,
                envelope BLOB NOT NULL
            ) WITHOUT ROWID;
            """.trimIndent()
        )
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {}

    fun getPairingKey(): ByteArray? {
        val code = prefs.getString("pairing_code", null) ?: return null
        return PairingKey.tryParse(code)
    }

    fun getPairingCode(): String? = prefs.getString("pairing_code", null)

    fun savePairingKey(key: ByteArray) {
        prefs.edit().putString("pairing_code", PairingKey.toCode(key)).apply()
    }

    fun clearPairingKey() {
        prefs.edit().remove("pairing_code").apply()
    }

    fun loadConfig(): ElectionConfig? {
        if (!configFile.exists()) return null
        return try {
            ElectionConfig.parse(configFile.readBytes())
        } catch (_: Exception) {
            null
        }
    }

    fun saveConfig(config: ElectionConfig) {
        configFile.writeBytes(config.serialize())
    }

    /**
     * Grava um voto selado com ID aleatório de 16 bytes, sem horário nem ordem sequencial.
     */
    fun storeSealedVote(envelope: ByteArray) {
        require(envelope.size == SealedVote.ENVELOPE_LENGTH)
        val randomId = CryptoPrimitives.randomBytes(16)
        val db = writableDatabase
        val stmt = db.compileStatement("INSERT INTO votos_selados (id_aleatorio, envelope) VALUES (?, ?);")
        stmt.bindBlob(1, randomId)
        stmt.bindBlob(2, envelope)
        stmt.executeInsert()
    }

    fun getVoteCount(): Int {
        val db = readableDatabase
        db.rawQuery("SELECT count(*) FROM votos_selados;", null).use { c ->
            return if (c.moveToFirst()) c.getInt(0) else 0
        }
    }

    /**
     * Lê todos os envelopes de votos selados e os embaralha adicionalmente em memória.
     */
    fun getAllSealedVotesShuffled(): List<ByteArray> {
        val list = ArrayList<ByteArray>()
        val db = readableDatabase
        db.rawQuery("SELECT envelope FROM votos_selados;", null).use { c ->
            while (c.moveToNext()) {
                list.add(c.getBlob(0))
            }
        }
        list.shuffle(CryptoPrimitives.random)
        return list
    }

    fun clearAllVotesAndConfig() {
        writableDatabase.execSQL("DELETE FROM votos_selados;")
        if (configFile.exists()) configFile.delete()
    }
}
