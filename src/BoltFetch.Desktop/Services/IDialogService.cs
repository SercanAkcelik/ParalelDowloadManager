using BoltFetch.Queue;

namespace BoltFetch.Desktop.Services;

/// <summary>ViewModel'lerin pencere/iletişim kutusu isteklerini görünüm katmanına bıraktığı soyutlama.</summary>
public interface IDialogService
{
    /// <summary>"URL ekle" penceresini açar; iptalde null.</summary>
    IReadOnlyList<AddDownloadRequest>? ShowAddUrl();

    bool Confirm(string title, string message);

    void ShowMessage(string title, string message);

    /// <summary>Klasör seçici; iptalde null.</summary>
    string? PickFolder(string? initial);
}
