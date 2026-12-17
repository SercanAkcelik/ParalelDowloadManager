using Pdm.Desktop.ViewModels;

namespace Pdm.Desktop.Services;

public interface IChangeUrlDialogService : IDialogService
{
    bool ShowChangeUrl(ChangeUrlViewModel viewModel);
}
