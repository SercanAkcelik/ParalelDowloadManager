using BoltFetch.Desktop.ViewModels;
using BoltFetch.Queue;

namespace BoltFetch.Tests;

/// <summary>Faz 26b: tamamlanma penceresi modal diyalog açıkken kullanılabilir kalır; kapatma/sayfalama.</summary>
public sealed class Phase26bTests
{
    private static DownloadItem Item(string name) => new()
    {
        Id = Guid.NewGuid(),
        Url = new Uri("https://example.com/" + name),
        TargetFolder = @"C:\Downloads",
        FinalPath = @"C:\Downloads\" + name,
        TotalBytes = 1024,
        State = DownloadState.Completed,
        AddedAt = DateTimeOffset.UtcNow,
    };

    private static CompletionViewModel Vm() => new(_ => true, _ => { }, _ => { }, _ => { });

    [Theory]
    [InlineData(0x000A, 0, true)]   // WM_ENABLE, devre dışı
    [InlineData(0x000A, 1, false)]  // WM_ENABLE, etkin
    [InlineData(0x0001, 0, false)]  // başka ileti
    [InlineData(0x0200, 0, false)]
    public void Guard_reenables_only_on_wm_enable_false(int msg, int wParam, bool expected) =>
        Assert.Equal(expected, CompletionWindowGuard.ShouldReenable(msg, wParam));

    [Fact]
    public void Close_command_raises_CloseRequested_once_per_call()
    {
        var vm = Vm();
        var count = 0;
        vm.CloseRequested += () => count++;
        vm.CloseCommand.Execute(null);
        Assert.Equal(1, count);
    }

    [Fact]
    public void Close_without_subscriber_does_not_throw() => Vm().CloseCommand.Execute(null);

    [Fact]
    public void Pager_moves_between_entries_and_clamps()
    {
        var vm = Vm();
        Assert.True(vm.Add(Item("a.bin")));
        Assert.True(vm.Add(Item("b.bin")));
        Assert.Equal("1/2", vm.CounterText);
        Assert.False(vm.PreviousCommand.CanExecute(null));
        vm.NextCommand.Execute(null);
        Assert.Equal("2/2", vm.CounterText);
        Assert.Equal("b.bin", vm.Current!.Name);
        Assert.False(vm.NextCommand.CanExecute(null));
        vm.PreviousCommand.Execute(null);
        Assert.Equal("a.bin", vm.Current!.Name);
    }
}
