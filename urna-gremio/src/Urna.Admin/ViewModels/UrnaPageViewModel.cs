using System.Windows;
using System.Windows.Media;
using QRCoder;
using Urna.Admin.Infrastructure;
using Urna.Core.Elections;
using Urna.Core.Protocol;

namespace Urna.Admin.ViewModels;

/// <summary>Tela "Urna" (master): pareamento por QR/código, situação da conexão e, em modo --dev, o simulador.</summary>
public sealed class UrnaPageViewModel : ScreenViewModel, IDisposable
{
    private readonly AppState _state;
    private ImageSource? _qr;
    private string _code = "";
    private bool _disposed;

    public UrnaPageViewModel(AppState state)
    {
        _state = state;
        state.LinkActivity += OnActivity;
        LoadKey(regenerate: false);
        RaiseStatus();
    }

    public ImageSource? QrImage { get => _qr; private set => Set(ref _qr, value); }
    public string CodeText { get => _code; private set => Set(ref _code, value); }

    public SimulatedUrna? Simulator => _state.Simulator;
    public bool IsDev => _state.DevMode;
    public bool SimulatorRunning => _state.Simulator is not null;
    public bool SimulatorStopped => IsDev && !SimulatorRunning;
    public bool ShowSimulatorControls => IsDev && SimulatorRunning;

    public ElectionKeyInfo? KeyInfo => _state.Keys.Get(_state.Session!);
    public bool HasKey => KeyInfo is not null;
    public bool NoKey => !HasKey;
    public string KeyFingerprint => KeyInfo?.Fingerprint ?? "";
    public string KeyButtonText => HasKey ? "Refazer chave da eleição" : "Gerar chave da eleição";
    public bool CanSendConfig => IsConnected && HasKey;

    public bool CanRegenerate => _state.Settings.Get().State == ElectionState.Preparation;

    public string StatusText => _state.Link.State switch
    {
        LinkState.Disconnected => "Urna desconectada",
        LinkState.Connecting => "Conectando à urna…",
        LinkState.NotReady => "Urna conectada, mas ainda não está pronta",
        LinkState.Ready => "Urna conectada e pronta",
        LinkState.Voting => "Urna conectada: eleitor votando",
        _ => "",
    };

    public bool IsConnected => _state.Link.State is LinkState.Ready or LinkState.Voting or LinkState.NotReady;
    public bool IsDisconnected => !IsConnected;
    public bool RealUrnaConnected => IsConnected && !SimulatorRunning;

    public async Task ConnectUsbAsync()
    {
        IsBusy = true;
        try
        {
            await _state.ConnectUsbAsync(_state.Session!);
            Succeed("Urna conectada pelo cabo USB.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
        finally
        {
            IsBusy = false;
            RaiseStatus();
        }
    }

    public void DisconnectUsb()
    {
        _state.DisconnectUrna();
        Notice("Urna desconectada.");
        RaiseStatus();
    }

    /// <summary>Gera (ou refaz) a chave da eleição com as senhas dos dois masters. Erros sobem para o diálogo.</summary>
    public async Task<CeremonyResult> GenerateKeyAsync(string passwordA, string passwordB)
    {
        var keys = _state.Keys;
        var session = _state.Session!;
        CeremonyResult result = await Task.Run(() => keys.Generate(session, passwordA, passwordB));
        RaiseStatus();
        await SendConfigAsync(quiet: true);
        return result;
    }

    /// <summary>Envia a configuração (chapas, fotos, chave pública) à urna conectada.</summary>
    public async Task SendConfigAsync(bool quiet = false)
    {
        try
        {
            ConfigSendResult? sent = await _state.TrySendConfigAsync();
            if (sent is null)
            {
                if (!quiet)
                    Warn("Para enviar, conecte a urna e confira se há chave da eleição e ao menos uma chapa.");
            }
            else if (sent.Accepted)
            {
                Succeed("Configuração enviada. A urna confirmou a chave " +
                        SealedVoteFingerprint(sent.Fingerprint) + ".");
            }
            else
            {
                Warn(sent.Describe());
            }
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
        finally
        {
            RaiseStatus();
        }
    }

    private static string SealedVoteFingerprint(byte[] fingerprint)
    {
        string hex = Convert.ToHexString(fingerprint)[..16];
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    public void Regenerate()
    {
        _state.StopSimulator();
        LoadKey(regenerate: true);
        RaiseStatus();
    }

    public async Task StartSimulatorAsync()
    {
        IsBusy = true;
        try
        {
            await _state.StartSimulatorAsync(_state.Session!);
            Notice("Simulador de urna conectado.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
        finally
        {
            IsBusy = false;
            RaiseStatus();
        }
    }

    public void StopSimulator()
    {
        _state.StopSimulator();
        RaiseStatus();
    }

    public void Dispose()
    {
        _disposed = true;
        _state.LinkActivity -= OnActivity;
    }

    private void LoadKey(bool regenerate)
    {
        try
        {
            byte[] key = regenerate
                ? _state.Pairing.Regenerate(_state.Session!)
                : _state.Pairing.GetOrCreateKey(_state.Session!);

            CodeText = PairingKey.ToCode(key);
            QrImage = BuildQr(PairingKey.ToQrPayload(key));
            if (regenerate)
                Succeed("Nova chave de pareamento gerada. A urna precisa ser pareada de novo.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    private static ImageSource? BuildQr(string payload)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        byte[] png = new PngByteQRCode(data).GetGraphic(8);
        return ImageHelper.FromBytes(png);
    }

    private void OnActivity()
    {
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_disposed)
                RaiseStatus();
        }));
    }

    private void RaiseStatus()
    {
        Raise(nameof(StatusText)); Raise(nameof(IsConnected)); Raise(nameof(IsDisconnected)); Raise(nameof(RealUrnaConnected));
        Raise(nameof(SimulatorRunning));
        Raise(nameof(SimulatorStopped)); Raise(nameof(ShowSimulatorControls)); Raise(nameof(CanRegenerate));
        Raise(nameof(IsDev)); Raise(nameof(HasKey)); Raise(nameof(NoKey)); Raise(nameof(KeyFingerprint));
        Raise(nameof(KeyButtonText)); Raise(nameof(CanSendConfig));
    }
}
