namespace Old8Lang.Tests.Shared.IO;

/// <summary>本轮独占的临时目录；Dispose 时只清理自身创建的目录。</summary>
public sealed class TemporaryDirectory : IDisposable
{
    /// <summary>按进程隔离的临时根目录，避免多个测试进程（如并行 worktree）共用同名目录。</summary>
    public static string ProcessScopedRoot(string prefix) =>
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{prefix}-{Environment.ProcessId}");

    public string Path { get; }

    public TemporaryDirectory(string? prefix = null)
    {
        var name = $"{prefix ?? "o8test"}-{Guid.NewGuid():N}";
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), name);
        Directory.CreateDirectory(Path);
    }

    public string Combine(params string[] parts) =>
        System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());

    public string WriteFile(string relativePath, string content)
    {
        var full = Combine(relativePath.Split('/'));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        if (!Directory.Exists(Path)) return;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(20);
            }
            catch (UnauthorizedAccessException) when (attempt < 2)
            {
                Thread.Sleep(20);
            }
        }
    }
}
