package com.gremio.u_ifes.protocol

import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.charset.CodingErrorAction

data class ConfigMember(val name: String, val title: String)

class ConfigSlate(
    val number: String,
    val name: String,
    val slogan: String,
    val photo: ByteArray,
    val members: List<ConfigMember>
)

/**
 * Configuração da eleição recebida pela urna (PROTOCOL.md §7).
 */
class ElectionConfig(
    val electionName: String,
    val ballotDigits: Int,
    val publicKey: ByteArray,
    val slates: List<ConfigSlate>
) {
    val fingerprint: ByteArray
        get() = SealedVote.fingerprint(publicKey)

    val shortFingerprint: String
        get() = SealedVote.shortFingerprint(publicKey)

    fun findSlate(number: String): ConfigSlate? = slates.firstOrNull { it.number == number }

    fun serialize(): ByteArray {
        val out = java.io.ByteArrayOutputStream()
        out.write(FORMAT_VERSION.toInt())
        out.write(ballotDigits)
        out.write(publicKey)
        writeString(out, electionName)
        writeU16(out, slates.size)
        for (s in slates) {
            writeString(out, s.number)
            writeString(out, s.name)
            writeString(out, s.slogan)
            writeInt32(out, s.photo.size)
            out.write(s.photo)
            out.write(s.members.size)
            for (m in s.members) {
                writeString(out, m.name)
                writeString(out, m.title)
            }
        }
        return out.toByteArray()
    }

    companion object {
        const val FORMAT_VERSION: Byte = 1
        const val MAX_TOTAL_LENGTH = 32 * 1024 * 1024
        const val MAX_PHOTO_LENGTH = 8 * 1024 * 1024
        const val MAX_STRING_BYTES = 2000
        const val MAX_SLATES = 1000

        fun parse(data: ByteArray): ElectionConfig {
            val buf = ByteBuffer.wrap(data).order(ByteOrder.BIG_ENDIAN)
            need(buf, 2)
            val version = buf.get()
            if (version != FORMAT_VERSION) throw IllegalArgumentException("Versão da configuração desconhecida.")
            val digits = buf.get().toInt() and 0xFF
            if (digits < 1 || digits > SealedVote.MAX_NUMBER_DIGITS) {
                throw IllegalArgumentException("Quantidade de dígitos inválida.")
            }

            need(buf, SealedVote.PUBLIC_KEY_LENGTH)
            val publicKey = ByteArray(SealedVote.PUBLIC_KEY_LENGTH)
            buf.get(publicKey)

            val electionName = readString(buf)
            val count = readU16(buf)
            if (count < 1 || count > MAX_SLATES) {
                throw IllegalArgumentException("Quantidade de chapas inválida.")
            }

            val slates = ArrayList<ConfigSlate>(count)
            val numbers = HashSet<String>()
            for (i in 0 until count) {
                val number = readString(buf)
                if (number.length != digits || !number.all { it in '0'..'9' } || !numbers.add(number)) {
                    throw IllegalArgumentException("Número de chapa inválido ou repetido.")
                }
                val slateName = readString(buf)
                if (slateName.isEmpty()) throw IllegalArgumentException("Chapa sem nome.")
                val slogan = readString(buf)

                need(buf, 4)
                val photoLen = buf.int
                if (photoLen < 0 || photoLen > MAX_PHOTO_LENGTH) {
                    throw IllegalArgumentException("Foto com tamanho inválido.")
                }
                need(buf, photoLen)
                val photo = ByteArray(photoLen)
                buf.get(photo)

                need(buf, 1)
                val memberCount = buf.get().toInt() and 0xFF
                val members = ArrayList<ConfigMember>(memberCount)
                for (m in 0 until memberCount) {
                    val mName = readString(buf)
                    val mTitle = readString(buf)
                    members.add(ConfigMember(mName, mTitle))
                }
                slates.add(ConfigSlate(number, slateName, slogan, photo, members))
            }

            if (buf.hasRemaining()) {
                throw IllegalArgumentException("Sobraram bytes no fim da configuração.")
            }

            return ElectionConfig(electionName, digits, publicKey, slates)
        }

        private fun need(buf: ByteBuffer, count: Int) {
            if (count < 0 || buf.remaining() < count) {
                throw IllegalArgumentException("Configuração incompleta ou malformada.")
            }
        }

        private fun readU16(buf: ByteBuffer): Int {
            need(buf, 2)
            return buf.short.toInt() and 0xFFFF
        }

        private fun readString(buf: ByteBuffer): String {
            val len = readU16(buf)
            if (len > MAX_STRING_BYTES) throw IllegalArgumentException("Texto grande demais na configuração.")
            need(buf, len)
            val bytes = ByteArray(len)
            buf.get(bytes)
            val decoder = Charsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT)
            try {
                return decoder.decode(ByteBuffer.wrap(bytes)).toString()
            } catch (e: Exception) {
                throw IllegalArgumentException("Texto inválido (UTF-8) na configuração.")
            }
        }

        private fun writeU16(out: java.io.ByteArrayOutputStream, value: Int) {
            out.write((value ushr 8) and 0xFF)
            out.write(value and 0xFF)
        }

        private fun writeInt32(out: java.io.ByteArrayOutputStream, value: Int) {
            out.write((value ushr 24) and 0xFF)
            out.write((value ushr 16) and 0xFF)
            out.write((value ushr 8) and 0xFF)
            out.write(value and 0xFF)
        }

        private fun writeString(out: java.io.ByteArrayOutputStream, value: String) {
            val bytes = value.toByteArray(Charsets.UTF_8)
            require(bytes.size <= MAX_STRING_BYTES) { "Texto grande demais." }
            writeU16(out, bytes.size)
            out.write(bytes)
        }
    }
}
