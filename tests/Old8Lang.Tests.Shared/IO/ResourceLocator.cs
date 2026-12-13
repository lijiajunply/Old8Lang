namespace Old8Lang.Tests.Shared.IO;

/// <summary>
/// 通过显式根或产物复制目录定位共享资源；不依赖测试宿主当前工作目录。
/// </summary>
public static class ResourceLocator
{
    private static readonly Lazy<string> RepositoryRootPath = new(FindRepositoryRoot);

    public static string RepositoryRoot => RepositoryRootPath.Value;

    public static string TestFilesRoot
    {
        get
        {
            var copied = Path.Combine(AppContext.BaseDirectory, "TestFiles");
            if (Directory.Exists(copied)) return copied;
            return Path.Combine(RepositoryRoot, "tests", "TestFiles");
        }
    }

    public static string ResolveTestFile(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Split('/').Contains(".."))
            throw new ArgumentException($"资源路径不得逃逸 TestFiles 根: {relativePath}", nameof(relativePath));

        var full = Path.GetFullPath(Path.Combine(TestFilesRoot, normalized));
        var root = Path.GetFullPath(TestFilesRoot);
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !string.Equals(full, root, StringComparison.Ordinal))
            throw new ArgumentException($"资源路径不在 TestFiles 根内: {relativePath}", nameof(relativePath));
        return full;
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }

        throw new InvalidOperationException("找不到 Old8Lang.slnx，无法定位测试资源根。");
    }
}
