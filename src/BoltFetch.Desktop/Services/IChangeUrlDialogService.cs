using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop.Services;

public interface IChangeUrlDialogService : IDialogService
{
    bool ShowChangeUrl(ChangeUrlViewModel viewModel);
}
