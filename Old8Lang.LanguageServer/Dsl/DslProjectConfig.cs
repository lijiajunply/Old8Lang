using System.Text;
using System.Text.Json;
using Old8Lang.Hosting;
using Old8Lang.ProjectManagement;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Dsl;

/// <summary>插件配置中的一个问题，显示在 <c>o8package.json</c> 对应的包名处</summary>
public sealed record DslConfigProblem(string PackageId, string Message);

/// <summary>
/// 项目的 DSL 插件配置。只读取文件，不加载任何 DLL，因此未信任的工作区也可以使用
/// </summary>
/// <param name="Stamp">配置与插件包内容的指纹；变化后需要重启插件进程</param>
internal sealed record DslProjectConfig(
    string Root,
    bool HasPlugins,
    IReadOnlyList<DslHostPluginDto> Plugins,
    IReadOnlyList<string> PackageRoots,
    IReadOnlyList<DslConfigProblem> Problems,
    string Stamp)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static DslProjectConfig Load(string root, IReadOnlyList<string>? packageRoots = null)
    {
        packageRoots ??= DslPluginInstaller.DefaultPackageRoots(root);
        var plugins = new List<DslHostPluginDto>();
        var problems = new List<DslConfigProblem>();
        var stamp = new StringBuilder();
        if (Read(root) is not { Old8Lang.Plugins: { Count: > 0 } configured } config)
        {
            return new DslProjectConfig(root, false, plugins, packageRoots, problems, "");
        }

        foreach (var plugin in configured)
        {
            var version = config.References.FirstOrDefault(item => item.PackageId == plugin.PackageId)?.Version ?? "";
            stamp.Append(plugin.PackageId).Append('|').Append(version).Append('|')
                .Append(plugin.EntryAssembly).Append('|').Append(plugin.EntryType).Append('\n');
            if (Check(plugin, version, packageRoots, stamp) is { } problem)
            {
                problems.Add(new DslConfigProblem(plugin.PackageId, problem));
            }
            else
            {
                plugins.Add(new DslHostPluginDto(plugin.PackageId, version, plugin.EntryAssembly, plugin.EntryType));
            }
        }

        return new DslProjectConfig(root, true, plugins, packageRoots, problems, stamp.ToString());
    }

    private static string? Check(
        Old8LangPluginConfig plugin, string version, IReadOnlyList<string> packageRoots, StringBuilder stamp)
    {
        if (string.IsNullOrWhiteSpace(plugin.PackageId) || string.IsNullOrWhiteSpace(plugin.EntryAssembly) ||
            string.IsNullOrWhiteSpace(plugin.EntryType))
        {
            return "DSL 插件配置缺少 packageId、entryAssembly 或 entryType。";
        }

        if (version.Length == 0)
        {
            return $"DSL 插件包 '{plugin.PackageId}' 未在项目 References 中声明版本。";
        }

        try
        {
            var directory = DslPluginLoader.ResolvePackageDirectory(packageRoots, plugin.PackageId, version);
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.dll").OrderBy(file => file.Name, StringComparer.Ordinal))
            {
                stamp.Append(directory).Append('/').Append(file.Name).Append('|').Append(file.Length).Append('|')
                    .Append(file.LastWriteTimeUtc.Ticks).Append('\n');
            }

            return File.Exists(Path.Combine(directory, plugin.EntryAssembly))
                ? null
                : $"DSL 插件包 '{plugin.PackageId}' 中未找到入口程序集 '{plugin.EntryAssembly}'（目录：{directory}）。";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// 不使用 <see cref="ProjectConfig.LoadFromFile"/>：它把错误写到标准输出，会破坏语言服务器协议
    /// </summary>
    private static ProjectConfig? Read(string root)
    {
        try
        {
            return JsonSerializer.Deserialize<ProjectConfig>(
                File.ReadAllText(Path.Combine(root, ProjectConfig.FileName)), JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 清单不存在或格式错误由项目配置检查报告
            return null;
        }
    }
}
