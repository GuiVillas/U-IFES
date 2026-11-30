package com.gremio.u_ifes.protocol

import java.math.BigInteger
import java.security.AlgorithmParameters
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.interfaces.ECPublicKey
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPrivateKeySpec
import java.security.spec.ECPublicKeySpec
import javax.crypto.Cipher
import javax.crypto.KeyAgreement
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * Primitivos criptográficos do protocolo da Urna (PROTOCOL.md):
 * ECDH P-256 (secp256r1), HKDF-SHA256 (RFC 5869), HMAC-SHA256, AES-256-GCM e SHA-256.
 * Implementado com a JCA padrão do Android/JDK, sem bibliotecas nativas externas.
 */
object CryptoPrimitives {
    val random = SecureRandom()

    private val ecSpec: ECParameterSpec by lazy {
        val params = AlgorithmParameters.getInstance("EC")
        params.init(ECGenParameterSpec("secp256r1"))
        params.getParameterSpec(ECParameterSpec::class.java)
    }

    fun randomBytes(length: Int): ByteArray = ByteArray(length).also { random.nextBytes(it) }

    fun sha256(data: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").digest(data)

    fun hmacSha256(key: ByteArray, data: ByteArray): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(key, "HmacSHA256"))
        return mac.doFinal(data)
    }

    /**
     * HKDF-SHA256 (RFC 5869): Extract + Expand.
     */
    fun hkdfSha256(ikm: ByteArray, salt: ByteArray?, info: ByteArray, length: Int): ByteArray {
        val actualSalt = if (salt == null || salt.isEmpty()) ByteArray(32) else salt
        val prk = hmacSha256(actualSalt, ikm)

        val result = ByteArray(length)
        var t = ByteArray(0)
        var offset = 0
        var counter = 1
        while (offset < length) {
            val input = ByteArray(t.size + info.size + 1)
            System.arraycopy(t, 0, input, 0, t.size)
            System.arraycopy(info, 0, input, t.size, info.size)
            input[input.size - 1] = counter.toByte()

            t = hmacSha256(prk, input)
            val take = minOf(t.size, length - offset)
            System.arraycopy(t, 0, result, offset, take)
            offset += take
            counter++
        }
        return result
    }

    /**
     * Gera um par de chaves P-256: privada (32 bytes big-endian) e pública (64 bytes: X 32 || Y 32).
     */
    fun generateP256KeyPair(): Pair<ByteArray, ByteArray> {
        val kpg = KeyPairGenerator.getInstance("EC")
        kpg.initialize(ECGenParameterSpec("secp256r1"), random)
        val kp = kpg.generateKeyPair()
        val priv = (kp.private as java.security.interfaces.ECPrivateKey).s.toFixedBytes(32)
        val pub = exportPublicKey(kp.public as ECPublicKey)
        return Pair(priv, pub)
    }

    /**
     * ECDH P-256: retorna a coordenada X do ponto compartilhado (32 bytes big-endian).
     */
    fun ecdhP256(myPrivate32: ByteArray, peerPublic64: ByteArray): ByteArray {
        require(myPrivate32.size == 32) { "Chave privada P-256 precisa ter 32 bytes." }
        require(peerPublic64.size == 64) { "Chave pública P-256 precisa ter 64 bytes." }

        val kf = KeyFactory.getInstance("EC")
        val s = BigInteger(1, myPrivate32)
        val privKey = kf.generatePrivate(ECPrivateKeySpec(s, ecSpec))

        val x = BigInteger(1, peerPublic64.copyOfRange(0, 32))
        val y = BigInteger(1, peerPublic64.copyOfRange(32, 64))
        val pubKey = kf.generatePublic(ECPublicKeySpec(ECPoint(x, y), ecSpec))

        val ka = KeyAgreement.getInstance("ECDH")
        ka.init(privKey)
        ka.doPhase(pubKey, true)
        val secret = ka.generateSecret()
        return if (secret.size == 32) secret else BigInteger(1, secret).toFixedBytes(32)
    }

    /**
     * AES-256-GCM: retorna (textoCifrado || tag de 16 bytes).
     */
    fun aesGcmEncrypt(key32: ByteArray, nonce12: ByteArray, plain: ByteArray, aad: ByteArray): ByteArray {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(key32, "AES"), GCMParameterSpec(128, nonce12))
        cipher.updateAAD(aad)
        return cipher.doFinal(plain)
    }

    /**
     * AES-256-GCM: recebe (textoCifrado || tag de 16 bytes) e retorna o texto claro.
     */
    fun aesGcmDecrypt(key32: ByteArray, nonce12: ByteArray, cipherWithTag: ByteArray, aad: ByteArray): ByteArray {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(key32, "AES"), GCMParameterSpec(128, nonce12))
        cipher.updateAAD(aad)
        return cipher.doFinal(cipherWithTag)
    }

    fun constantTimeEquals(a: ByteArray, b: ByteArray): Boolean = MessageDigest.isEqual(a, b)

    private fun exportPublicKey(pub: ECPublicKey): ByteArray {
        val w = pub.w
        val out = ByteArray(64)
        w.affineX.toFixedBytes(32).copyInto(out, 0)
        w.affineY.toFixedBytes(32).copyInto(out, 32)
        return out
    }

    private fun BigInteger.toFixedBytes(length: Int): ByteArray {
        val raw = this.toByteArray()
        val out = ByteArray(length)
        if (raw.size == length) {
            System.arraycopy(raw, 0, out, 0, length)
        } else if (raw.size > length) {
            System.arraycopy(raw, raw.size - length, out, 0, length)
        } else {
            System.arraycopy(raw, 0, out, length - raw.size, raw.size)
        }
        return out
    }
}
