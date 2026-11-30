using Urna.Core.Audit;
using Urna.Core.Elections;
using Urna.Core.Pairing;
using Urna.Core.Protocol;
using Urna.Core.Security;
using Urna.Core.Slates;
using Urna.Core.Storage;
using Urna.Core.Users;
using Urna.Core.Voters;

namespace Urna.Admin.Infrastructure;

public enum StartMode
{
    NeedsSetup,
    NeedsUnlock,
    Incomplete,
}

/// <summary>Estado compartilhado do aplicativo: cofre aberto, serviços e sessão atual.</summary>
public sealed class AppState : IDisposable
{
    private ElectionVault? _vault;
    private volatile bool _activityEnabled;

    public ElectionVault Vault => _vault ?? throw new InvalidOperationException("O banco está bloqueado.");
    public UserService Users { get; private set; } = null!;
    public SlateService Slates { get; private set; } = null!;
    public ElectionSettingsService Settings { get; private set; } = null!;
    public VoterService Voters { get; private set; } = null!;
    public AuditService Audit { get; private set; } = null!;
    public VotingDeskService Desk { get; private set; } = null!;
    public ElectionLifecycleService Lifecycle { get; private set; } = null!;
    public PairingService Pairing { get; private set; } = null!;
    public ElectionKeyService Keys { get; private set; } = null!;
    public ElectionConfigService ConfigBuilder { get; private set; } = null!;
    public ElectionCountService Counter { get; private set; } = null!;
    public UrnaLink Link { get; private set; } = null!;
    public SimulatedUrna? Simulator { get; private set; }
    public Session? Session { get; private set; }

    /// <summary>Ferramentas de desenvolvimento ligadas (<c>--dev</c>).</summary>
    public bool DevMode { get; set; }

    /// <summary>A conexão com a urna mudou ou um voto foi concluído. Disparado em thread de segundo plano.</summary>
    public event Action? LinkActivity;

    public static StartMode DetectStart(string directory)
    {
        bool db = File.Exists(Path.Combine(directory, ElectionVault.DbFileName));
        bool meta = File.Exists(Path.Combine(directory, ElectionVault.MetaFileName));
        if (db && meta) return StartMode.NeedsUnlock;
        if (!db && !meta) return StartMode.NeedsSetup;
        return StartMode.Incomplete;
    }

    public void Attach(ElectionVault vault)
    {
        _vault = vault;
        Users = new UserService(vault);
        Slates = new SlateService(vault, Users);
        Settings = new ElectionSettingsService(vault, Users);
        Voters = new VoterService(vault, Users);
        Audit = new AuditService(vault, Users);
        Desk = new VotingDeskService(vault, Users);
        Lifecycle = new ElectionLifecycleService(vault, Users);
        Pairing = new PairingService(vault, Users);
        Keys = new ElectionKeyService(vault, Users);
        ConfigBuilder = new ElectionConfigService(vault, Users, Settings, Slates, Keys);
        Counter = new ElectionCountService(vault, Users, Keys, Slates);

        Link?.Dispose();
        Link = new UrnaLink();
        Link.Changed += RaiseActivity;
        Link.VoteCompleted += OnVoteCompleted;
        _activityEnabled = true;
        Session = null;
    }

    public void SignIn(Session session) => Session = session;

    public void SignOut() => Session = null;

    /// <summary>Fecha o banco (a chave some da memória do aplicativo junto com a conexão).</summary>
    public void Lock()
    {
        _activityEnabled = false;
        StopSimulator();
        Link?.Dispose();
        Session = null;
        _vault?.Dispose();
        _vault = null;
    }

    /// <summary>Liga a urna simulada (só desenvolvimento): cria o par de transportes em memória e conecta o link do notebook.</summary>
    public async Task StartSimulatorAsync(Session session)
    {
        StopSimulator();
        byte[] key = Pairing.GetOrCreateKey(session);
        var (notebookSide, urnaSide) = InMemoryTransport.CreatePair();

        var simulator = new SimulatedUrna(urnaSide, key, requireConfig: true);
        simulator.Start();
        Simulator = simulator;

        UrnaLink link = Link;
        try
        {
            await Task.Run(() => link.Connect(notebookSide, key));
        }
        catch
        {
            StopSimulator();
            throw;
        }

        await TrySendConfigAsync();
    }

    /// <summary>Conecta à urna Android real ligada pelo cabo USB (via túnel ADB forward).</summary>
    public async Task ConnectUsbAsync(Session session)
    {
        StopSimulator();
        Link?.Disconnect();

        byte[] key = Pairing.GetOrCreateKey(session);
        UrnaLink link = Link ?? throw new InvalidOperationException("Link não inicializado.");
        await Task.Run(() =>
        {
            IFrameTransport transport = UsbAdbConnector.Connect();
            link.Connect(transport, key);
        });

        await TrySendConfigAsync();
    }

    public void DisconnectUrna()
    {
        StopSimulator();
        Link?.Disconnect();
    }

    /// <summary>
    /// Envia a configuração da eleição (chapas, fotos, chave pública) à urna conectada. Devolve <c>null</c> se não há urna
    /// conectada ou se ainda falta algo (chave, chapa); nesses casos nada é enviado e nada é mostrado.
    /// </summary>
    public async Task<ConfigSendResult?> TrySendConfigAsync()
    {
        Session? session = Session;
        UrnaLink link = Link;
        if (session is null || link.State is LinkState.Disconnected or LinkState.Connecting)
            return null;

        ElectionConfig config;
        try
        {
            config = await Task.Run(() => ConfigBuilder.Build(session));
        }
        catch (Exception ex) when (ex is InvalidOperationException or AccessDeniedException)
        {
            return null;
        }

        return await link.SendConfigAsync(config);
    }

    public void StopSimulator()
    {
        Link?.Disconnect();
        Simulator?.Dispose();
        Simulator = null;
    }

    private void OnVoteCompleted(VoteCompletedInfo info)
    {
        try
        {
            Desk.CompleteVote(info.TicketId);
        }
        catch (Exception)
        {
            // O erro fica sem exibição aqui (thread de segundo plano); a conferência final votos × votaram pega divergências.
        }

        RaiseActivity();
    }

    private void RaiseActivity()
    {
        if (_activityEnabled)
            LinkActivity?.Invoke();
    }

    public void Dispose() => Lock();
}
