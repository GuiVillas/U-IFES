package com.gremio.u_ifes.protocol

import java.io.Closeable
import java.io.InputStream
import java.io.OutputStream
import java.net.Socket
import java.net.SocketTimeoutException
import java.nio.ByteBuffer
import java.nio.ByteOrder

class TransportClosedException : Exception("A conexão com o notebook foi encerrada.")
class ProtocolException(message: String) : Exception(message)

interface FrameTransport : Closeable {
    fun send(frame: ByteArray)
    fun receive(timeoutMs: Int): ByteArray?
}

/**
 * Transporte de quadros sobre Socket (usado pelo túnel USB ADB forward),
 * com prefixo de 4 bytes big-endian indicando o tamanho de cada quadro.
 */
class SocketFrameTransport(private val socket: Socket) : FrameTransport {
    private val input: InputStream = socket.getInputStream()
    private val output: OutputStream = socket.getOutputStream()
    private val writeLock = Any()
    private val readLock = Any()
    @Volatile private var closed = false

    init {
        socket.tcpNoDelay = true
    }

    override fun send(frame: ByteArray) {
        if (closed) throw TransportClosedException()
        require(frame.isNotEmpty() && frame.size <= SecureChannel.MAX_FRAME_LENGTH) {
            "Quadro fora do limite permitido."
        }
        val header = ByteBuffer.allocate(4).order(ByteOrder.BIG_ENDIAN).putInt(frame.size).array()
        synchronized(writeLock) {
            try {
                output.write(header)
                output.write(frame)
                output.flush()
            } catch (e: Exception) {
                close()
                throw TransportClosedException()
            }
        }
    }

    override fun receive(timeoutMs: Int): ByteArray? {
        if (closed) throw TransportClosedException()
        synchronized(readLock) {
            try {
                socket.soTimeout = maxOf(50, timeoutMs)
                val header = ByteArray(4)
                val first = try {
                    input.read()
                } catch (e: SocketTimeoutException) {
                    return null
                }
                if (first < 0) {
                    close()
                    throw TransportClosedException()
                }
                header[0] = first.toByte()
                socket.soTimeout = 10_000
                readExact(header, 1, 3)

                val len = ByteBuffer.wrap(header).order(ByteOrder.BIG_ENDIAN).int
                if (len <= 0 || len > SecureChannel.MAX_FRAME_LENGTH) {
                    close()
                    throw ProtocolException("Quadro com tamanho inválido: $len")
                }
                val payload = ByteArray(len)
                readExact(payload, 0, len)
                return payload
            } catch (e: ProtocolException) {
                throw e
            } catch (e: TransportClosedException) {
                throw e
            } catch (e: Exception) {
                close()
                throw TransportClosedException()
            }
        }
    }

    private fun readExact(buf: ByteArray, start: Int, count: Int) {
        var offset = start
        val end = start + count
        while (offset < end) {
            val read = input.read(buf, offset, end - offset)
            if (read < 0) {
                close()
                throw TransportClosedException()
            }
            offset += read
        }
    }

    override fun close() {
        if (closed) return
        closed = true
        try { socket.close() } catch (_: Exception) {}
    }
}

enum class ChannelRole { INITIATOR, RESPONDER }

/**
 * Canal seguro autenticado e criptografado (PROTOCOL.md §3 e §4):
 * Handshake ECDH P-256 + HMAC-SHA256 → HKDF-SHA256 → registros AES-256-GCM com contador monotônico.
 */
class SecureChannel private constructor(
    private val transport: FrameTransport,
    private val sendKey: ByteArray,
    private val receiveKey: ByteArray
) : Closeable {
    private val sendLock = Any()
    private var sendCounter: Long = 0
    private var receiveCounter: Long = 0

    fun send(message: ProtocolMessage) {
        val plain = ProtocolCodec.encode(message)
        synchronized(sendLock) {
            val counterBytes = ByteBuffer.allocate(COUNTER_LENGTH).order(ByteOrder.BIG_ENDIAN).putLong(sendCounter).array()
            val nonce = ByteArray(12)
            System.arraycopy(counterBytes, 0, nonce, 4, COUNTER_LENGTH)

            val cipherWithTag = CryptoPrimitives.aesGcmEncrypt(sendKey, nonce, plain, counterBytes)
            val frame = ByteArray(COUNTER_LENGTH + cipherWithTag.size)
            System.arraycopy(counterBytes, 0, frame, 0, COUNTER_LENGTH)
            System.arraycopy(cipherWithTag, 0, frame, COUNTER_LENGTH, cipherWithTag.size)

            sendCounter++
            transport.send(frame)
        }
    }

    fun receive(timeoutMs: Int): ProtocolMessage? {
        val frame = transport.receive(timeoutMs) ?: return null
        if (frame.size < COUNTER_LENGTH + 1 + TAG_LENGTH || frame.size > MAX_FRAME_LENGTH) {
            throw ProtocolException("Quadro com tamanho inválido.")
        }

        val counterBytes = frame.copyOfRange(0, COUNTER_LENGTH)
        val counter = ByteBuffer.wrap(counterBytes).order(ByteOrder.BIG_ENDIAN).long
        if (counter != receiveCounter) {
            throw ProtocolException("Mensagem repetida, fora de ordem ou perdida.")
        }

        val nonce = ByteArray(12)
        System.arraycopy(counterBytes, 0, nonce, 4, COUNTER_LENGTH)
        val cipherWithTag = frame.copyOfRange(COUNTER_LENGTH, frame.size)

        val plain = try {
            CryptoPrimitives.aesGcmDecrypt(receiveKey, nonce, cipherWithTag, counterBytes)
        } catch (e: Exception) {
            throw ProtocolException("Mensagem adulterada ou de outra sessão.")
        }

        receiveCounter++
        return try {
            ProtocolCodec.decode(plain)
        } catch (e: Exception) {
            throw ProtocolException(e.message ?: "Mensagem malformada.")
        }
    }

    override fun close() {
        sendKey.fill(0)
        receiveKey.fill(0)
        transport.close()
    }

    companion object {
        const val VERSION: Byte = 1
        const val MAX_FRAME_LENGTH = 70 * 1024
        private const val PUBLIC_KEY_LENGTH = 64
        private const val NONCE_LENGTH = 16
        private const val MAC_LENGTH = 32
        private const val TAG_LENGTH = 16
        private const val COUNTER_LENGTH = 8
        private const val HELLO_INITIATOR: Byte = 0x48 // 'H'
        private const val HELLO_RESPONDER: Byte = 0x52 // 'R'

        fun establish(
            transport: FrameTransport,
            pairingKey: ByteArray,
            role: ChannelRole,
            timeoutMs: Int = 15_000
        ): SecureChannel {
            require(pairingKey.size == PairingKey.LENGTH) { "Chave de pareamento inválida." }

            val authKey = CryptoPrimitives.hkdfSha256(
                pairingKey, null, "urna1 auth".toByteArray(Charsets.US_ASCII), 32
            )
            val (myPriv, myPub) = CryptoPrimitives.generateP256KeyPair()
            val myNonce = CryptoPrimitives.randomBytes(NONCE_LENGTH)

            val helloI: ByteArray
            val helloR: ByteArray
            val peerPublic: ByteArray

            if (role == ChannelRole.INITIATOR) {
                helloI = buildHello(HELLO_INITIATOR, myPub, myNonce, authKey, ByteArray(0))
                transport.send(helloI)
                helloR = transport.receive(timeoutMs)
                    ?: throw ProtocolException("A urna não respondeu ao aperto de mão.")
                peerPublic = parseHello(helloR, HELLO_RESPONDER, authKey, helloI)
            } else {
                helloI = transport.receive(timeoutMs)
                    ?: throw ProtocolException("O notebook não iniciou o aperto de mão.")
                peerPublic = parseHello(helloI, HELLO_INITIATOR, authKey, ByteArray(0))
                helloR = buildHello(HELLO_RESPONDER, myPub, myNonce, authKey, helloI)
                transport.send(helloR)
            }

            val shared = try {
                CryptoPrimitives.ecdhP256(myPriv, peerPublic)
            } catch (e: Exception) {
                throw ProtocolException("Chave pública inválida na outra ponta.")
            }

            val transcript = CryptoPrimitives.sha256(helloI + helloR)
            val info = "urna1 keys".toByteArray(Charsets.US_ASCII) + transcript
            val keys = CryptoPrimitives.hkdfSha256(shared, pairingKey, info, 64)

            val iToR = keys.copyOfRange(0, 32)
            val rToI = keys.copyOfRange(32, 64)

            return if (role == ChannelRole.INITIATOR) {
                SecureChannel(transport, iToR, rToI)
            } else {
                SecureChannel(transport, rToI, iToR)
            }
        }

        private fun buildHello(
            type: Byte,
            publicKey: ByteArray,
            nonce: ByteArray,
            authKey: ByteArray,
            binding: ByteArray
        ): ByteArray {
            val body = ByteArray(2 + PUBLIC_KEY_LENGTH + NONCE_LENGTH)
            body[0] = type
            body[1] = VERSION
            System.arraycopy(publicKey, 0, body, 2, PUBLIC_KEY_LENGTH)
            System.arraycopy(nonce, 0, body, 2 + PUBLIC_KEY_LENGTH, NONCE_LENGTH)
            val mac = CryptoPrimitives.hmacSha256(authKey, body + binding)
            return body + mac
        }

        private fun parseHello(
            frame: ByteArray,
            expectedType: Byte,
            authKey: ByteArray,
            binding: ByteArray
        ): ByteArray {
            val bodyLen = 2 + PUBLIC_KEY_LENGTH + NONCE_LENGTH
            if (frame.size != bodyLen + MAC_LENGTH || frame[0] != expectedType) {
                throw ProtocolException("Aperto de mão malformado.")
            }
            if (frame[1] != VERSION) {
                throw ProtocolException("Versão do protocolo incompatível.")
            }
            val body = frame.copyOfRange(0, bodyLen)
            val expectedMac = CryptoPrimitives.hmacSha256(authKey, body + binding)
            val receivedMac = frame.copyOfRange(bodyLen, frame.size)
            if (!CryptoPrimitives.constantTimeEquals(expectedMac, receivedMac)) {
                throw ProtocolException("Chave de pareamento diferente: a outra ponta não conhece a chave.")
            }
            return frame.copyOfRange(2, 2 + PUBLIC_KEY_LENGTH)
        }
    }
}
