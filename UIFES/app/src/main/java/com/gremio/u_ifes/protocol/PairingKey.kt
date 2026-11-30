package com.gremio.u_ifes.protocol

/**
 * Chave de pareamento (256 bits / 32 bytes) compartilhada entre o notebook e a urna.
 * Formato Base32 Crockford com 3 bytes de SHA-256 de verificação: 56 caracteres em 14 grupos de 4 (PROTOCOL.md §2).
 */
object PairingKey {
    const val LENGTH = 32
    private const val QR_PREFIX = "URNA1:"
    private const val ALPHABET = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"

    fun generate(): ByteArray = CryptoPrimitives.randomBytes(LENGTH)

    fun toCode(key: ByteArray): String {
        require(key.size == LENGTH) { "A chave de pareamento precisa ter $LENGTH bytes." }
        val check = CryptoPrimitives.sha256(key)
        val data = ByteArray(LENGTH + 3)
        System.arraycopy(key, 0, data, 0, LENGTH)
        System.arraycopy(check, 0, data, LENGTH, 3)

        val raw = encodeBase32(data)
        val sb = StringBuilder()
        var i = 0
        while (i < raw.length) {
            if (i > 0) sb.append('-')
            sb.append(raw, i, i + 4)
            i += 4
        }
        return sb.toString()
    }

    fun toQrPayload(key: ByteArray): String = QR_PREFIX + toCode(key).replace("-", "")

    fun tryParse(text: String?): ByteArray? {
        if (text.isNullOrBlank()) return null
        var value = text.trim()
        if (value.startsWith(QR_PREFIX, ignoreCase = true)) {
            value = value.substring(QR_PREFIX.length)
        }

        val clean = StringBuilder()
        for (c in value) {
            if (c == '-' || c == ' ' || c == '\n' || c == '\r' || c == '\t') continue
            val u = when (val upper = c.uppercaseChar()) {
                'O' -> '0'
                'I', 'L' -> '1'
                else -> upper
            }
            if (ALPHABET.indexOf(u) < 0) return null
            clean.append(u)
        }

        if (clean.length != (LENGTH + 3) * 8 / 5) return null

        val data = decodeBase32(clean.toString())
        val candidate = data.copyOfRange(0, LENGTH)
        val check = CryptoPrimitives.sha256(candidate)
        if (!CryptoPrimitives.constantTimeEquals(data.copyOfRange(LENGTH, LENGTH + 3), check.copyOfRange(0, 3))) {
            return null
        }
        return candidate
    }

    private fun encodeBase32(data: ByteArray): String {
        val sb = StringBuilder()
        var buffer = 0
        var bits = 0
        for (b in data) {
            buffer = (buffer shl 8) or (b.toInt() and 0xFF)
            bits += 8
            while (bits >= 5) {
                sb.append(ALPHABET[(buffer shr (bits - 5)) and 31])
                bits -= 5
            }
            buffer = buffer and ((1 shl bits) - 1)
        }
        if (bits > 0) {
            sb.append(ALPHABET[(buffer shl (5 - bits)) and 31])
        }
        return sb.toString()
    }

    private fun decodeBase32(text: String): ByteArray {
        val bytes = ArrayList<Byte>(35)
        var buffer = 0
        var bits = 0
        for (c in text) {
            buffer = (buffer shl 5) or ALPHABET.indexOf(c)
            bits += 5
            if (bits >= 8) {
                bytes.add(((buffer shr (bits - 8)) and 0xFF).toByte())
                bits -= 8
            }
            buffer = buffer and ((1 shl bits) - 1)
        }
        return bytes.toByteArray()
    }
}
