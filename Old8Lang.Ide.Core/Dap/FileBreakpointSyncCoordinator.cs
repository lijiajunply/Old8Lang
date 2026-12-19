namespace Old8Lang.Ide.Core.Dap;

/// <summary>同一调试会话按文件串行替换断点；过期结果不得回写。</summary>
public sealed class FileBreakpointSyncCoordinator
{
    private sealed class FileState
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public long Revision;
    }

    private sealed class Session
    {
        public readonly Dictionary<string, FileState> Files = new(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    private Session _session = new();
    private readonly Lock _sync = new();

    /// <summary>使旧会话中的请求及结果失效，不阻塞新会话。</summary>
    public void ResetSession()
    {
        lock (_sync) _session = new Session();
    }

    public async Task RunAsync<T>(string filePath, Func<Task<T>> send, Action<T> apply)
    {
        Session session;
        FileState state;
        long revision;
        lock (_sync)
        {
            session = _session;
            if (!session.Files.TryGetValue(filePath, out state!))
                session.Files[filePath] = state = new FileState();
            revision = ++state.Revision;
        }
        await state.Gate.WaitAsync();
        try
        {
            lock (_sync)
            {
                if (!ReferenceEquals(session, _session) || revision != state.Revision) return;
            }

            var response = await send();
            lock (_sync)
            {
                if (ReferenceEquals(session, _session) && revision == state.Revision)
                    apply(response);
            }
        }
        finally
        {
            state.Gate.Release();
        }
    }
}
