using Old8Lang.Ide.Core.Dap;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeBreakpointSyncTests
{
    private static readonly string[] expectedSent = [ "enabled", "empty" ];
    private static readonly string[] expectedApplied = [ "latest reply" ];

    [Fact]
    public async Task NewestFileRevisionIsSentAfterOldReplyAndEmptySetIsPreserved()
    {
        var coordinator = new FileBreakpointSyncCoordinator();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new List<string>();
        var applied = new List<string>();

        var first = coordinator.RunAsync("file.old8", async () =>
        {
            sent.Add("enabled");
            started.SetResult();
            await release.Task;
            return "old reply";
        }, applied.Add);
        await started.Task;
        var middle = coordinator.RunAsync("file.old8", () =>
        {
            sent.Add("disabled");
            return Task.FromResult("middle reply");
        }, applied.Add);
        var last = coordinator.RunAsync("file.old8", () =>
        {
            sent.Add("empty");
            return Task.FromResult("latest reply");
        }, applied.Add);
        release.SetResult();
        await Task.WhenAll(first, middle, last);

        Assert.Equal(expectedSent, sent);
        Assert.Equal(expectedApplied, applied);
    }

    private static readonly string[] expectedNewSessionApplied = [ "new" ];

    [Fact]
    public async Task NewSessionDoesNotWaitForOrApplyOldSessionReply()
    {
        var coordinator = new FileBreakpointSyncCoordinator();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new List<string>();
        var old = coordinator.RunAsync("file.old8", async () =>
        {
            started.SetResult();
            await release.Task;
            return "old";
        }, applied.Add);
        await started.Task;
        coordinator.ResetSession();
        await coordinator.RunAsync("file.old8", () => Task.FromResult("new"), applied.Add);
        release.SetResult();
        await old;

        Assert.Equal(expectedNewSessionApplied, applied);
    }
}
