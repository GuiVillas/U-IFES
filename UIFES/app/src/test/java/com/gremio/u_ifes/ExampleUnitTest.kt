package com.gremio.u_ifes

import com.gremio.u_ifes.protocol.AuthorizeRefusal
import com.gremio.u_ifes.protocol.ChannelRole
import com.gremio.u_ifes.protocol.ConfigMember
import com.gremio.u_ifes.protocol.CryptoPrimitives
import com.gremio.u_ifes.protocol.ElectionConfig
import com.gremio.u_ifes.protocol.FrameTransport
import com.gremio.u_ifes.protocol.PairingKey
import com.gremio.u_ifes.protocol.ProtocolCodec
import com.gremio.u_ifes.protocol.ProtocolMessage
import com.gremio.u_ifes.protocol.SealedVote
import com.gremio.u_ifes.protocol.SecureChannel
import com.gremio.u_ifes.protocol.UrnaState
import com.gremio.u_ifes.protocol.VoteChoice
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit

class ProtocolVectorTests {

    private fun hex(s: String): ByteArray {
        val clean = s.replace("-", "").replace(" ", "")
        return ByteArray(clean.length / 2) { i ->
            clean.substring(i * 2, i * 2 + 2).toInt(16).toByte()
        }
    }

    private fun toHex(bytes: ByteArray): String = bytes.joinToString("") { "%02x".format(it) }

    @Test
    fun pairingKey_matches_protocol_vector() {
        val key = ByteArray(32) { it.toByte() }
        val expectedCode = "000G-40R4-0M30-E209-185G-R38E-1W81-24GK-2GAH-C5RR-34D1-P70X-3RFP-63ED"

        assertEquals(expectedCode, PairingKey.toCode(key))
        val parsed = PairingKey.tryParse(expectedCode)
        assertNotNull(parsed)
        assertArrayEquals(key, parsed)

        val qr = PairingKey.toQrPayload(key)
        assertTrue(qr.startsWith("URNA1:"))
        assertArrayEquals(key, PairingKey.tryParse(qr))

        // Tolerância a minúsculas, espaços e O/0, I/L/1
        assertArrayEquals(key, PairingKey.tryParse(expectedCode.lowercase().replace("-", "  ")))
        // Erro de digitação detectado pelo checksum
        assertNull(PairingKey.tryParse("100G-40R4-0M30-E209-185G-R38E-1W81-24GK-2GAH-C5RR-34D1-P70X-3RFP-63ED"))
    }

    @Test
    fun authorizeMessage_matches_protocol_vector() {
        val ticket = ByteArray(16) { (it + 1).toByte() }
        val encoded = ProtocolCodec.encode(ProtocolMessage.Authorize(ticket, 600))
        val expected = hex("10-01-02-03-04-05-06-07-08-09-0A-0B-0C-0D-0E-0F-10-00-00-02-58")
        assertArrayEquals(expected, encoded)

        val decoded = ProtocolCodec.decode(encoded) as ProtocolMessage.Authorize
        assertArrayEquals(ticket, decoded.ticketId)
        assertEquals(600, decoded.validSeconds)
    }

    @Test
    fun sealedVote_matches_dotnet_vector_byte_for_byte() {
        val electionPrivate = ByteArray(32) { (it + 1).toByte() }
        val electionPublic = hex("515c3d6eb9e396b904d3feca7f54fdcd0cc1e997bf375dca515ad0a6c3b4035f4536be3a50f318fbf9a5475902a221502bef0d57e08c53b2cc0a56f17d9f9354")
        val ephemeralPrivate = ByteArray(32) { (0x21 + it).toByte() }
        val ephemeralPublic = hex("1f140146bfb1b251f84f4ddbe0d4cdcfd77afd984a9520e35794021f8312bb9eec995a08b1fa7704df3dcc0b50a9665263fb7711f95f9f8a449c5096e47c892b")
        val nonce = ByteArray(12) { it.toByte() }
        val padding = ByteArray(23) { (0x50 + it).toByte() }
        val expectedFp = "ca5f30154a8f7c61be95000c3842be20363b9ac6a7708c3a1e8239b42ba64335"
        val expectedEnvelope = hex(
            "011f140146bfb1b251f84f4ddbe0d4cdcfd77afd984a9520e35794021f8312bb9eec995a08b1fa7704df3dcc0b50a9665263fb7711f95f9f8a449c5096e47c892b" +
            "000102030405060708090a0b" +
            "35399604598de14e52062bdfd8880da5200d12e2a8073317c7c73e0c13fae5604624b9abbcf90daeaeb64a991c1c84a4"
        )

        assertEquals(expectedFp, toHex(SealedVote.fingerprint(electionPublic)))
        assertEquals("CA5F-3015-4A8F-7C61", SealedVote.shortFingerprint(electionPublic))

        val sealed = SealedVote.sealDeterministic(
            VoteChoice.forSlate("07"),
            electionPublic,
            ephemeralPrivate,
            ephemeralPublic,
            nonce,
            padding
        )
        assertArrayEquals(expectedEnvelope, sealed)

        val opened = SealedVote.open(sealed, electionPrivate, electionPublic)
        assertEquals(VoteChoice.forSlate("07"), opened)
    }

    @Test
    fun electionConfig_matches_dotnet_vector_byte_for_byte() {
        val configBytes = hex(
            "0102515c3d6eb9e396b904d3feca7f54fdcd0cc1e997bf375dca515ad0a6c3b4035f4536be3a50f318fbf9a5475902a221502bef0d57e08c53b2cc0a56f17d9f9354" +
            "000d4772c3aa6d696f2054657374650002000230310008436861706120556d00064a756e746f730000000301020302" +
            "0003416e61000a507265736964656e746500054272756e6f0000" +
            "00023032000a436861706120446f697300000000000000"
        )
        val expectedSha256 = "09be7e694872119933c0c7457037ce9297fdf8f8db21e9983ecb062d81b1e41d"

        assertEquals(expectedSha256, toHex(CryptoPrimitives.sha256(configBytes)))

        val cfg = ElectionConfig.parse(configBytes)
        assertEquals("Grêmio Teste", cfg.electionName)
        assertEquals(2, cfg.ballotDigits)
        assertEquals(2, cfg.slates.size)
        assertEquals("01", cfg.slates[0].number)
        assertEquals("Chapa Um", cfg.slates[0].name)
        assertEquals("Juntos", cfg.slates[0].slogan)
        assertArrayEquals(byteArrayOf(1, 2, 3), cfg.slates[0].photo)
        assertEquals(listOf(ConfigMember("Ana", "Presidente"), ConfigMember("Bruno", "")), cfg.slates[0].members)

        assertArrayEquals(configBytes, cfg.serialize())
    }

    @Test
    fun secureChannel_handshake_and_encrypted_messages_round_trip() {
        val qAtoB = LinkedBlockingQueue<ByteArray>()
        val qBtoA = LinkedBlockingQueue<ByteArray>()

        val transportA = object : FrameTransport {
            override fun send(frame: ByteArray) { qAtoB.put(frame.clone()) }
            override fun receive(timeoutMs: Int): ByteArray? = qBtoA.poll(timeoutMs.toLong(), TimeUnit.MILLISECONDS)
            override fun close() {}
        }
        val transportB = object : FrameTransport {
            override fun send(frame: ByteArray) { qBtoA.put(frame.clone()) }
            override fun receive(timeoutMs: Int): ByteArray? = qAtoB.poll(timeoutMs.toLong(), TimeUnit.MILLISECONDS)
            override fun close() {}
        }

        val key = PairingKey.generate()
        var responderChannel: SecureChannel? = null
        val t = Thread {
            responderChannel = SecureChannel.establish(transportB, key, ChannelRole.RESPONDER, 5000)
        }
        t.start()
        val initiatorChannel = SecureChannel.establish(transportA, key, ChannelRole.INITIATOR, 5000)
        t.join()
        val responder = responderChannel!!

        initiatorChannel.send(ProtocolMessage.Ping)
        assertTrue(responder.receive(2000) is ProtocolMessage.Ping)

        responder.send(ProtocolMessage.Status(UrnaState.IDLE))
        val status = initiatorChannel.receive(2000) as ProtocolMessage.Status
        assertEquals(UrnaState.IDLE, status.state)

        // Coleta de votos
        val (_, pub) = CryptoPrimitives.generateP256KeyPair()
        val env = SealedVote.seal(VoteChoice.BlankVote, pub)
        responder.send(ProtocolMessage.CollectBatch(1, 0, listOf(env)))
        val batch = initiatorChannel.receive(2000) as ProtocolMessage.CollectBatch
        assertEquals(1, batch.totalVotes)
        assertArrayEquals(env, batch.envelopes[0])

        initiatorChannel.close()
        responder.close()
    }
}
