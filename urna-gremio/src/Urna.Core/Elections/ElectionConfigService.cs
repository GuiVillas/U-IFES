using Urna.Core.Protocol;
using Urna.Core.Security;
using Urna.Core.Slates;
using Urna.Core.Storage;
using Urna.Core.Users;

namespace Urna.Core.Elections;

/// <summary>Monta a configuração que vai para a urna (chapas, fotos, dígitos e chave pública). Só master.</summary>
public sealed class ElectionConfigService
{
    private readonly ElectionVault _vault;
    private readonly UserService _users;
    private readonly ElectionSettingsService _settings;
    private readonly SlateService _slates;
    private readonly ElectionKeyService _keys;

    public ElectionConfigService(
        ElectionVault vault, UserService users, ElectionSettingsService settings, SlateService slates,
        ElectionKeyService keys)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _slates = slates ?? throw new ArgumentNullException(nameof(slates));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
    }

    /// <summary>Lança <see cref="InvalidOperationException"/> (mensagem em português) se faltar chave ou chapa.</summary>
    public ElectionConfig Build(Session session)
    {
        lock (_vault.SyncRoot)
        {
            _users.Authorize(session, Permission.ConfigureElection);

            byte[]? publicKey = _keys.ReadPublicKey();
            if (publicKey is null)
                throw new InvalidOperationException("Gere a chave da eleição antes de enviar a configuração à urna.");

            IReadOnlyList<SlateInfo> slates = _slates.List(session);
            if (slates.Count == 0)
                throw new InvalidOperationException("Cadastre ao menos uma chapa antes de enviar a configuração à urna.");

            ElectionSettings settings = _settings.Get();
            var list = new List<ConfigSlate>();
            foreach (SlateInfo slate in slates)
            {
                byte[] photo = slate.HasPhoto ? _slates.GetPhoto(session, slate.Id) ?? Array.Empty<byte>() : Array.Empty<byte>();
                list.Add(new ConfigSlate(
                    slate.Number, slate.Name, slate.Slogan ?? string.Empty, photo,
                    slate.Members.Select(m => new ConfigMember(m.Name, m.Title ?? string.Empty)).ToList()));
            }

            return new ElectionConfig(settings.Name, settings.BallotDigits, publicKey, list);
        }
    }
}
