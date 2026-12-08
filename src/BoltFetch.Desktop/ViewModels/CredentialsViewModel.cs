using BoltFetch.Queue;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

public sealed partial class CredentialsViewModel : ObservableObject
{
    private readonly CredentialSummary _original;
    private readonly Func<CredentialUpdate, bool> _update;
    private readonly string _originalHeaders;

    public CredentialsViewModel(string fileName, CredentialSummary original, Func<CredentialUpdate, bool> update)
    {
        FileName = fileName;
        _original = original;
        _update = update;
        _basicUser = original.BasicUser ?? string.Empty;
        _originalHeaders = string.Join(Environment.NewLine, original.OtherHeaders.Select(h => $"{h.Key}: {h.Value}"));
        _otherHeaders = _originalHeaders;
    }

    public string FileName { get; }
    public string PasswordHint => _original.BasicUser is not null
        ? "Parola kayıtlı. Değiştirmek için yeni parolayı yazın."
        : _original.HasAuthorization ? "Authorization başlığı kayıtlı." : "Parola kayıtlı değil.";
    public string CookieHint => _original.HasCookie ? "Cookie kayıtlı." : "Cookie kayıtlı değil.";

    public event Action? Saved;

    [ObservableProperty]
    private string _basicUser;

    [ObservableProperty]
    private string _basicPassword = string.Empty;

    [ObservableProperty]
    private bool _clearAuthorization;

    [ObservableProperty]
    private string _cookie = string.Empty;

    [ObservableProperty]
    private bool _clearCookie;

    [ObservableProperty]
    private string _otherHeaders;

    [ObservableProperty]
    private bool _resumeImmediately = true;

    [ObservableProperty]
    private string? _error;

    [RelayCommand]
    private void Save()
    {
        List<KeyValuePair<string, string>>? headers = null;
        if (OtherHeaders != _originalHeaders && !HeaderInput.TryParse(OtherHeaders, out headers, out var error))
        {
            Error = error;
            return;
        }

        try
        {
            var changeBasic = !ClearAuthorization
                && (BasicUser != (_original.BasicUser ?? string.Empty) || BasicPassword.Length > 0);
            if (changeBasic && BasicUser.Length == 0)
            {
                throw new ArgumentException("Kullanıcı adı girin veya Authorization başlığını temizleyin.");
            }

            if (!_update(new CredentialUpdate
            {
                BasicUser = changeBasic ? BasicUser : null,
                BasicPassword = changeBasic && (BasicPassword.Length > 0 || _original.BasicUser is null) ? BasicPassword : null,
                ClearAuthorization = ClearAuthorization,
                Cookie = ClearCookie ? string.Empty : Cookie.Length == 0 ? null : Cookie,
                OtherHeaders = headers,
            }))
            {
                Error = "İndirme çalışıyor, adresi değiştiriliyor veya öğe artık listede yok.";
                return;
            }
        }
        catch (ArgumentException ex)
        {
            Error = ex.Message;
            return;
        }

        Error = null;
        Saved?.Invoke();
    }
}
