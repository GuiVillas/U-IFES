package com.gremio.u_ifes.protocol

import java.nio.ByteBuffer
import java.nio.ByteOrder

enum class UrnaState(val code: Byte) {
    NOT_READY(0),
    IDLE(1),
    VOTING(2);

    companion object {
        fun fromCode(code: Byte): UrnaState = entries.firstOrNull { it.code == code }
            ?: throw IllegalArgumentException("Situação de urna desconhecida: $code")
    }
}

enum class AuthorizeRefusal(val code: Byte) {
    NONE(0),
    BUSY(1),
    NOT_READY(2),
    INVALID_TICKET(3);

    companion object {
        fun fromCode(code: Byte): AuthorizeRefusal = entries.firstOrNull { it.code == code }
            ?: INVALID_TICKET
    }
}

enum class ConfigRefusal(val code: Byte) {
    NONE(0),
    INCOMPLETE(1),
    MALFORMED(2),
    BUSY(3);

    companion object {
        fun fromCode(code: Byte): ConfigRefusal = entries.firstOrNull { it.code == code }
            ?: MALFORMED
    }
}

sealed class ProtocolMessage {
    object Ping : ProtocolMessage()
    data class Status(val state: UrnaState) : ProtocolMessage()
    class Authorize(val ticketId: ByteArray, val validSeconds: Int) : ProtocolMessage()
    class AuthorizeAck(val ticketId: ByteArray, val accepted: Boolean, val reason: AuthorizeRefusal) : ProtocolMessage()
    class Cancel(val ticketId: ByteArray) : ProtocolMessage()
    class CancelAck(val ticketId: ByteArray, val wasActive: Boolean) : ProtocolMessage()
    class VoteDone(val ticketId: ByteArray, val envelope: ByteArray = ByteArray(0)) : ProtocolMessage()
    class VoteDoneAck(val ticketId: ByteArray) : ProtocolMessage()
    class ConfigStart(val totalLength: Int, val sha256: ByteArray) : ProtocolMessage()
    class ConfigChunk(val offset: Int, val data: ByteArray) : ProtocolMessage()
    class ConfigResult(val accepted: Boolean, val reason: ConfigRefusal, val fingerprint: ByteArray) : ProtocolMessage()
    object CollectRequest : ProtocolMessage()
    class CollectBatch(val totalVotes: Int, val startIndex: Int, val envelopes: List<ByteArray>) : ProtocolMessage()
}

object ProtocolCodec {
    const val TICKET_LENGTH = 16
    const val MAX_ENVELOPE_LENGTH = 64 * 1024
    const val MAX_CHUNK_LENGTH = 32 * 1024
    const val HASH_LENGTH = 32
    const val MAX_BATCH_ENVELOPES = 200

    private const val T_PING: Byte = 0x01
    private const val T_STATUS: Byte = 0x02
    private const val T_AUTHORIZE: Byte = 0x10
    private const val T_AUTHORIZE_ACK: Byte = 0x11
    private const val T_CANCEL: Byte = 0x12
    private const val T_CANCEL_ACK: Byte = 0x13
    private const val T_VOTE_DONE: Byte = 0x20
    private const val T_VOTE_DONE_ACK: Byte = 0x21
    private const val T_CONFIG_START: Byte = 0x30
    private const val T_CONFIG_CHUNK: Byte = 0x31
    private const val T_CONFIG_RESULT: Byte = 0x32
    private const val T_COLLECT_REQUEST: Byte = 0x40
    private const val T_COLLECT_BATCH: Byte = 0x41

    fun encode(message: ProtocolMessage): ByteArray {
        return when (message) {
            is ProtocolMessage.Ping -> byteArrayOf(T_PING)
            is ProtocolMessage.Status -> byteArrayOf(T_STATUS, message.state.code)
            is ProtocolMessage.Authorize -> {
                requireTicket(message.ticketId)
                val buf = ByteBuffer.allocate(1 + TICKET_LENGTH + 4).order(ByteOrder.BIG_ENDIAN)
                buf.put(T_AUTHORIZE)
                buf.put(message.ticketId)
                buf.putInt(message.validSeconds)
                buf.array()
            }
            is ProtocolMessage.AuthorizeAck -> {
                requireTicket(message.ticketId)
                val data = ByteArray(1 + TICKET_LENGTH + 2)
                data[0] = T_AUTHORIZE_ACK
                System.arraycopy(message.ticketId, 0, data, 1, TICKET_LENGTH)
                data[1 + TICKET_LENGTH] = if (message.accepted) 1 else 0
                data[2 + TICKET_LENGTH] = message.reason.code
                data
            }
            is ProtocolMessage.Cancel -> withTicket(T_CANCEL, message.ticketId)
            is ProtocolMessage.CancelAck -> {
                requireTicket(message.ticketId)
                val data = ByteArray(1 + TICKET_LENGTH + 1)
                data[0] = T_CANCEL_ACK
                System.arraycopy(message.ticketId, 0, data, 1, TICKET_LENGTH)
                data[1 + TICKET_LENGTH] = if (message.wasActive) 1 else 0
                data
            }
            is ProtocolMessage.VoteDone -> {
                requireTicket(message.ticketId)
                require(message.envelope.size <= MAX_ENVELOPE_LENGTH)
                val buf = ByteBuffer.allocate(1 + TICKET_LENGTH + 4 + message.envelope.size).order(ByteOrder.BIG_ENDIAN)
                buf.put(T_VOTE_DONE)
                buf.put(message.ticketId)
                buf.putInt(message.envelope.size)
                buf.put(message.envelope)
                buf.array()
            }
            is ProtocolMessage.VoteDoneAck -> withTicket(T_VOTE_DONE_ACK, message.ticketId)
            is ProtocolMessage.ConfigStart -> {
                requireHash(message.sha256)
                val buf = ByteBuffer.allocate(1 + 4 + HASH_LENGTH).order(ByteOrder.BIG_ENDIAN)
                buf.put(T_CONFIG_START)
                buf.putInt(message.totalLength)
                buf.put(message.sha256)
                buf.array()
            }
            is ProtocolMessage.ConfigChunk -> {
                require(message.data.size <= MAX_CHUNK_LENGTH)
                val buf = ByteBuffer.allocate(1 + 8 + message.data.size).order(ByteOrder.BIG_ENDIAN)
                buf.put(T_CONFIG_CHUNK)
                buf.putInt(message.offset)
                buf.putInt(message.data.size)
                buf.put(message.data)
                buf.array()
            }
            is ProtocolMessage.ConfigResult -> {
                requireHash(message.fingerprint)
                val data = ByteArray(1 + 2 + HASH_LENGTH)
                data[0] = T_CONFIG_RESULT
                data[1] = if (message.accepted) 1 else 0
                data[2] = message.reason.code
                System.arraycopy(message.fingerprint, 0, data, 3, HASH_LENGTH)
                data
            }
            is ProtocolMessage.CollectRequest -> byteArrayOf(T_COLLECT_REQUEST)
            is ProtocolMessage.CollectBatch -> {
                require(message.envelopes.size <= MAX_BATCH_ENVELOPES)
                val buf = ByteBuffer.allocate(1 + 12 + message.envelopes.size * SealedVote.ENVELOPE_LENGTH)
                    .order(ByteOrder.BIG_ENDIAN)
                buf.put(T_COLLECT_BATCH)
                buf.putInt(message.totalVotes)
                buf.putInt(message.startIndex)
                buf.putInt(message.envelopes.size)
                for (env in message.envelopes) {
                    require(env.size == SealedVote.ENVELOPE_LENGTH)
                    buf.put(env)
                }
                buf.array()
            }
        }
    }

    fun decode(data: ByteArray): ProtocolMessage {
        if (data.isEmpty()) throw IllegalArgumentException("Mensagem vazia.")
        val type = data[0]
        val body = data.copyOfRange(1, data.size)
        val buf = ByteBuffer.wrap(body).order(ByteOrder.BIG_ENDIAN)

        return when (type) {
            T_PING -> {
                expect(body.isEmpty())
                ProtocolMessage.Ping
            }
            T_STATUS -> {
                expect(body.size == 1 && body[0] in 0..2)
                ProtocolMessage.Status(UrnaState.fromCode(body[0]))
            }
            T_AUTHORIZE -> {
                expect(body.size == TICKET_LENGTH + 4)
                val ticket = body.copyOfRange(0, TICKET_LENGTH)
                buf.position(TICKET_LENGTH)
                ProtocolMessage.Authorize(ticket, buf.int)
            }
            T_AUTHORIZE_ACK -> {
                expect(body.size == TICKET_LENGTH + 2 && body[TICKET_LENGTH] in 0..1)
                ProtocolMessage.AuthorizeAck(
                    body.copyOfRange(0, TICKET_LENGTH),
                    body[TICKET_LENGTH] == 1.toByte(),
                    AuthorizeRefusal.fromCode(body[TICKET_LENGTH + 1])
                )
            }
            T_CANCEL -> {
                expect(body.size == TICKET_LENGTH)
                ProtocolMessage.Cancel(body)
            }
            T_CANCEL_ACK -> {
                expect(body.size == TICKET_LENGTH + 1 && body[TICKET_LENGTH] in 0..1)
                ProtocolMessage.CancelAck(body.copyOfRange(0, TICKET_LENGTH), body[TICKET_LENGTH] == 1.toByte())
            }
            T_VOTE_DONE -> {
                expect(body.size >= TICKET_LENGTH + 4)
                buf.position(TICKET_LENGTH)
                val len = buf.int
                expect(len in 0..MAX_ENVELOPE_LENGTH && body.size == TICKET_LENGTH + 4 + len)
                ProtocolMessage.VoteDone(
                    body.copyOfRange(0, TICKET_LENGTH),
                    body.copyOfRange(TICKET_LENGTH + 4, body.size)
                )
            }
            T_VOTE_DONE_ACK -> {
                expect(body.size == TICKET_LENGTH)
                ProtocolMessage.VoteDoneAck(body)
            }
            T_CONFIG_START -> {
                expect(body.size == 4 + HASH_LENGTH)
                val total = buf.int
                expect(total in 1..ElectionConfig.MAX_TOTAL_LENGTH)
                ProtocolMessage.ConfigStart(total, body.copyOfRange(4, body.size))
            }
            T_CONFIG_CHUNK -> {
                expect(body.size >= 8)
                val offset = buf.int
                val len = buf.int
                expect(offset >= 0 && len in 0..MAX_CHUNK_LENGTH && body.size == 8 + len)
                ProtocolMessage.ConfigChunk(offset, body.copyOfRange(8, body.size))
            }
            T_CONFIG_RESULT -> {
                expect(body.size == 2 + HASH_LENGTH && body[0] in 0..1)
                ProtocolMessage.ConfigResult(
                    body[0] == 1.toByte(),
                    ConfigRefusal.fromCode(body[1]),
                    body.copyOfRange(2, body.size)
                )
            }
            T_COLLECT_REQUEST -> {
                expect(body.isEmpty())
                ProtocolMessage.CollectRequest
            }
            T_COLLECT_BATCH -> {
                expect(body.size >= 12)
                val total = buf.int
                val start = buf.int
                val count = buf.int
                expect(total >= 0 && start >= 0 && count in 0..MAX_BATCH_ENVELOPES)
                expect(body.size == 12 + count * SealedVote.ENVELOPE_LENGTH)
                val list = ArrayList<ByteArray>(count)
                var at = 12
                for (i in 0 until count) {
                    list.add(body.copyOfRange(at, at + SealedVote.ENVELOPE_LENGTH))
                    at += SealedVote.ENVELOPE_LENGTH
                }
                ProtocolMessage.CollectBatch(total, start, list)
            }
            else -> throw IllegalArgumentException("Tipo de mensagem desconhecido: $type")
        }
    }

    private fun withTicket(type: Byte, ticket: ByteArray): ByteArray {
        requireTicket(ticket)
        val out = ByteArray(1 + TICKET_LENGTH)
        out[0] = type
        System.arraycopy(ticket, 0, out, 1, TICKET_LENGTH)
        return out
    }

    private fun requireTicket(ticket: ByteArray) {
        require(ticket.size == TICKET_LENGTH) { "O bilhete precisa ter $TICKET_LENGTH bytes." }
    }

    private fun requireHash(hash: ByteArray) {
        require(hash.size == HASH_LENGTH) { "O resumo precisa ter $HASH_LENGTH bytes." }
    }

    private fun expect(cond: Boolean) {
        if (!cond) throw IllegalArgumentException("Mensagem malformada.")
    }
}
