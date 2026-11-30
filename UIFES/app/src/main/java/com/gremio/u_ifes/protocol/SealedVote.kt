package com.gremio.u_ifes.protocol

enum class VoteKind(val code: Byte) {
    SLATE(1),
    BLANK(2),
    NULL(3);

    companion object {
        fun fromCode(code: Byte): VoteKind = entries.firstOrNull { it.code == code }
            ?: throw IllegalArgumentException("Tipo de voto desconhecido: $code")
    }
}

data class VoteChoice(val kind: VoteKind, val number: String = "") {
    companion object {
        fun forSlate(number: String) = VoteChoice(VoteKind.SLATE, number)
        val BlankVote = VoteChoice(VoteKind.BLANK)
        val NullVote = VoteChoice(VoteKind.NULL)
    }
}

/**
 * Voto selado de 125 bytes (PROTOCOL.md §8):
 * versão (1) = 1 | chavePúblicaTemporária (64) | nonce (12) | textoCifrado (32) | tag (16).
 */
object SealedVote {
    const val VERSION: Byte = 1
    const val PUBLIC_KEY_LENGTH = 64
    const val PRIVATE_KEY_LENGTH = 32
    const val NONCE_LENGTH = 12
    const val TAG_LENGTH = 16
    const val PLAIN_LENGTH = 32
    const val PADDING_LENGTH = PLAIN_LENGTH - 9
    const val MAX_NUMBER_DIGITS = 6
    const val ENVELOPE_LENGTH = 1 + PUBLIC_KEY_LENGTH + NONCE_LENGTH + PLAIN_LENGTH + TAG_LENGTH

    private val KEY_INFO = "urna1 vote".toByteArray(Charsets.US_ASCII)

    fun fingerprint(electionPublicKey: ByteArray): ByteArray {
        require(electionPublicKey.size == PUBLIC_KEY_LENGTH) { "Chave pública precisa ter $PUBLIC_KEY_LENGTH bytes." }
        return CryptoPrimitives.sha256(electionPublicKey)
    }

    fun shortFingerprint(electionPublicKey: ByteArray): String {
        val fp = fingerprint(electionPublicKey)
        val hex = fp.joinToString("") { "%02X".format(it) }.substring(0, 16)
        return "${hex.substring(0, 4)}-${hex.substring(4, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}"
    }

    fun seal(choice: VoteChoice, electionPublicKey: ByteArray): ByteArray {
        val (ephemeralPriv, ephemeralPub) = CryptoPrimitives.generateP256KeyPair()
        val nonce = CryptoPrimitives.randomBytes(NONCE_LENGTH)
        val padding = CryptoPrimitives.randomBytes(PADDING_LENGTH)
        return sealDeterministic(choice, electionPublicKey, ephemeralPriv, ephemeralPub, nonce, padding)
    }

    fun sealDeterministic(
        choice: VoteChoice,
        electionPublicKey: ByteArray,
        ephemeralPrivate: ByteArray,
        ephemeralPublic: ByteArray,
        nonce: ByteArray,
        padding: ByteArray
    ): ByteArray {
        require(electionPublicKey.size == PUBLIC_KEY_LENGTH) { "Chave pública inválida." }
        require(ephemeralPrivate.size == PRIVATE_KEY_LENGTH && ephemeralPublic.size == PUBLIC_KEY_LENGTH)
        require(nonce.size == NONCE_LENGTH && padding.size == PADDING_LENGTH)

        val plain = buildPlain(choice, padding)
        val fp = fingerprint(electionPublicKey)
        val shared = CryptoPrimitives.ecdhP256(ephemeralPrivate, electionPublicKey)
        val key = deriveKey(shared, fp, ephemeralPublic)

        val header = ByteArray(1 + PUBLIC_KEY_LENGTH)
        header[0] = VERSION
        System.arraycopy(ephemeralPublic, 0, header, 1, PUBLIC_KEY_LENGTH)

        val aad = header + fp
        val cipherWithTag = CryptoPrimitives.aesGcmEncrypt(key, nonce, plain, aad)

        val envelope = ByteArray(ENVELOPE_LENGTH)
        System.arraycopy(header, 0, envelope, 0, header.size)
        System.arraycopy(nonce, 0, envelope, header.size, NONCE_LENGTH)
        System.arraycopy(cipherWithTag, 0, envelope, header.size + NONCE_LENGTH, cipherWithTag.size)
        return envelope
    }

    fun open(envelope: ByteArray, electionPrivateKey: ByteArray, electionPublicKey: ByteArray): VoteChoice {
        if (envelope.size != ENVELOPE_LENGTH || envelope[0] != VERSION) {
            throw IllegalArgumentException("Voto selado em formato desconhecido.")
        }
        val fp = fingerprint(electionPublicKey)
        val ephemeralPublic = envelope.copyOfRange(1, 1 + PUBLIC_KEY_LENGTH)
        val shared = CryptoPrimitives.ecdhP256(electionPrivateKey, ephemeralPublic)
        val key = deriveKey(shared, fp, ephemeralPublic)

        val at = 1 + PUBLIC_KEY_LENGTH
        val nonce = envelope.copyOfRange(at, at + NONCE_LENGTH)
        val cipherWithTag = envelope.copyOfRange(at + NONCE_LENGTH, ENVELOPE_LENGTH)
        val aad = envelope.copyOfRange(0, 1 + PUBLIC_KEY_LENGTH) + fp

        val plain = try {
            CryptoPrimitives.aesGcmDecrypt(key, nonce, cipherWithTag, aad)
        } catch (e: Exception) {
            throw IllegalArgumentException("Voto selado adulterado ou de outra eleição.", e)
        }
        return parsePlain(plain)
    }

    private fun buildPlain(choice: VoteChoice, padding: ByteArray): ByteArray {
        val number = choice.number
        if (choice.kind == VoteKind.SLATE) {
            require(number.length in 1..MAX_NUMBER_DIGITS && number.all { it in '0'..'9' }) {
                "Número de chapa inválido para o voto."
            }
        } else {
            require(number.isEmpty()) { "Voto em branco ou nulo não leva número." }
        }

        val plain = ByteArray(PLAIN_LENGTH)
        plain[0] = VERSION
        plain[1] = choice.kind.code
        plain[2] = number.length.toByte()
        val numBytes = number.toByteArray(Charsets.US_ASCII)
        System.arraycopy(numBytes, 0, plain, 3, numBytes.size)
        System.arraycopy(padding, 0, plain, 9, PADDING_LENGTH)
        return plain
    }

    private fun parsePlain(plain: ByteArray): VoteChoice {
        if (plain.size != PLAIN_LENGTH || plain[0] != VERSION) {
            throw IllegalArgumentException("Voto malformado.")
        }
        val kind = VoteKind.fromCode(plain[1])
        val len = plain[2].toInt() and 0xFF
        if (len > MAX_NUMBER_DIGITS || (kind == VoteKind.SLATE) != (len > 0)) {
            throw IllegalArgumentException("Voto malformado.")
        }
        for (i in 0 until MAX_NUMBER_DIGITS) {
            val b = plain[3 + i].toInt() and 0xFF
            val ok = if (i < len) b in '0'.code..'9'.code else b == 0
            if (!ok) throw IllegalArgumentException("Voto malformado.")
        }
        val number = String(plain, 3, len, Charsets.US_ASCII)
        return VoteChoice(kind, number)
    }

    private fun deriveKey(shared: ByteArray, fingerprint: ByteArray, ephemeralPublic: ByteArray): ByteArray =
        CryptoPrimitives.hkdfSha256(shared, fingerprint, KEY_INFO + ephemeralPublic, 32)
}
