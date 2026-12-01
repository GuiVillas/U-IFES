package com.gremio.u_ifes.protocol

import com.gremio.u_ifes.storage.UrnaStorage
import java.io.Closeable
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

/**
 * Servidor da Urna Android que escuta conexões do notebook pelo cabo USB (porta local 28451 via ADB forward),
 * negocia o canal seguro ECDH+AES-GCM, recebe a configuração da eleição, gerencia o bilhete ativo de 10 minutos,
 * sela e guarda os votos e responde pedidos de coleta para apuração.
 */
class UrnaServer(
    private val storage: UrnaStorage,
    private val onStateChanged: () -> Unit
) : Closeable {

    private val lock = Any()
    private val sendExecutor: ExecutorService = Executors.newSingleThreadExecutor { r ->
        Thread(r, "UrnaServerSend").apply { isDaemon = true }
    }
    @Volatile private var running = false
    private var serverSocket: ServerSocket? = null
    private var activeChannel: SecureChannel? = null

    @Volatile var isConnected: Boolean = false
        private set

    var config: ElectionConfig? = storage.loadConfig()
        private set

    private var activeTicket: ByteArray? = null
    private var ticketExpiresAtMillis: Long = 0L
    private val pendingVoteDones = ArrayList<ByteArray>()

    private var incomingConfig: ByteArray? = null
    private var incomingReceived: Int = 0
    private var incomingHash: ByteArray = ByteArray(0)

    /** Modo demonstração local (libera uma votação de teste sem precisar do notebook). */
    @Volatile var isDemoVoting: Boolean = false
        private set

    fun start(port: Int = DEFAULT_PORT) {
        if (running) return
        running = true
        Thread({ acceptLoop(port) }, "UrnaServerAccept").apply { isDaemon = true }.start()
        Thread({ expirationLoop() }, "UrnaTicketWatch").apply { isDaemon = true }.start()
    }

    fun hasActiveRelease(): Boolean {
        if (isDemoVoting) return true
        synchronized(lock) {
            expireIfNeededLocked()
            return activeTicket != null
        }
    }

    fun remainingSeconds(): Int {
        if (isDemoVoting) return 600
        synchronized(lock) {
            expireIfNeededLocked()
            if (activeTicket == null) return 0
            return maxOf(0, ((ticketExpiresAtMillis - System.currentTimeMillis()) / 1000L).toInt())
        }
    }

    fun startDemoElectionIfNeeded() {
        synchronized(lock) {
            if (config == null) {
                val (_, pub) = CryptoPrimitives.generateP256KeyPair()
                config = ElectionConfig(
                    "Eleição de Demonstração — Grêmio IFES",
                    2,
                    pub,
                    listOf(
                        ConfigSlate(
                            "01", "Chapa Integração", "Grêmio ativo para todos!",
                            ByteArray(0),
                            listOf(
                                ConfigMember("Ana Beatriz Souza", "Presidente"),
                                ConfigMember("Lucas Gabriel Lima", "Vice-Presidente"),
                                ConfigMember("Marina Costa", "Secretária-Geral")
                            )
                        ),
                        ConfigSlate(
                            "02", "Chapa Voz Estudantil", "Inovação, cultura e esporte no campus",
                            ByteArray(0),
                            listOf(
                                ConfigMember("Pedro Henrique Alves", "Presidente"),
                                ConfigMember("Júlia Ferreira", "Vice-Presidente")
                            )
                        )
                    )
                )
            }
            isDemoVoting = true
        }
        onStateChanged()
    }

    /**
     * Confirma o voto do eleitor:
     * - Em votação real: sela os 125 bytes com a chave pública da eleição, grava no SQLite com ID aleatório
     *   e envia VoteDone(bilhete, vazio) ao notebook.
     * - Em modo demonstração: apenas encerra a tela de demonstração sem contaminar a urna real.
     */
    fun castVote(choice: VoteChoice): Boolean {
        if (isDemoVoting) {
            isDemoVoting = false
            onStateChanged()
            return true
        }

        val ticket: ByteArray
        val currentConfig: ElectionConfig
        synchronized(lock) {
            expireIfNeededLocked()
            val t = activeTicket ?: return false
            val cfg = config ?: return false
            ticket = t
            activeTicket = null
            currentConfig = cfg

            val envelope = SealedVote.seal(choice, currentConfig.publicKey)
            storage.storeSealedVote(envelope)
            pendingVoteDones.add(ticket)
        }

        enqueueSend {
            val ch = synchronized(lock) { activeChannel } ?: return@enqueueSend
            try {
                ch.send(ProtocolMessage.VoteDone(ticket, ByteArray(0)))
                ch.send(ProtocolMessage.Status(currentState()))
            } catch (_: Exception) {
            }
        }

        onStateChanged()
        return true
    }

    private fun enqueueSend(action: () -> Unit) {
        try {
            sendExecutor.execute(action)
        } catch (_: Exception) {
        }
    }

    fun reloadConfig() {
        synchronized(lock) {
            config = storage.loadConfig()
        }
        onStateChanged()
    }

    override fun close() {
        running = false
        sendExecutor.shutdownNow()
        try { serverSocket?.close() } catch (_: Exception) {}
        synchronized(lock) {
            try { activeChannel?.close() } catch (_: Exception) {}
            activeChannel = null
            isConnected = false
        }
    }

    private fun acceptLoop(port: Int) {
        while (running) {
            try {
                val server = ServerSocket(port, 1, InetAddress.getByName("127.0.0.1"))
                serverSocket = server
                while (running) {
                    val client = server.accept()
                    handleClient(client)
                }
            } catch (_: Exception) {
                if (running) Thread.sleep(1000)
            } finally {
                try { serverSocket?.close() } catch (_: Exception) {}
            }
        }
    }

    private fun handleClient(socket: Socket) {
        val key = storage.getPairingKey()
        if (key == null) {
            try { socket.close() } catch (_: Exception) {}
            return
        }

        val transport = SocketFrameTransport(socket)
        val channel = try {
            SecureChannel.establish(transport, key, ChannelRole.RESPONDER, 15_000)
        } catch (_: Exception) {
            transport.close()
            return
        }

        val pending: List<ByteArray>
        synchronized(lock) {
            try { activeChannel?.close() } catch (_: Exception) {}
            activeChannel = channel
            isConnected = true
            pending = pendingVoteDones.toList()
        }
        onStateChanged()

        try {
            for (ticket in pending) {
                channel.send(ProtocolMessage.VoteDone(ticket, ByteArray(0)))
            }
            channel.send(ProtocolMessage.Status(currentState()))
            while (running) {
                val msg = channel.receive(300) ?: continue
                handleMessage(channel, msg)
            }
        } catch (_: Exception) {
        } finally {
            synchronized(lock) {
                if (activeChannel === channel) {
                    activeChannel = null
                    isConnected = false
                }
            }
            channel.close()
            onStateChanged()
        }
    }

    private fun handleMessage(channel: SecureChannel, message: ProtocolMessage) {
        when (message) {
            is ProtocolMessage.Ping -> {
                channel.send(ProtocolMessage.Status(currentState()))
            }
            is ProtocolMessage.Authorize -> {
                val ack: ProtocolMessage.AuthorizeAck
                synchronized(lock) {
                    expireIfNeededLocked()
                    ack = when {
                        config == null -> ProtocolMessage.AuthorizeAck(message.ticketId, false, AuthorizeRefusal.NOT_READY)
                        activeTicket != null -> ProtocolMessage.AuthorizeAck(message.ticketId, false, AuthorizeRefusal.BUSY)
                        message.validSeconds <= 0 -> ProtocolMessage.AuthorizeAck(message.ticketId, false, AuthorizeRefusal.INVALID_TICKET)
                        else -> {
                            isDemoVoting = false
                            activeTicket = message.ticketId
                            ticketExpiresAtMillis = System.currentTimeMillis() + message.validSeconds * 1000L
                            ProtocolMessage.AuthorizeAck(message.ticketId, true, AuthorizeRefusal.NONE)
                        }
                    }
                }
                channel.send(ack)
                channel.send(ProtocolMessage.Status(currentState()))
                onStateChanged()
            }
            is ProtocolMessage.Cancel -> {
                val wasActive: Boolean
                synchronized(lock) {
                    expireIfNeededLocked()
                    wasActive = activeTicket != null && activeTicket!!.contentEquals(message.ticketId)
                    if (wasActive) activeTicket = null
                }
                channel.send(ProtocolMessage.CancelAck(message.ticketId, wasActive))
                channel.send(ProtocolMessage.Status(currentState()))
                onStateChanged()
            }
            is ProtocolMessage.ConfigStart -> {
                var busy = false
                synchronized(lock) {
                    expireIfNeededLocked()
                    busy = activeTicket != null
                    if (!busy) {
                        incomingConfig = ByteArray(message.totalLength)
                        incomingReceived = 0
                        incomingHash = message.sha256
                    }
                }
                if (busy) {
                    channel.send(ProtocolMessage.ConfigResult(false, ConfigRefusal.BUSY, ByteArray(ProtocolCodec.HASH_LENGTH)))
                }
            }
            is ProtocolMessage.ConfigChunk -> {
                var result: ProtocolMessage.ConfigResult? = null
                synchronized(lock) {
                    val buf = incomingConfig ?: return
                    if (message.offset != incomingReceived || message.offset + message.data.size > buf.size) {
                        incomingConfig = null
                        result = ProtocolMessage.ConfigResult(false, ConfigRefusal.INCOMPLETE, ByteArray(ProtocolCodec.HASH_LENGTH))
                    } else {
                        System.arraycopy(message.data, 0, buf, message.offset, message.data.size)
                        incomingReceived += message.data.size
                        if (incomingReceived == buf.size) {
                            incomingConfig = null
                            result = acceptConfigLocked(buf)
                        }
                    }
                }
                result?.let { res ->
                    channel.send(res)
                    channel.send(ProtocolMessage.Status(currentState()))
                    onStateChanged()
                }
            }
            is ProtocolMessage.VoteDoneAck -> {
                synchronized(lock) {
                    pendingVoteDones.removeAll { it.contentEquals(message.ticketId) }
                }
            }
            is ProtocolMessage.CollectRequest -> {
                val votes = storage.getAllSealedVotesShuffled()
                if (votes.isEmpty()) {
                    channel.send(ProtocolMessage.CollectBatch(0, 0, emptyList()))
                } else {
                    var offset = 0
                    while (offset < votes.size) {
                        val end = minOf(votes.size, offset + ProtocolCodec.MAX_BATCH_ENVELOPES)
                        channel.send(ProtocolMessage.CollectBatch(votes.size, offset, votes.subList(offset, end)))
                        offset = end
                    }
                }
            }
            else -> {}
        }
    }

    private fun acceptConfigLocked(blob: ByteArray): ProtocolMessage.ConfigResult {
        val emptyHash = ByteArray(ProtocolCodec.HASH_LENGTH)
        val actualHash = CryptoPrimitives.sha256(blob)
        if (!CryptoPrimitives.constantTimeEquals(actualHash, incomingHash)) {
            return ProtocolMessage.ConfigResult(false, ConfigRefusal.INCOMPLETE, emptyHash)
        }
        return try {
            val parsed = ElectionConfig.parse(blob)
            storage.saveConfig(parsed)
            config = parsed
            ProtocolMessage.ConfigResult(true, ConfigRefusal.NONE, parsed.fingerprint)
        } catch (_: Exception) {
            ProtocolMessage.ConfigResult(false, ConfigRefusal.MALFORMED, emptyHash)
        }
    }

    private fun currentState(): UrnaState {
        synchronized(lock) {
            expireIfNeededLocked()
            if (config == null) return UrnaState.NOT_READY
            return if (activeTicket == null) UrnaState.IDLE else UrnaState.VOTING
        }
    }

    private fun expireIfNeededLocked(): Boolean {
        if (activeTicket != null && System.currentTimeMillis() >= ticketExpiresAtMillis) {
            activeTicket = null
            return true
        }
        return false
    }

    private fun expirationLoop() {
        while (running) {
            Thread.sleep(1000)
            var expired = false
            var channel: SecureChannel? = null
            synchronized(lock) {
                if (expireIfNeededLocked()) {
                    expired = true
                    channel = activeChannel
                }
            }
            if (expired) {
                try { channel?.send(ProtocolMessage.Status(currentState())) } catch (_: Exception) {}
                onStateChanged()
            }
        }
    }

    companion object {
        const val DEFAULT_PORT = 28451
    }
}
