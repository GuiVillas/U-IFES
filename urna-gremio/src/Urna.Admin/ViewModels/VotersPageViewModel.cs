using System.Collections.ObjectModel;
using System.Text;
using Urna.Admin.Infrastructure;
using Urna.Core.Elections;
using Urna.Core.Voters;

namespace Urna.Admin.ViewModels;

/// <summary>Uma linha da lista de eleitores.</summary>
public sealed class VoterItem
{
    public VoterItem(VoterInfo info, bool canEdit)
    {
        Info = info;
        CanEdit = canEdit;
    }

    public VoterInfo Info { get; }
    public long Id => Info.Id;
    public string Registration => Info.Registration;
    public VoterStatus Status => Info.Status;
    public bool CanEdit { get; }
    public string DisplayName => string.IsNullOrWhiteSpace(Info.Name) ? "(sem nome)" : Info.Name!;
    public string DetailText
    {
        get
        {
            string turma = string.IsNullOrWhiteSpace(Info.Turma) ? "sem turma" : $"turma {Info.Turma}";
            return $"{turma}  ·  {OriginText}";
        }
    }

    public string OriginText => Info.Origin switch
    {
        VoterOrigin.Imported => "importado",
        VoterOrigin.Manual => "cadastro manual",
        VoterOrigin.OnSite => "incluído na hora",
        _ => Info.Origin.ToString(),
    };

    public string StatusText => Info.Status switch
    {
        VoterStatus.Eligible => "Apto",
        VoterStatus.Released => "Liberado",
        VoterStatus.Voted => "Votou",
        VoterStatus.Ineligible => "Inapto",
        _ => Info.Status.ToString(),
    };

    public bool CanToggle => CanEdit && Info.Status is VoterStatus.Eligible or VoterStatus.Ineligible;
    public string ToggleText => Info.Status == VoterStatus.Ineligible ? "Marcar apto" : "Marcar inapto";
}

/// <summary>Uma linha da tabela de problemas da importação.</summary>
public sealed class ProblemRow
{
    public ProblemRow(ImportProblem problem)
    {
        Problem = problem;
    }

    public ImportProblem Problem { get; }
    public int Line => Problem.Line;
    public string Registration => string.IsNullOrWhiteSpace(Problem.Registration) ? "—" : Problem.Registration!;
    public string Message => Problem.Message;
    public string KindText => Problem.Kind switch
    {
        ImportProblemKind.Invalid => "Erro",
        ImportProblemKind.DuplicateInFile => "Repetida no arquivo",
        ImportProblemKind.AlreadyRegistered => "Já cadastrada",
        _ => Problem.Kind.ToString(),
    };
}

public sealed class VotersPageViewModel : ScreenViewModel
{
    private const int PageSize = 100;
    private const int MaxProblemsShown = 200;
    private string _problemSearch = "";
    private int _problemMatches;

    private readonly AppState _state;

    private bool _isEditable;
    private string _searchText = "";
    private int _limit = PageSize;
    private VoterCounts _counts = new(0, 0, 0, 0, 0, 0);

    private bool _isEditing;
    private bool _isOnSiteMode;
    private bool _canAddOnSite;
    private long? _editingId;
    private string _registration = "";
    private string _name = "";
    private string _turma = "";
    private string _justification = "";

    private ImportPreview? _preview;

    public VotersPageViewModel(AppState state)
    {
        _state = state;
        Items = new ObservableCollection<VoterItem>();
        Problems = new ObservableCollection<ProblemRow>();
        Refresh();
    }

    public ObservableCollection<VoterItem> Items { get; }
    public ObservableCollection<ProblemRow> Problems { get; }

    public bool IsEditable { get => _isEditable; private set { if (Set(ref _isEditable, value)) Raise(nameof(IsLocked)); } }
    public bool IsLocked => !_isEditable;
    public bool CanAddOnSite { get => _canAddOnSite; private set => Set(ref _canAddOnSite, value); }
    public bool IsOnSiteMode { get => _isOnSiteMode; private set => Set(ref _isOnSiteMode, value); }

    // ---- resumo ----
    public int TotalCount => _counts.Total;
    public int EligibleCount => _counts.Eligible;
    public int IneligibleCount => _counts.Ineligible;
    public int OnSiteCount => _counts.OnSite;
    public int ReleasedCount => _counts.Released;
    public int VotedCount => _counts.Voted;

    // ---- busca ----
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                _limit = PageSize;
                Refresh();
            }
        }
    }

    public bool IsEmpty => Items.Count == 0;
    public bool HasFilter => !string.IsNullOrWhiteSpace(_searchText);
    public bool CanLoadMore => Items.Count >= _limit && _limit < VoterService.MaxSearchLimit;
    public string ResultText => Items.Count >= _limit
        ? $"Mostrando {Items.Count} resultados; pode haver mais. Refine a busca ou clique em \"Mostrar mais\"."
        : $"{Items.Count} resultado(s).";
    public string EmptyText => HasFilter ? "Nenhum eleitor encontrado para essa busca." : "Nenhum eleitor cadastrado ainda. Use \"Importar CSV…\" ou \"Novo eleitor\".";

    // ---- formulário ----
    public bool IsEditing { get => _isEditing; private set { if (Set(ref _isEditing, value)) Raise(nameof(IsListVisible)); } }
    public bool IsNewVoter => _editingId is null;
    public string FormTitle => _isOnSiteMode ? "Incluir eleitor na hora" : (_editingId is null ? "Novo eleitor" : "Editar eleitor");
    public string Registration { get => _registration; set => Set(ref _registration, value); }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Turma { get => _turma; set => Set(ref _turma, value); }
    public string Justification { get => _justification; set => Set(ref _justification, value); }

    // ---- importação ----
    public bool HasImport => _preview is not null;
    public bool IsListVisible => !_isEditing && _preview is null;
    public bool CanImport => _preview is { ValidCount: > 0 };
    public bool HasErrors => _preview is { HasErrors: true };
    public bool HasProblems => _preview is { Problems.Count: > 0 };
    public bool HasMoreProblems => _problemMatches > MaxProblemsShown;
    public bool NoProblemMatch => HasProblems && Problems.Count == 0;
    public string ProblemSearch
    {
        get => _problemSearch;
        set
        {
            if (Set(ref _problemSearch, value ?? ""))
                ApplyProblemFilter();
        }
    }
    public string ImportSummary => _preview is null
        ? ""
        : $"{_preview.TotalRows} linha(s) lidas  ·  {_preview.ValidCount} válidas  ·  {_preview.ErrorCount} com erro  ·  {_preview.AlreadyRegisteredCount} já cadastradas (ignoradas)";
    public string ImportButtonText => _preview is null
        ? ""
        : _preview.HasErrors
            ? $"Importar só as válidas ({_preview.ValidCount})"
            : $"Importar {_preview.ValidCount} eleitor(es)";
    public string ProblemsNote => _preview is null
        ? ""
        : $"Mostrando {Problems.Count} de {_problemMatches} problemas. Use \"Salvar problemas em arquivo\" para ver todos.";
    public string ImportNothingText => _preview is { ValidCount: 0 }
        ? (_preview.AlreadyRegisteredCount > 0 && !_preview.HasErrors
            ? "Todas as matrículas do arquivo já estão cadastradas. Nada a importar."
            : "Nenhuma linha válida para importar.")
        : "";
    public bool HasImportNothing => _preview is { ValidCount: 0 };

    // ------------------------------------------------------------------------------------------

    public void Refresh()
    {
        var session = _state.Session!;
        ElectionSettings settings = _state.Settings.Get();
        IsEditable = settings.State == ElectionState.Preparation;
        CanAddOnSite = settings.State == ElectionState.Open && settings.AllowOnSiteAdd &&
                       session.Can(Urna.Core.Security.Permission.AddVoterOnSite);
        _counts = _state.Voters.GetCounts(session);

        Items.Clear();
        foreach (VoterInfo info in _state.Voters.Search(session, _searchText, _limit))
            Items.Add(new VoterItem(info, IsEditable));

        Raise(nameof(TotalCount)); Raise(nameof(EligibleCount)); Raise(nameof(IneligibleCount));
        Raise(nameof(OnSiteCount)); Raise(nameof(ReleasedCount)); Raise(nameof(VotedCount));
        Raise(nameof(IsEmpty)); Raise(nameof(HasFilter)); Raise(nameof(CanLoadMore));
        Raise(nameof(ResultText)); Raise(nameof(EmptyText));
    }

    public void LoadMore()
    {
        _limit = Math.Min(_limit + PageSize, VoterService.MaxSearchLimit);
        Refresh();
    }

    // ---- cadastro manual ----

    public void BeginNew()
    {
        Error = null;
        Info = null;
        _editingId = null;
        IsOnSiteMode = false;
        Registration = "";
        Name = "";
        Turma = "";
        Justification = "";
        Raise(nameof(IsNewVoter));
        Raise(nameof(FormTitle));
        IsEditing = true;
    }

    public void BeginOnSite()
    {
        Error = null;
        Info = null;
        _editingId = null;
        IsOnSiteMode = true;
        Registration = "";
        Name = "";
        Turma = "";
        Justification = "";
        Raise(nameof(IsNewVoter));
        Raise(nameof(FormTitle));
        IsEditing = true;
    }

    public void BeginEdit(VoterItem item)
    {
        Error = null;
        Info = null;
        _editingId = item.Id;
        IsOnSiteMode = false;
        Registration = item.Registration;
        Name = item.Info.Name ?? "";
        Turma = item.Info.Turma ?? "";
        Justification = "";
        Raise(nameof(IsNewVoter));
        Raise(nameof(FormTitle));
        IsEditing = true;
    }

    public void CancelForm() => IsEditing = false;

    public void Save()
    {
        Error = null;
        Info = null;
        try
        {
            var session = _state.Session!;
            string? name = string.IsNullOrWhiteSpace(Name) ? null : Name;
            string? turma = string.IsNullOrWhiteSpace(Turma) ? null : Turma;
            string? justification = string.IsNullOrWhiteSpace(Justification) ? null : Justification;

            VoterInfo saved = _isOnSiteMode
                ? _state.Voters.AddOnSite(session, Registration, name, turma, justification)
                : (_editingId is null
                    ? _state.Voters.Create(session, Registration, name, turma)
                    : _state.Voters.Update(session, _editingId.Value, name, turma));

            IsEditing = false;
            Refresh();
            Succeed(_isOnSiteMode
                ? $"Eleitor {saved.Registration} incluído na hora. O mesário já pode aprová-lo na mesa."
                : $"Eleitor {saved.Registration} salvo.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Warn(Friendly(ex));
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    public void ToggleEligible(VoterItem item)
    {
        Error = null;
        Info = null;
        try
        {
            bool makeEligible = item.Status == VoterStatus.Ineligible;
            _state.Voters.SetEligible(_state.Session!, item.Id, makeEligible);
            Refresh();
            Succeed(makeEligible
                ? $"Eleitor {item.Registration} marcado como apto."
                : $"Eleitor {item.Registration} marcado como inapto.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    public void Delete(VoterItem item)
    {
        Error = null;
        Info = null;
        try
        {
            _state.Voters.Delete(_state.Session!, item.Id);
            Refresh();
            Succeed($"Eleitor {item.Registration} removido.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    // ---- importação de CSV ----

    public void BeginImport(string path)
    {
        Error = null;
        Info = null;
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            ImportPreview preview = _state.Voters.PreviewImport(_state.Session!, bytes);
            ShowPreview(preview);
        }
        catch (InvalidDataException ex)
        {
            Warn(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail("Não foi possível ler o arquivo: " + ex.Message);
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    private void ShowPreview(ImportPreview preview)
    {
        _preview = preview;
        _problemSearch = "";
        Raise(nameof(ProblemSearch));
        ApplyProblemFilter();
    }

    private void ApplyProblemFilter()
    {
        Problems.Clear();
        _problemMatches = 0;
        if (_preview is not null)
        {
            foreach (ImportProblem p in _preview.Problems)
            {
                var row = new ProblemRow(p);
                bool match = string.IsNullOrWhiteSpace(_problemSearch)
                    || TextMatch.Contains(row.Registration, _problemSearch)
                    || TextMatch.Contains(row.Message, _problemSearch)
                    || TextMatch.Contains(row.KindText, _problemSearch)
                    || row.Line.ToString().Contains(_problemSearch.Trim());
                if (!match) continue;
                _problemMatches++;
                if (Problems.Count < MaxProblemsShown)
                    Problems.Add(row);
            }
        }

        RaiseImportState();
    }

    private void RaiseImportState()
    {
        Raise(nameof(HasImport)); Raise(nameof(IsListVisible)); Raise(nameof(CanImport));
        Raise(nameof(HasErrors)); Raise(nameof(HasProblems)); Raise(nameof(HasMoreProblems)); Raise(nameof(NoProblemMatch));
        Raise(nameof(ImportSummary)); Raise(nameof(ImportButtonText)); Raise(nameof(ProblemsNote));
        Raise(nameof(ImportNothingText)); Raise(nameof(HasImportNothing));
    }

    public void CancelImport()
    {
        _preview = null;
        _problemSearch = "";
        Raise(nameof(ProblemSearch));
        ApplyProblemFilter();
    }

    public void ConfirmImport()
    {
        if (_preview is null)
            return;

        Error = null;
        Info = null;
        try
        {
            ImportResult result = _state.Voters.CommitImport(_state.Session!, _preview);
            CancelImport();
            Refresh();
            Succeed($"{result.Imported} importado(s), {result.SkippedAlreadyRegistered} já cadastrado(s), " +
                    $"{result.NotImportedBecauseOfErrors} com erro (não importado(s)).");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    /// <summary>Salva todos os problemas (não só os exibidos) num CSV para corrigir a planilha.</summary>
    public void ExportProblems(string path)
    {
        if (_preview is null)
            return;

        try
        {
            var text = new StringBuilder();
            text.AppendLine("linha;matricula;tipo;motivo");
            foreach (ImportProblem p in _preview.Problems)
            {
                var row = new ProblemRow(p);
                text.AppendLine($"{p.Line};{Cell(p.Registration)};{Cell(row.KindText)};{Cell(p.Message)}");
            }

            File.WriteAllText(path, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Succeed("Problemas salvos em arquivo.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail("Não foi possível salvar o arquivo: " + ex.Message);
        }
    }

    /// <summary>Célula de CSV segura: sem quebra de linha, com aspas, e sem virar fórmula ao abrir no Excel.</summary>
    private static string Cell(string? value)
    {
        string text = (value ?? "").Replace("\r", " ").Replace("\n", " ");
        if (text.Length > 0 && "=+-@\t".Contains(text[0]))
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
