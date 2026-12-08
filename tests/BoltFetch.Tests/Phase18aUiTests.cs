using BoltFetch.Desktop.ViewModels;
using BoltFetch.Ipc;
using BoltFetch.Queue;
using Microsoft.Extensions.Time.Testing;

namespace BoltFetch.Tests;

public sealed class Phase18aUiTests
{
    private static readonly Uri OldUrl = new("https://old.example/archive.zip");
    private static readonly Uri NewUrl = new("https://new.example/archive.zip?signature=abc");

    private static DownloadItem Item() => new()
    {
        Id = Guid.NewGuid(),
        Url = OldUrl,
        TargetFolder = ".",
        State = DownloadState.Paused,
        TotalBytes = 100,
        PersistedBytes = 40,
    };

    [Theory]
    [InlineData(DownloadState.Paused, true)]
    [InlineData(DownloadState.Failed, true)]
    [InlineData(DownloadState.Downloading, false)]
    [InlineData(DownloadState.Completed, false)]
    public void ChangeUrlIsOnlyAvailableForPausedOrFailedItems(DownloadState state, bool available) =>
        Assert.Equal(available, ChangeUrlViewModel.CanChange(Item() with { State = state }));

    [Theory]
    [InlineData(ChangeUrlStatus.ValidatorMismatch, true, true)]
    [InlineData(ChangeUrlStatus.SizeMismatch, false, true)]
    [InlineData(ChangeUrlStatus.NotResumable, false, true)]
    [InlineData(ChangeUrlStatus.ProbeFailed, false, false)]
    [InlineData(ChangeUrlStatus.SameUrl, false, false)]
    [InlineData(ChangeUrlStatus.Conflict, false, false)]
    [InlineData(ChangeUrlStatus.InvalidState, false, false)]
    [InlineData(ChangeUrlStatus.NotFound, false, false)]
    public async Task ResultOffersOnlyApplicableActions(ChangeUrlStatus status, bool force, bool restart)
    {
        var vm = new ChangeUrlViewModel(Item(), "archive.zip",
            (_, _, _, _) => Task.FromResult(new ChangeUrlResult(status, ExistingTotalBytes: 100, ExistingPersistedBytes: 40)));
        vm.NewUrl = NewUrl.AbsoluteUri;

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.False(vm.IsApplied);
        Assert.Equal(force, vm.ForceResumeCommand.CanExecute(null));
        Assert.Equal(restart, vm.RestartDownloadCommand.CanExecute(null));
        Assert.NotNull(vm.Message);
        if (restart)
        {
            Assert.Contains("40 B", vm.Message, StringComparison.Ordinal);
        }

        vm.NewUrl += "&edited=1";
        Assert.False(vm.ForceResumeCommand.CanExecute(null));
        Assert.False(vm.RestartDownloadCommand.CanExecute(null));
        Assert.Null(vm.Message);
    }

    [Theory]
    [InlineData(ChangeUrlMode.ResumeIgnoringValidators, ChangeUrlStatus.Applied)]
    [InlineData(ChangeUrlMode.Restart, ChangeUrlStatus.AppliedRestart)]
    public async Task ExplicitFollowupAppliesSelectedMode(ChangeUrlMode followup, ChangeUrlStatus applied)
    {
        var modes = new List<ChangeUrlMode>();
        var vm = new ChangeUrlViewModel(Item(), "archive.zip", (_, mode, _, _) =>
        {
            modes.Add(mode);
            var status = mode == ChangeUrlMode.ResumeIfCompatible ? ChangeUrlStatus.ValidatorMismatch : applied;
            return Task.FromResult(new ChangeUrlResult(status, ExistingTotalBytes: 100, ExistingPersistedBytes: 40));
        });
        vm.NewUrl = NewUrl.AbsoluteUri;
        await vm.CheckCommand.ExecuteAsync(null);

        var command = followup == ChangeUrlMode.Restart ? vm.RestartDownloadCommand : vm.ForceResumeCommand;
        await command.ExecuteAsync(null);

        Assert.Equal([ChangeUrlMode.ResumeIfCompatible, followup], modes);
        Assert.True(vm.IsApplied);
        Assert.True(vm.ResumeImmediately);
        Assert.False(vm.CheckCommand.CanExecute(null));
        Assert.Contains("40 B", vm.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CredentialsAreUsedOnlyForUneditedCapturedAddress(bool edit)
    {
        ChangeUrlCredentials? passed = null;
        var referer = new Uri("https://site.example/downloads");
        var vm = new ChangeUrlViewModel(Item(), "archive.zip", (_, _, credentials, _) =>
        {
            passed = credentials;
            return Task.FromResult(new ChangeUrlResult(ChangeUrlStatus.Applied));
        });
        vm.SetCapture(NewUrl, new CaptureOptions { Cookie = "session=test", Referer = referer });
        if (edit)
        {
            vm.NewUrl += "&edited=1";
        }

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.Equal(edit ? null : new ChangeUrlCredentials("session=test", referer, NewUrl), passed);
    }

    [Theory]
    [InlineData(null, null, true, true)]
    [InlineData("ARCHIVE.ZIP", 100L, true, true)]
    [InlineData("unrelated.zip", 100L, true, false)]
    [InlineData("archive.zip", 101L, true, false)]
    [InlineData("unrelated.zip", null, false, false)]
    public void WaitingMatchesNameOrSizeAndFallbackRequiresNameAndKnownSize(
        string? fileName, long? size, bool waitingMatch, bool fallbackMatch)
    {
        var capture = new CaptureOptions { FileName = fileName, TotalBytes = size };
        Assert.Equal(waitingMatch, ChangeUrlViewModel.MatchesCapture("archive.zip", 100, NewUrl, capture, requireName: false));
        Assert.Equal(fallbackMatch, ChangeUrlViewModel.MatchesCapture("archive.zip", 100, NewUrl, capture, requireName: true));
    }

    [Fact]
    public async Task WaitingConsumesOnlyOneMatchingRequestAndDoesNotApplyIt()
    {
        var vm = new ChangeUrlViewModel(Item(), "archive.zip", (_, _, _, _) => throw new InvalidOperationException());
        var wait = vm.WaitForCaptureCommand.ExecuteAsync(null);
        var other = new Uri("https://new.example/other.zip");

        Assert.False(vm.TryAcceptCapture(other, new CaptureOptions { TotalBytes = 999 }));
        Assert.True(vm.TryAcceptCapture(other, new CaptureOptions { Refresh = true, TotalBytes = 999 }));
        Assert.False(vm.TryAcceptCapture(NewUrl, null));
        await wait;

        Assert.Equal(other.AbsoluteUri, vm.NewUrl);
        Assert.Contains("999 B", vm.CaptureMessage, StringComparison.Ordinal);
        Assert.False(vm.IsApplied);
    }

    [Fact]
    public async Task WaitingExpiresAndCanBeStoppedOnClose()
    {
        var time = new FakeTimeProvider();
        var vm = new ChangeUrlViewModel(Item(), "archive.zip", (_, _, _, _) => throw new InvalidOperationException(), time);
        var wait = vm.WaitForCaptureCommand.ExecuteAsync(null);
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(vm.TryAcceptCapture(NewUrl, null));
        await wait;
        Assert.Contains("süresi doldu", vm.CaptureMessage, StringComparison.Ordinal);

        wait = vm.WaitForCaptureCommand.ExecuteAsync(null);
        vm.StopCapture();
        await wait;
        Assert.False(vm.TryAcceptCapture(NewUrl, new CaptureOptions { Refresh = true }));
        Assert.Empty(vm.NewUrl);
    }

    [Fact]
    public async Task BusyOperationCanBeCancelledAndLeavesDialogEditable()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = new ChangeUrlViewModel(Item(), "archive.zip", async (_, _, _, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new ChangeUrlResult(ChangeUrlStatus.Applied);
        });
        vm.NewUrl = NewUrl.AbsoluteUri;

        var operation = vm.CheckCommand.ExecuteAsync(null);
        await started.Task;
        Assert.False(vm.CanEdit);
        Assert.False(vm.WaitForCaptureCommand.CanExecute(null));
        vm.CancelOperation();
        await operation;

        Assert.True(vm.CanEdit);
        Assert.False(vm.IsApplied);
        Assert.Contains("iptal", vm.Message, StringComparison.Ordinal);
    }
}
