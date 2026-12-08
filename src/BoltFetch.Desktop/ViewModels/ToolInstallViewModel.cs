using BoltFetch.Media.Tools;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>Araç (ffmpeg) kurulumu ilerleme penceresi: indirme ilerlemesi ve iptal. İlerleme herhangi bir iş parçacığından gelebilir.</summary>
public sealed partial class ToolInstallViewModel(string toolName) : ObservableObject, IProgress<ToolInstallProgress>, IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();

    public string Title { get; } = $"{toolName} kuruluyor";

    public CancellationToken Token => _cancellation.Token;

    public bool IsFinished { get; private set; }

    /// <summary>Kurulum bitti (başarılı, iptal ya da hata): pencere kapanmalı.</summary>
    public event Action? CloseRequested;

    [ObservableProperty]
    private string _statusText = "İndiriliyor…";

    [ObservableProperty]
    private double _percent;

    [ObservableProperty]
    private bool _isIndeterminate = true;

    public void Report(ToolInstallProgress value)
    {
        if (value.TotalBytes is > 0 and var total)
        {
            IsIndeterminate = false;
            Percent = Math.Clamp(value.BytesDownloaded * 100.0 / total, 0, 100);
            StatusText = $"İndiriliyor… {Services.Formatting.Bytes(value.BytesDownloaded)} / {Services.Formatting.Bytes(total)}";
        }
        else
        {
            StatusText = $"İndiriliyor… {Services.Formatting.Bytes(value.BytesDownloaded)}";
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        StatusText = "İptal ediliyor…";
        try
        {
            _cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // kurulum bu arada bitti
        }
    }

    /// <summary>Kurulum görevi bitince çağrılır (iş parçacığından bağımsız).</summary>
    public void Finish()
    {
        IsFinished = true;
        CloseRequested?.Invoke();
    }

    public void Dispose() => _cancellation.Dispose();
}
