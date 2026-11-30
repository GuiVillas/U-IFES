using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Media;
using Urna.Admin.Infrastructure;
using Urna.Core.Elections;
using Urna.Core.Slates;

namespace Urna.Admin.ViewModels;

/// <summary>Linha editável de integrante no formulário.</summary>
public sealed class MemberRow : ObservableObject
{
    private string _name;
    private string _title;

    public MemberRow(string name = "", string title = "")
    {
        _name = name;
        _title = title;
    }

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Title { get => _title; set => Set(ref _title, value); }
}

/// <summary>Cartão de uma chapa na lista.</summary>
public sealed class SlateItem
{
    public SlateItem(SlateInfo info, ImageSource? photo, bool canEdit)
    {
        Info = info;
        Photo = photo;
        CanEdit = canEdit;
    }

    public SlateInfo Info { get; }
    public long Id => Info.Id;
    public string Number => Info.Number;
    public string Name => Info.Name;
    public string? Slogan => Info.Slogan;
    public bool HasSlogan => !string.IsNullOrWhiteSpace(Info.Slogan);
    public ImageSource? Photo { get; }
    public bool HasPhoto => Photo is not null;
    public bool NoPhoto => Photo is null;
    public bool CanEdit { get; }
    public bool HasFiscal => !string.IsNullOrWhiteSpace(Info.Fiscal);
    public string FiscalText => $"Mesário: {Info.Fiscal}";
    public bool Matches(string search) =>
        TextMatch.Contains(Info.Number, search) || TextMatch.Contains(Info.Name, search)
        || TextMatch.Contains(Info.Slogan, search) || TextMatch.Contains(Info.Fiscal, search)
        || Info.Members.Any(m => TextMatch.Contains(m.Name, search) || TextMatch.Contains(m.Title, search));
    public string MembersText => Info.Members.Count == 1 ? "1 integrante" : $"{Info.Members.Count} integrantes";
}

/// <summary>Dados da simulação da tela de confirmação da urna.</summary>
public sealed class BallotPreview
{
    public BallotPreview(string number, string name, string? slogan, ImageSource? photo,
        IReadOnlyList<string> memberLines, bool allowBlank)
    {
        DigitSlots = number.Length == 0 ? new[] { "?" } : number.Select(c => c.ToString()).ToArray();
        Name = string.IsNullOrWhiteSpace(name) ? "(sem nome)" : name;
        Slogan = slogan;
        Photo = photo;
        MemberLines = memberLines;
        AllowBlank = allowBlank;
    }

    public IReadOnlyList<string> DigitSlots { get; }
    public string Name { get; }
    public string? Slogan { get; }
    public bool HasSlogan => !string.IsNullOrWhiteSpace(Slogan);
    public ImageSource? Photo { get; }
    public bool HasPhoto => Photo is not null;
    public bool NoPhoto => Photo is null;
    public IReadOnlyList<string> MemberLines { get; }
    public bool HasMembers => MemberLines.Count > 0;
    public bool AllowBlank { get; }
}

public sealed class SlatesPageViewModel : ScreenViewModel
{
    private readonly AppState _state;

    private bool _isEditable;
    private int _ballotDigits;
    private bool _allowBlank;

    private bool _isEditing;
    private long? _editingId;
    private string _number = "";
    private string _name = "";
    private string _slogan = "";
    private string _fiscal = "";
    private ImageSource? _formPhoto;
    private byte[]? _photoBytes;
    private bool _photoChanged;

    private BallotPreview? _preview;

    public SlatesPageViewModel(AppState state)
    {
        _state = state;
        Items = new ObservableCollection<SlateItem>();
        Members = new ObservableCollection<MemberRow>();
        Members.CollectionChanged += (_, _) => { Raise(nameof(MemberCounter)); Raise(nameof(CanAddMember)); };
        Refresh();
    }

    private readonly List<SlateItem> _all = new();
    private string _searchText = "";
    public ObservableCollection<SlateItem> Items { get; }
    public ObservableCollection<MemberRow> Members { get; }

    public bool IsEditable { get => _isEditable; private set { if (Set(ref _isEditable, value)) Raise(nameof(IsLocked)); } }
    public bool IsLocked => !_isEditable;
    public bool IsEmpty => Items.Count == 0;
    public bool HasAny => _all.Count > 0;
    public string EmptyText => HasAny
        ? "Nenhuma chapa encontrada para essa busca."
        : "Nenhuma chapa cadastrada ainda. Clique em \"Nova chapa\" para começar.";
    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value ?? "")) ApplyFilter(); }
    }

    private void ApplyFilter()
    {
        Items.Clear();
        foreach (SlateItem item in _all)
            if (string.IsNullOrWhiteSpace(_searchText) || item.Matches(_searchText))
                Items.Add(item);

        Raise(nameof(IsEmpty)); Raise(nameof(HasAny)); Raise(nameof(EmptyText));
    }
    public string HintText => $"Número da chapa: {_ballotDigits} dígito(s) · Voto em branco: sempre permitido";
    /// <summary>Tamanho máximo do arquivo escolhido (a foto é recortada e reduzida antes de ser guardada).</summary>
    public const int MaxSourceBytes = 20 * 1024 * 1024;

    public string PhotoLabel => $"Foto quadrada (PNG ou JPEG, até {MaxSourceBytes / (1024 * 1024)} MB)";
    public string NumberHint =>
        $"Exatamente {_ballotDigits} dígito(s), por exemplo {new string('0', _ballotDigits - 1)}1. Não pode ser só zeros.";

    // ---- formulário ----
    public bool IsEditing { get => _isEditing; private set { if (Set(ref _isEditing, value)) Raise(nameof(IsListVisible)); } }
    public bool IsListVisible => !_isEditing;
    public string FormTitle => _editingId is null ? "Nova chapa" : "Editar chapa";
    public string Number { get => _number; set => Set(ref _number, value); }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Slogan { get => _slogan; set => Set(ref _slogan, value); }
    public string Fiscal { get => _fiscal; set => Set(ref _fiscal, value); }
    public ImageSource? FormPhoto
    {
        get => _formPhoto;
        private set { if (Set(ref _formPhoto, value)) { Raise(nameof(HasFormPhoto)); Raise(nameof(NoFormPhoto)); } }
    }
    public bool HasFormPhoto => _formPhoto is not null;
    public bool NoFormPhoto => _formPhoto is null;
    public string MemberCounter => $"{Members.Count} de {SlateRules.MaxMembers}";
    public bool CanAddMember => Members.Count < SlateRules.MaxMembers;

    // ---- simulação da urna ----
    public BallotPreview? Preview
    {
        get => _preview;
        private set { if (Set(ref _preview, value)) Raise(nameof(HasPreview)); }
    }
    public bool HasPreview => _preview is not null;

    // ------------------------------------------------------------------------------------------

    public void Refresh()
    {
        var session = _state.Session!;
        ElectionSettings settings = _state.Settings.Get();
        IsEditable = settings.State == ElectionState.Preparation;
        _ballotDigits = settings.BallotDigits;
        _allowBlank = settings.AllowBlankVote;
        Raise(nameof(HintText));
        Raise(nameof(NumberHint));

        _all.Clear();
        foreach (SlateInfo info in _state.Slates.List(session))
        {
            ImageSource? photo = info.HasPhoto ? ImageHelper.FromBytes(_state.Slates.GetPhoto(session, info.Id)) : null;
            _all.Add(new SlateItem(info, photo, IsEditable));
        }

        ApplyFilter();
    }

    public void BeginNew()
    {
        Error = null;
        Info = null;
        Preview = null;
        _editingId = null;
        Number = "";
        Name = "";
        Slogan = "";
        Fiscal = "";
        Members.Clear();
        _photoBytes = null;
        _photoChanged = false;
        FormPhoto = null;
        Raise(nameof(FormTitle));
        IsEditing = true;
    }

    public void BeginEdit(SlateItem item)
    {
        Error = null;
        Info = null;
        Preview = null;
        try
        {
            _editingId = item.Id;
            Number = item.Number;
            Name = item.Name;
            Slogan = item.Slogan ?? "";
            Fiscal = item.Info.Fiscal ?? "";
            Members.Clear();
            foreach (SlateMember m in item.Info.Members)
                Members.Add(new MemberRow(m.Name, m.Title ?? ""));

            _photoBytes = item.HasPhoto ? _state.Slates.GetPhoto(_state.Session!, item.Id) : null;
            _photoChanged = false;
            FormPhoto = ImageHelper.FromBytes(_photoBytes);
            Raise(nameof(FormTitle));
            IsEditing = true;
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    public void CancelForm()
    {
        Preview = null;
        IsEditing = false;
    }

    public void AddMember()
    {
        if (!CanAddMember)
        {
            Warn($"Uma chapa pode ter no máximo {SlateRules.MaxMembers} integrantes.");
            return;
        }

        Members.Add(new MemberRow());
    }

    public void RemoveMember(MemberRow row) => Members.Remove(row);

    public void MoveMember(MemberRow row, int delta)
    {
        int from = Members.IndexOf(row);
        int to = from + delta;
        if (from >= 0 && to >= 0 && to < Members.Count)
            Members.Move(from, to);
    }

    /// <summary>Bytes da foto atual do formulário (para reenquadrar).</summary>
    public byte[]? CurrentPhotoBytes => _photoBytes;

    /// <summary>Lê o arquivo escolhido e confere tamanho e formato. Devolve <c>null</c> (com aviso) se não servir.</summary>
    public byte[]? PrepareSource(string path)
    {
        Error = null;
        try
        {
            if (new FileInfo(path).Length > MaxSourceBytes)
            {
                Warn($"A foto pode ter no máximo {MaxSourceBytes / (1024 * 1024)} MB.");
                return null;
            }

            byte[] bytes = File.ReadAllBytes(path);
            if (!SlateRules.HasSupportedImageSignature(bytes))
            {
                Warn("A foto precisa ser um arquivo PNG ou JPEG.");
                return null;
            }

            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail("Não foi possível ler o arquivo: " + ex.Message);
            return null;
        }
    }

    /// <summary>Define a foto já enquadrada (resultado da janela de recorte).</summary>
    public void SetPhoto(byte[] bytes)
    {
        Error = null;
        try
        {
            SlateRules.ValidatePhoto(bytes);
            ImageSource image = ImageHelper.FromBytes(bytes)
                ?? throw new ArgumentException("Não foi possível ler a imagem.");

            _photoBytes = bytes;
            _photoChanged = true;
            FormPhoto = image;
        }
        catch (ArgumentException ex)
        {
            Warn(Friendly(ex));
        }
    }

    public void ReportUnreadablePhoto() => Warn("Não foi possível abrir a imagem. Tente outro arquivo PNG ou JPEG.");

    public void ClearPhoto()
    {
        if (_photoBytes is null && !_photoChanged)
            return;
        _photoBytes = null;
        _photoChanged = true;
        FormPhoto = null;
    }

    private List<SlateMember>? CollectMembers()
    {
        var result = new List<SlateMember>();
        foreach (MemberRow row in Members)
        {
            string name = row.Name.Trim();
            string title = row.Title.Trim();
            if (name.Length == 0 && title.Length == 0)
                continue; // linha vazia é ignorada

            if (name.Length == 0)
            {
                Warn("Informe o nome de todos os integrantes (ou apague a linha).");
                return null;
            }

            result.Add(new SlateMember(name, title.Length == 0 ? null : title));
        }

        return result;
    }

    public void Save()
    {
        Error = null;
        Info = null;

        List<SlateMember>? members = CollectMembers();
        if (members is null)
            return;

        try
        {
            var session = _state.Session!;
            var slates = _state.Slates;
            string? slogan = string.IsNullOrWhiteSpace(Slogan) ? null : Slogan;

            SlateInfo saved;
            if (_editingId is null)
            {
                saved = slates.Create(session, Number, Name, slogan, members, _photoBytes, Fiscal);
            }
            else
            {
                saved = slates.Update(session, _editingId.Value, Number, Name, slogan, members, Fiscal);
                if (_photoChanged)
                    slates.SetPhoto(session, saved.Id, _photoBytes);
            }

            IsEditing = false;
            Preview = null;
            Refresh();
            Succeed($"Chapa {saved.Number} salva.");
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

    public void Delete(SlateItem item, string typedNumber)
    {
        Error = null;
        Info = null;
        if (typedNumber.Trim() != item.Number)
        {
            Warn("O número digitado não confere com o da chapa. Nada foi removido.");
            return;
        }

        try
        {
            _state.Slates.Delete(_state.Session!, item.Id);
            Refresh();
            Succeed($"Chapa {item.Number} removida.");
        }
        catch (Exception ex)
        {
            Fail(Friendly(ex));
        }
    }

    public void ShowPreview(SlateItem item) =>
        Preview = new BallotPreview(item.Number, item.Name, item.Slogan, item.Photo,
            FormatMembers(item.Info.Members.Select(m => (m.Name, m.Title ?? ""))), _allowBlank);

    public void ShowFormPreview() =>
        Preview = new BallotPreview(Number.Trim(), Name.Trim(), string.IsNullOrWhiteSpace(Slogan) ? null : Slogan.Trim(),
            FormPhoto, FormatMembers(Members.Select(m => (m.Name.Trim(), m.Title.Trim()))), _allowBlank);

    public void ClosePreview() => Preview = null;

    private static IReadOnlyList<string> FormatMembers(IEnumerable<(string Name, string Title)> members) =>
        members.Where(m => m.Name.Length > 0)
            .Select(m => m.Title.Length > 0 ? $"{m.Title}: {m.Name}" : m.Name)
            .ToList();
}
