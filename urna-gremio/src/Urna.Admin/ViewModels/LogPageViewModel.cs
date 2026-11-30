using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Urna.Admin.Infrastructure;
using Urna.Core.Audit;

namespace Urna.Admin.ViewModels;

/// <summary>Uma linha do registro (log de auditoria) já em formato de tela.</summary>
public sealed class LogRow
{
    public LogRow(LogEntry entry, bool isBad)
    {
        Entry = entry;
        IsBad = isBad;
        Seq = entry.Seq;
        User = entry.Usuario;
        Code = entry.Acao;
        Details = entry.Detalhes;
        Label = LogLabels.Label(entry.Acao);
        Category = LogLabels.Category(entry.Acao);
        TimeText = DateTimeOffset.TryParse(entry.DataHora, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out DateTimeOffset when)
            ? when.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture)
            : entry.DataHora;
    }

    public LogEntry Entry { get; }
    public bool IsBad { get; }
    public long Seq { get; }
    public string User { get; }
    public string Code { get; }
    public string Details { get; }
    public string Label { get; }
    public string Category { get; }
    public string TimeText { get; }
    public bool HasDetails => !string.IsNullOrWhiteSpace(Details);
}

/// <summary>Rótulos em português e agrupamento dos códigos de ação do log.</summary>
public static class LogLabels
{
    public const string All = "Todas";
    public const string Access = "Acesso";
    public const string Users = "Usuários";
    public const string Slates = "Chapas";
    public const string Voters = "Eleitores";
    public const string Settings = "Configurações";
    public const string Voting = "Votação";
    public const string System = "Sistema";

    public static readonly string[] Categories = { All, Access, Users, Slates, Voters, Settings, Voting, System };

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["INSTALACAO"] = "Instalação",
        ["DESBLOQUEIO"] = "Banco desbloqueado",
        ["LOGIN_OK"] = "Login",
        ["LOGIN_FALHA"] = "Falha de login",
        ["LOGIN_BLOQUEADO"] = "Login bloqueado",
        ["CONFIRMACAO_FALHA"] = "Falha na confirmação dos masters",
        ["ACESSO_NEGADO"] = "Acesso negado",
        ["SENHA_ALTERADA"] = "Senha alterada",
        ["SENHA_TROCA_FALHA"] = "Falha ao trocar a senha",
        ["SENHA_REDEFINIDA"] = "Senha redefinida",
        ["USUARIO_CRIADO"] = "Usuário criado",
        ["USUARIO_DESATIVADO"] = "Usuário desativado",
        ["USUARIO_REATIVADO"] = "Usuário reativado",
        ["CONFIG_ALTERADA"] = "Configuração alterada",
        ["CHAPA_CRIADA"] = "Chapa criada",
        ["CHAPA_ALTERADA"] = "Chapa alterada",
        ["CHAPA_FOTO"] = "Foto da chapa",
        ["CHAPA_REMOVIDA"] = "Chapa removida",
        ["ELEITOR_CADASTRADO"] = "Eleitor cadastrado",
        ["ELEITOR_ALTERADO"] = "Eleitor alterado",
        ["ELEITOR_APTIDAO"] = "Aptidão do eleitor",
        ["ELEITOR_REMOVIDO"] = "Eleitor removido",
        ["ELEITORES_IMPORTADOS"] = "Eleitores importados",
        ["ELEITOR_NA_HORA"] = "Eleitor incluído na hora",
        ["LOG_VERIFICADO"] = "Integridade verificada",
        ["ELEICAO_ABERTA"] = "Votação aberta",
        ["ELEICAO_ENCERRADA"] = "Votação encerrada",
        ["VOTO_APROVADO"] = "Voto aprovado",
        ["VOTO_RECUSADO"] = "Voto recusado",
        ["VOTO_CONCLUIDO"] = "Voto concluído",
        ["VOTO_CONCLUIDO_CONFLITO"] = "Voto concluído com conflito",
        ["LIBERACAO_CANCELADA"] = "Liberação cancelada",
        ["LIBERACAO_FALHOU"] = "Liberação falhou",
        ["PAREAMENTO_CRIADO"] = "Pareamento criado",
        ["PAREAMENTO_REGERADO"] = "Pareamento refeito",
        ["CHAVE_ELEICAO_GERADA"] = "Chave da eleição gerada",
        ["CHAVE_ELEICAO_REFEITA"] = "Chave da eleição refeita",
        ["CHAVE_ELEICAO_ABERTA"] = "Chave da eleição aberta",
        ["ELEICAO_APURADA"] = "Eleição apurada",
    };

    public static string Label(string code) => Labels.TryGetValue(code, out string? label) ? label : code;

    public static string Category(string code)
    {
        if (code is "LOGIN_OK" or "LOGIN_FALHA" or "LOGIN_BLOQUEADO" or "ACESSO_NEGADO" or "DESBLOQUEIO"
            or "SENHA_ALTERADA" or "SENHA_TROCA_FALHA" or "CONFIRMACAO_FALHA")
            return Access;
        if (code.StartsWith("USUARIO_", StringComparison.Ordinal) || code == "SENHA_REDEFINIDA")
            return Users;
        if (code.StartsWith("CHAPA_", StringComparison.Ordinal))
            return Slates;
        if (code.StartsWith("ELEITOR", StringComparison.Ordinal))
            return Voters;
        if (code == "CONFIG_ALTERADA")
            return Settings;
        if (code.StartsWith("VOTO_", StringComparison.Ordinal) || code.StartsWith("LIBERACAO_", StringComparison.Ordinal)
            || code.StartsWith("ELEICAO_", StringComparison.Ordinal) || code.StartsWith("CHAVE_ELEICAO_", StringComparison.Ordinal))
            return Voting;
        return System;
    }
}

public enum IntegrityState
{
    Unknown,
    Ok,
    Broken,
}

/// <summary>Opção do filtro por tipo de ação (chip).</summary>
public sealed class CategoryOption : ObservableObject
{
    private readonly Action<CategoryOption> _onSelected;
    private bool _isSelected;

    public CategoryOption(string name, bool selected, Action<CategoryOption> onSelected)
    {
        Name = name;
        _isSelected = selected;
        _onSelected = onSelected;
    }

    public string Name { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value) && value)
                _onSelected(this);
        }
    }
}

public sealed class LogPageViewModel : ScreenViewModel
{
    private const int PageSize = 100;

    private readonly AppState _state;
    private List<LogEntry> _entries = new();
    private string _searchText = "";
    private string _category = LogLabels.All;
    private int _limit = PageSize;
    private int _matchCount;
    private long? _firstBadSeq;
    private IntegrityState _integrity = IntegrityState.Unknown;
    private string _integrityTitle = "";
    private string _integrityText = "";

    public LogPageViewModel(AppState state)
    {
        _state = state;
        Rows = new ObservableCollection<LogRow>();
        Categories = new ObservableCollection<CategoryOption>(
            LogLabels.Categories.Select(c => new CategoryOption(c, c == LogLabels.All, OnCategorySelected)));
        Reload();
    }

    public ObservableCollection<LogRow> Rows { get; }
    public ObservableCollection<CategoryOption> Categories { get; }

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value ?? "")) ResetAndFilter(); }
    }

    public IntegrityState Integrity
    {
        get => _integrity;
        private set
        {
            if (Set(ref _integrity, value))
            {
                Raise(nameof(IsOk)); Raise(nameof(IsBroken)); Raise(nameof(IsUnknown));
            }
        }
    }

    public bool IsOk => _integrity == IntegrityState.Ok;
    public bool IsBroken => _integrity == IntegrityState.Broken;
    public bool IsUnknown => _integrity == IntegrityState.Unknown;
    public string IntegrityTitle { get => _integrityTitle; private set => Set(ref _integrityTitle, value); }
    public string IntegrityText { get => _integrityText; private set => Set(ref _integrityText, value); }

    /// <summary>Hash do último registro, para anotar na ata.</summary>
    public string HeadHash => _entries.Count == 0 ? "" : Convert.ToHexString(_entries[^1].Hash);

    public string CountText => _entries.Count == 1 ? "1 registro" : $"{_entries.Count} registros";
    public string ResultText => _matchCount == _entries.Count && string.IsNullOrWhiteSpace(_searchText) && _category == LogLabels.All
        ? $"{CountText}, do mais recente ao mais antigo."
        : $"{_matchCount} de {CountText} encontrados.";
    public bool IsEmpty => Rows.Count == 0;
    public string EmptyText => "Nenhum registro encontrado para esse filtro.";
    public bool CanLoadMore => Rows.Count < _matchCount;

    public void LoadMore()
    {
        _limit += PageSize;
        ApplyFilter();
    }

    private void OnCategorySelected(CategoryOption option)
    {
        _category = option.Name;
        ResetAndFilter();
    }

    private void Reload()
    {
        try
        {
            _entries = _state.Audit.List(_state.Session!).ToList();
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
            return;
        }

        Raise(nameof(HeadHash)); Raise(nameof(CountText));
        if (_integrity == IntegrityState.Unknown)
        {
            IntegrityTitle = "Ainda não verificada";
            IntegrityText = "Clique em \"Verificar agora\" para conferir a cadeia de hashes de todo o registro.";
        }

        ApplyFilter();
    }

    private void ResetAndFilter()
    {
        _limit = PageSize;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Rows.Clear();
        _matchCount = 0;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            LogEntry entry = _entries[i];
            var row = new LogRow(entry, _firstBadSeq == entry.Seq);
            if (_category != LogLabels.All && row.Category != _category)
                continue;
            if (!string.IsNullOrWhiteSpace(_searchText)
                && !(TextMatch.Contains(row.User, _searchText) || TextMatch.Contains(row.Label, _searchText)
                     || TextMatch.Contains(row.Code, _searchText) || TextMatch.Contains(row.Details, _searchText)
                     || TextMatch.Contains(row.TimeText, _searchText)))
                continue;

            _matchCount++;
            if (Rows.Count < _limit)
                Rows.Add(row);
        }

        Raise(nameof(IsEmpty)); Raise(nameof(CanLoadMore)); Raise(nameof(ResultText));
    }

    public async Task VerifyAsync()
    {
        Error = null;
        Info = null;
        IsBusy = true;
        try
        {
            var session = _state.Session!;
            var audit = _state.Audit;
            LogVerification result = await Task.Run(() => audit.Verify(session));

            _firstBadSeq = result.Ok ? null : result.FirstBadSeq;
            if (result.Ok)
            {
                Integrity = IntegrityState.Ok;
                IntegrityTitle = "Cadeia íntegra";
                IntegrityText = $"{result.Count} registro(s) conferidos. Nenhum foi alterado ou removido do meio da cadeia.";
            }
            else
            {
                Integrity = IntegrityState.Broken;
                IntegrityTitle = "Cadeia quebrada";
                IntegrityText = $"Problema no registro {result.FirstBadSeq}: {result.Reason} " +
                                "O sistema continua funcionando; a Comissão deve avaliar o que fazer.";
            }

            Reload();
            if (result.Ok)
                Succeed("Cadeia do registro verificada: íntegra.");
            else
                Warn($"Cadeia do registro quebrada no registro {result.FirstBadSeq}.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Salva TODO o registro (sem filtros) em CSV, com o hash de cada linha.</summary>
    public void ExportCsv(string path)
    {
        try
        {
            IReadOnlyList<LogEntry> all = _state.Audit.List(_state.Session!);
            var text = new StringBuilder();
            text.AppendLine("seq;data_hora_utc;usuario;acao;detalhes;hash");
            foreach (LogEntry e in all)
            {
                text.AppendLine($"{e.Seq};{Cell(e.DataHora)};{Cell(e.Usuario)};{Cell(e.Acao)};{Cell(e.Detalhes)};{Convert.ToHexString(e.Hash)}");
            }

            File.WriteAllText(path, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Succeed("Registro salvo em arquivo.");
            Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail("Não foi possível salvar o arquivo: " + ex.Message);
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    private static string Cell(string? value)
    {
        string text = (value ?? "").Replace("\r", " ").Replace("\n", " ");
        if (text.Length > 0 && "=+-@\t".Contains(text[0]))
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
