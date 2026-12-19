using Old8Lang.Tests.Shared.IO;

namespace Old8Lang.Tests.Shared.Processes;

/// <summary>
/// 按测试宿主当前的构建配置定位应用产物；Debug 优先会让 Release 测试在缺少 Debug 产物的机器上失效。
/// </summary>
public static class BuildArtifactLocator
{
    public static string RepositoryRoot => ResourceLocator.RepositoryRoot;

    public static string Configuration { get; } = ResolveConfiguration();

    public static string? FindAppAssembly()
    {
        var configurations = new[] { Configuration, Configuration == "Debug" ? "Release" : "Debug" };
        foreach (var configuration in configurations)
        {
            var candidate = Path.Combine(
                RepositoryRoot, "apps", "Old8Lang.App", "bin", configuration, "net10.0", "Old8Lang.App.dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static string AppAssemblyPath =>
        FindAppAssembly() ?? throw new FileNotFoundException(
            "无法定位已构建的 Old8Lang.App.dll，请先按当前配置执行 dotnet build Old8Lang.slnx。");

    public static string IdeAssemblyPath
    {
        get
        {
            var configurations = new[] { Configuration, Configuration == "Debug" ? "Release" : "Debug" };
            foreach (var configuration in configurations)
            {
                var candidate = Path.Combine(
                    RepositoryRoot, "apps", "Old8Lang.Ide", "bin", configuration, "net10.0", "Old8Lang.Ide.dll");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            throw new FileNotFoundException(
                "无法定位已构建的 Old8Lang.Ide.dll，请先按当前配置执行 dotnet build Old8Lang.slnx。");
        }
    }

    private static string ResolveConfiguration()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir?.Parent is not null)
        {
            if (dir.Parent.Name == "bin")
            {
                return dir.Name;
            }

            dir = dir.Parent;
        }

#if DEBUG
        return "Debug";
#else
        return "Release";
#endif
    }
}
