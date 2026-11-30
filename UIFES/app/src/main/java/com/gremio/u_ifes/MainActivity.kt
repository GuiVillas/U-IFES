package com.gremio.u_ifes

import android.app.AlertDialog
import android.graphics.BitmapFactory
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.media.AudioManager
import android.media.ToneGenerator
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.widget.Button
import android.widget.EditText
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.activity.enableEdgeToEdge
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import com.gremio.u_ifes.protocol.PairingKey
import com.gremio.u_ifes.protocol.UrnaServer
import com.gremio.u_ifes.protocol.VoteChoice
import com.gremio.u_ifes.storage.UrnaStorage

class MainActivity : AppCompatActivity() {

    private lateinit var storage: UrnaStorage
    private lateinit var server: UrnaServer
    private val uiHandler = Handler(Looper.getMainLooper())

    // Views — Standby / Pareamento
    private lateinit var panelStandby: View
    private lateinit var txtElectionTitle: TextView
    private lateinit var bannerStatus: LinearLayout
    private lateinit var txtUrnaStatusHeadline: TextView
    private lateinit var txtUrnaStatusSub: TextView
    private lateinit var txtConfigDetails: TextView
    private lateinit var txtVotesCounter: TextView
    private lateinit var edtPairingCode: EditText

    // Views — Cabine de Votação (TSE)
    private lateinit var panelVoting: View
    private lateinit var txtBallotHeader: TextView
    private lateinit var txtBallotTimer: TextView
    private lateinit var lblNumero: TextView
    private lateinit var digitsContainer: LinearLayout
    private lateinit var imgSlatePhoto: ImageView
    private lateinit var txtSlateName: TextView
    private lateinit var txtSlateSlogan: TextView
    private lateinit var txtSlateMembers: TextView
    private lateinit var txtFooterInstructions: TextView

    // Views — Fim
    private lateinit var panelFim: View

    // Estado da digitação na cabine
    private var typedDigits = ""
    private var isBlankSelected = false
    private var showingFim = false
    private var wasVotingActive = false

    private val timerRunnable = object : Runnable {
        override fun run() {
            if (panelVoting.visibility == View.VISIBLE) {
                val sec = server.remainingSeconds()
                txtBallotTimer.text = String.format("Tempo: %02d:%02d", sec / 60, sec % 60)
                if (!server.hasActiveRelease() && !showingFim) {
                    refreshUi()
                }
            }
            uiHandler.postDelayed(this, 1000L)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContentView(R.layout.activity_main)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(R.id.main)) { v, insets ->
            val systemBars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            v.setPadding(systemBars.left, systemBars.top, systemBars.right, systemBars.bottom)
            insets
        }

        storage = UrnaStorage(this)
        bindViews()
        setupListeners()

        storage.getPairingCode()?.let { edtPairingCode.setText(it) }

        server = UrnaServer(storage) {
            uiHandler.post { refreshUi() }
        }
        server.start()
        refreshUi()
        uiHandler.postDelayed(timerRunnable, 1000L)
    }

    override fun onDestroy() {
        uiHandler.removeCallbacksAndMessages(null)
        server.close()
        super.onDestroy()
    }

    private fun bindViews() {
        panelStandby = findViewById(R.id.panelStandby)
        txtElectionTitle = findViewById(R.id.txtElectionTitle)
        bannerStatus = findViewById(R.id.bannerStatus)
        txtUrnaStatusHeadline = findViewById(R.id.txtUrnaStatusHeadline)
        txtUrnaStatusSub = findViewById(R.id.txtUrnaStatusSub)
        txtConfigDetails = findViewById(R.id.txtConfigDetails)
        txtVotesCounter = findViewById(R.id.txtVotesCounter)
        edtPairingCode = findViewById(R.id.edtPairingCode)

        panelVoting = findViewById(R.id.panelVoting)
        txtBallotHeader = findViewById(R.id.txtBallotHeader)
        txtBallotTimer = findViewById(R.id.txtBallotTimer)
        lblNumero = findViewById(R.id.lblNumero)
        digitsContainer = findViewById(R.id.digitsContainer)
        imgSlatePhoto = findViewById(R.id.imgSlatePhoto)
        txtSlateName = findViewById(R.id.txtSlateName)
        txtSlateSlogan = findViewById(R.id.txtSlateSlogan)
        txtSlateMembers = findViewById(R.id.txtSlateMembers)
        txtFooterInstructions = findViewById(R.id.txtFooterInstructions)

        panelFim = findViewById(R.id.panelFim)
    }

    private fun setupListeners() {
        findViewById<Button>(R.id.btnSavePairing).setOnClickListener {
            val input = edtPairingCode.text?.toString()
            val key = PairingKey.tryParse(input)
            if (key == null) {
                Toast.makeText(
                    this,
                    "Código de pareamento inválido. Confira os 14 grupos de 4 caracteres no notebook.",
                    Toast.LENGTH_LONG
                ).show()
            } else {
                storage.savePairingKey(key)
                edtPairingCode.setText(PairingKey.toCode(key))
                Toast.makeText(this, "Chave de pareamento salva! Pronta para conexão USB.", Toast.LENGTH_SHORT).show()
                refreshUi()
            }
        }

        findViewById<Button>(R.id.btnResetUrna).setOnClickListener {
            AlertDialog.Builder(this)
                .setTitle("Zerar urna")
                .setMessage("Apagar a configuração da eleição e todos os votos selados guardados nesta urna?")
                .setPositiveButton("Zerar") { _, _ ->
                    storage.clearAllVotesAndConfig()
                    server.reloadConfig()
                    Toast.makeText(this, "Urna zerada.", Toast.LENGTH_SHORT).show()
                }
                .setNegativeButton("Cancelar", null)
                .show()
        }

        findViewById<Button>(R.id.btnDemoVote).setOnClickListener {
            server.startDemoElectionIfNeeded()
        }

        findViewById<Button>(R.id.btnLockKiosk).setOnClickListener {
            try {
                startLockTask()
                Toast.makeText(this, "Modo quiosque (fixação de tela) solicitado.", Toast.LENGTH_SHORT).show()
            } catch (_: Exception) {
                Toast.makeText(this, "Não foi possível ativar a fixação de tela neste dispositivo.", Toast.LENGTH_SHORT).show()
            }
        }

        val digitButtons = listOf(
            R.id.key0 to '0', R.id.key1 to '1', R.id.key2 to '2', R.id.key3 to '3', R.id.key4 to '4',
            R.id.key5 to '5', R.id.key6 to '6', R.id.key7 to '7', R.id.key8 to '8', R.id.key9 to '9'
        )
        for ((id, digit) in digitButtons) {
            findViewById<Button>(id).setOnClickListener { onDigitPressed(digit) }
        }

        findViewById<Button>(R.id.btnBranco).setOnClickListener { onBrancoPressed() }
        findViewById<Button>(R.id.btnCorrige).setOnClickListener { onCorrigePressed() }
        findViewById<Button>(R.id.btnConfirma).setOnClickListener { onConfirmaPressed() }
    }

    private fun refreshUi() {
        if (showingFim) return

        val activeRelease = server.hasActiveRelease()
        if (activeRelease) {
            if (!wasVotingActive) {
                wasVotingActive = true
                typedDigits = ""
                isBlankSelected = false
            }
            panelStandby.visibility = View.GONE
            panelFim.visibility = View.GONE
            panelVoting.visibility = View.VISIBLE
            renderBallotScreen()
            return
        }

        wasVotingActive = false
        panelVoting.visibility = View.GONE
        panelFim.visibility = View.GONE
        panelStandby.visibility = View.VISIBLE

        val cfg = server.config
        val hasKey = storage.getPairingKey() != null
        val connected = server.isConnected
        val voteCount = storage.getVoteCount()

        txtVotesCounter.text = "Votos selados guardados nesta urna: $voteCount"

        if (cfg != null) {
            txtElectionTitle.text = "${cfg.electionName} · ${cfg.ballotDigits} dígito(s)"
            val slatesSummary = cfg.slates.joinToString("\n") { "  • ${it.number} — ${it.name}" }
            txtConfigDetails.text =
                "Eleição: ${cfg.electionName}\n" +
                "Chave pública (impressão digital): ${cfg.shortFingerprint}\n" +
                "Chapas carregadas (${cfg.slates.size}):\n$slatesSummary"
        } else {
            txtElectionTitle.text = "IFES Campus Serra · Modo Offline Criptografado"
            txtConfigDetails.text = "Nenhuma configuração de eleição recebida ainda."
        }

        when {
            !hasKey -> {
                bannerStatus.setBackgroundColor(Color.parseColor("#FFF4E0"))
                txtUrnaStatusHeadline.setTextColor(Color.parseColor("#9A5B00"))
                txtUrnaStatusHeadline.text = "1. FALTA PAREAR COM O NOTEBOOK"
                txtUrnaStatusSub.text = "Digite ou cole abaixo o código de pareamento exibido na aba 'Urna' do notebook."
            }
            !connected && cfg == null -> {
                bannerStatus.setBackgroundColor(Color.parseColor("#FFFFFF"))
                txtUrnaStatusHeadline.setTextColor(Color.parseColor("#18212F"))
                txtUrnaStatusHeadline.text = "2. PAREADA — AGUARDANDO CONEXÃO USB DO NOTEBOOK"
                txtUrnaStatusSub.text = "Conecte o cabo USB e clique em 'Conectar urna (cabo USB)' na aba Urna do notebook."
            }
            connected && cfg == null -> {
                bannerStatus.setBackgroundColor(Color.parseColor("#FFF4E0"))
                txtUrnaStatusHeadline.setTextColor(Color.parseColor("#9A5B00"))
                txtUrnaStatusHeadline.text = "CONECTADA AO NOTEBOOK — AGUARDANDO CONFIGURAÇÃO"
                txtUrnaStatusSub.text = "No notebook, gere a chave da eleição e envie a configuração para a urna."
            }
            connected -> {
                bannerStatus.setBackgroundColor(Color.parseColor("#E6F4EC"))
                txtUrnaStatusHeadline.setTextColor(Color.parseColor("#176B3A"))
                txtUrnaStatusHeadline.text = "URNA PRONTA — AGUARDANDO LIBERAÇÃO DO MESÁRIO"
                txtUrnaStatusSub.text = "Conectada ao notebook pelo cabo USB. Assim que o mesário aprovar um aluno, a cabine abrirá automaticamente."
            }
            else -> {
                bannerStatus.setBackgroundColor(Color.parseColor("#FFFFFF"))
                txtUrnaStatusHeadline.setTextColor(Color.parseColor("#18212F"))
                txtUrnaStatusHeadline.text = "CONFIGURADA — DESCONECTADA DO NOTEBOOK"
                txtUrnaStatusSub.text = "Reconecte pelo cabo USB no notebook para receber liberações ou enviar os votos para apuração."
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Lógica da Cabine de Votação (TSE)
    // ---------------------------------------------------------------------------------------------

    private fun onDigitPressed(digit: Char) {
        val cfg = server.config ?: return
        if (isBlankSelected) return
        if (typedDigits.length >= cfg.ballotDigits) return

        playKeyBeep()
        typedDigits += digit
        renderBallotScreen()
    }

    private fun onBrancoPressed() {
        if (typedDigits.isNotEmpty()) {
            Toast.makeText(this, "Para votar em BRANCO, o campo de número deve estar vazio. Aperte CORRIGE primeiro.", Toast.LENGTH_SHORT).show()
            return
        }
        playKeyBeep()
        isBlankSelected = true
        renderBallotScreen()
    }

    private fun onCorrigePressed() {
        playKeyBeep()
        typedDigits = ""
        isBlankSelected = false
        renderBallotScreen()
    }

    private fun onConfirmaPressed() {
        val cfg = server.config ?: return
        val choice: VoteChoice = when {
            isBlankSelected -> VoteChoice.BlankVote
            typedDigits.length == cfg.ballotDigits -> {
                val slate = cfg.findSlate(typedDigits)
                if (slate != null) VoteChoice.forSlate(slate.number) else VoteChoice.NullVote
            }
            else -> {
                Toast.makeText(this, "Digite os ${cfg.ballotDigits} dígitos da chapa ou aperte BRANCO.", Toast.LENGTH_SHORT).show()
                return
            }
        }

        if (!server.castVote(choice)) {
            refreshUi()
            return
        }

        playConfirmMelody()
        showingFim = true
        panelVoting.visibility = View.GONE
        panelStandby.visibility = View.GONE
        panelFim.visibility = View.VISIBLE

        uiHandler.postDelayed({
            showingFim = false
            refreshUi()
        }, 2200L)
    }

    private fun renderBallotScreen() {
        val cfg = server.config ?: return
        val demoTag = if (server.isDemoVoting) " (MODO DEMONSTRAÇÃO)" else ""
        txtBallotHeader.text = "${cfg.electionName.uppercase()}$demoTag"

        val sec = server.remainingSeconds()
        txtBallotTimer.text = String.format("Tempo: %02d:%02d", sec / 60, sec % 60)

        // Renderiza as caixinhas de dígitos
        digitsContainer.removeAllViews()
        if (isBlankSelected) {
            lblNumero.visibility = View.GONE
            digitsContainer.visibility = View.GONE
        } else {
            lblNumero.visibility = View.VISIBLE
            digitsContainer.visibility = View.VISIBLE
            val density = resources.displayMetrics.density
            for (i in 0 until cfg.ballotDigits) {
                val box = TextView(this).apply {
                    val w = (48 * density).toInt()
                    val h = (58 * density).toInt()
                    layoutParams = LinearLayout.LayoutParams(w, h).apply {
                        marginEnd = (8 * density).toInt()
                    }
                    gravity = Gravity.CENTER
                    textSize = 26f
                    setTypeface(typeface, Typeface.BOLD)
                    setTextColor(Color.parseColor("#18212F"))
                    text = if (i < typedDigits.length) typedDigits[i].toString() else ""
                    background = GradientDrawable().apply {
                        setColor(Color.WHITE)
                        val isCurrent = i == typedDigits.length
                        setStroke(
                            (if (isCurrent) 3 * density else 2 * density).toInt(),
                            Color.parseColor(if (isCurrent) "#2B8A3E" else "#18212F")
                        )
                    }
                }
                digitsContainer.addView(box)
            }
        }

        when {
            isBlankSelected -> {
                imgSlatePhoto.visibility = View.GONE
                txtSlateName.text = "VOTO EM BRANCO"
                txtSlateName.setTextColor(Color.parseColor("#18212F"))
                txtSlateSlogan.text = "Voto de oposição a todas as chapas"
                txtSlateMembers.text = "Se os votos em branco passarem de 50% dos votos válidos, a eleição é anulada."
                txtFooterInstructions.visibility = View.VISIBLE
            }
            typedDigits.length < cfg.ballotDigits -> {
                imgSlatePhoto.visibility = View.GONE
                txtSlateName.text = "Digite o número da chapa (${cfg.ballotDigits} dígitos)"
                txtSlateName.setTextColor(Color.parseColor("#5B6678"))
                txtSlateSlogan.text = "Ou aperte a tecla BRANCO para votar em branco."
                txtSlateMembers.text = ""
                txtFooterInstructions.visibility = View.INVISIBLE
            }
            else -> {
                val slate = cfg.findSlate(typedDigits)
                txtFooterInstructions.visibility = View.VISIBLE
                if (slate != null) {
                    txtSlateName.text = slate.name
                    txtSlateName.setTextColor(Color.parseColor("#18212F"))
                    txtSlateSlogan.text = slate.slogan
                    txtSlateMembers.text = slate.members.joinToString("\n") { m ->
                        if (m.title.isNotBlank()) "${m.title}: ${m.name}" else m.name
                    }
                    if (slate.photo.isNotEmpty()) {
                        val bmp = BitmapFactory.decodeByteArray(slate.photo, 0, slate.photo.size)
                        if (bmp != null) {
                            imgSlatePhoto.setImageBitmap(bmp)
                            imgSlatePhoto.visibility = View.VISIBLE
                        } else {
                            imgSlatePhoto.visibility = View.GONE
                        }
                    } else {
                        imgSlatePhoto.visibility = View.GONE
                    }
                } else {
                    imgSlatePhoto.visibility = View.GONE
                    txtSlateName.text = "NÚMERO ERRADO — VOTO NULO"
                    txtSlateName.setTextColor(Color.parseColor("#B42318"))
                    txtSlateSlogan.text = "Não existe chapa com o número $typedDigits."
                    txtSlateMembers.text = "Se confirmar, seu voto será NULO (cancelado e fora da apuração)."
                }
            }
        }
    }

    private fun playKeyBeep() {
        try {
            val tg = ToneGenerator(AudioManager.STREAM_MUSIC, 70)
            tg.startTone(ToneGenerator.TONE_DTMF_1, 70)
            uiHandler.postDelayed({ tg.release() }, 120L)
        } catch (_: Exception) {}
    }

    private fun playConfirmMelody() {
        try {
            val tg = ToneGenerator(AudioManager.STREAM_MUSIC, 90)
            tg.startTone(ToneGenerator.TONE_CDMA_ALERT_CALL_GUARD, 600)
            uiHandler.postDelayed({ tg.release() }, 700L)
        } catch (_: Exception) {}
    }
}
