using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Urna.Core.Protocol;
using Urna.Core.Voting;

namespace Urna.Admin.Views;

/// <summary>Simulador da urna (só com --dev): mostra a liberação recebida e deixa "votar" para concluir o ciclo.</summary>
public partial class SimulatorWindow : DialogWindow
{
    private readonly SimulatedUrna _urna;
    private string _choicesFor = "";
    private VoteChoice _choice = VoteChoice.BlankVote;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public SimulatorWindow(SimulatedUrna urna)
    {
        InitializeComponent();
        _urna = urna;
        _urna.Changed += OnChanged;
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();

        // Canto inferior direito da janela principal, para não cobrir a mesa.
        Loaded += (_, _) =>
        {
            if (Owner is { } owner)
            {
                Left = owner.Left + owner.ActualWidth - ActualWidth - 24;
                Top = owner.Top + owner.ActualHeight - ActualHeight - 24;
            }

            Refresh();
        };

        Closed += (_, _) =>
        {
            _timer.Stop();
            _urna.Changed -= OnChanged;
        };
    }

    private void OnChanged() => Dispatcher.BeginInvoke(new Action(Refresh));

    private void Refresh()
    {
        if (!_urna.IsConnected)
        {
            StatusText.Text = "Desconectada";
            DetailText.Text = "O notebook não está conectado a esta urna.";
        }
        else if (!_urna.Ready)
        {
            StatusText.Text = "Conectada, não pronta";
            DetailText.Text = "A urna recusa liberações.";
        }
        else if (_urna.ActiveTicket is not null)
        {
            TimeSpan left = _urna.ExpiresAt - DateTimeOffset.UtcNow;
            StatusText.Text = "Eleitor liberado";
            DetailText.Text = left > TimeSpan.Zero
                ? $"Bilhete {Convert.ToHexString(_urna.ActiveTicket)[..8]}… vale por mais {left:mm\\:ss}."
                : "O bilhete expirou.";
        }
        else
        {
            StatusText.Text = "Aguardando eleitor";
            DetailText.Text = "Nenhuma liberação ativa.";
        }

        RefreshChoices();
        VotesText.Text = $"Votos simulados nesta sessão: {_urna.VotesCast}";
        VoteButton.IsEnabled = _urna.IsConnected && _urna.ActiveTicket is not null;
        ReadyButton.Content = _urna.Ready ? "Marcar como NÃO pronta" : "Marcar como pronta";
    }

    private void RefreshChoices()
    {
        ElectionConfig? config = _urna.Config;
        string signature = config is null ? "" : Convert.ToHexString(config.Fingerprint) + config.Slates.Count;
        ConfigText.Text = config is null
            ? "Sem configuração da eleição (envie pela tela Urna)."
            : $"Configuração recebida: {config.Slates.Count} chapa(s), chave {SealedVote.ShortFingerprint(config.PublicKey)}. Votos selados guardados: {_urna.SealedVotes.Count}.";
        if (signature == _choicesFor)
            return;

        _choicesFor = signature;
        _choice = VoteChoice.BlankVote;
        ChoicePanel.Children.Clear();
        AddChoice("Branco", VoteChoice.BlankVote, isChecked: true);
        AddChoice("Nulo", VoteChoice.NullVote, isChecked: false);
        foreach (ConfigSlate slate in config?.Slates ?? Array.Empty<ConfigSlate>())
            AddChoice($"Chapa {slate.Number}", VoteChoice.ForSlate(slate.Number), isChecked: false);
    }

    private void AddChoice(string text, VoteChoice choice, bool isChecked)
    {
        var chip = new RadioButton
        {
            Content = text,
            GroupName = "SimChoice",
            IsChecked = isChecked,
            Style = (Style)FindResource("FilterChip"),
            Margin = new Thickness(0, 0, 6, 6),
        };
        chip.Checked += (_, _) => _choice = choice;
        ChoicePanel.Children.Add(chip);
    }

    private void OnVote(object sender, RoutedEventArgs e) => _urna.CastVote(_choice);

    private void OnToggleReady(object sender, RoutedEventArgs e) => _urna.Ready = !_urna.Ready;

    private void OnDrop(object sender, RoutedEventArgs e) => _urna.Dispose();
}
