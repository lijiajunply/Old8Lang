using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeBreakpointPersistenceTests
{
    [Fact]
    public void SessionRoundTripPreservesAdvancedBreakpointFieldsAndClearedNulls()
    {
        var root = Directory.CreateTempSubdirectory("old8-ide-breakpoint-session-").FullName;
        var appData = Path.Combine(root, "appdata");
        Directory.CreateDirectory(appData);
        var state = new IdeSessionState
        {
            WorkspaceRoot = root,
            Breakpoints =
            [
                new PersistedBreakpoint(
                    "/workspace/sample.old8",
                    3,
                    true,
                    "i == 3",
                    ">=2",
                    "hit {i}"),
                new PersistedBreakpoint("/workspace/sample.old8", 4, false)
            ]
        };

        using (var service = new WorkspaceService(appData))
        {
            service.SaveSessionState(state, root);
        }

        using (var reader = new WorkspaceService(appData))
        {
            Assert.True(reader.TryLoadSessionState(root, out var loaded));
            var configured = Assert.Single(loaded.Breakpoints, item => item.Line == 3);
            Assert.Equal("/workspace/sample.old8", configured.FilePath);
            Assert.True(configured.Enabled);
            Assert.Equal("i == 3", configured.Condition);
            Assert.Equal(">=2", configured.HitCondition);
            Assert.Equal("hit {i}", configured.LogMessage);
            var disabled = Assert.Single(loaded.Breakpoints, item => item.Line == 4);
            Assert.False(disabled.Enabled);
            Assert.Null(disabled.Condition);
            Assert.Null(disabled.HitCondition);
            Assert.Null(disabled.LogMessage);

            state.Breakpoints[0] = state.Breakpoints[0] with
            {
                Condition = null,
                HitCondition = null,
                LogMessage = null
            };
            reader.SaveSessionState(state, root);
            Assert.True(reader.TryLoadSessionState(root, out var clearedSession));
            var cleared = Assert.Single(clearedSession.Breakpoints, item => item.Line == 3);
            Assert.Null(cleared.Condition);
            Assert.Null(cleared.HitCondition);
            Assert.Null(cleared.LogMessage);
        }
    }
}
