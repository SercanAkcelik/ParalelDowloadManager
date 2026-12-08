namespace BoltFetch.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    internal static bool IsActionSupported(SuggestedAction action) => action != SuggestedAction.None;
}
