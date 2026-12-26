using System.Diagnostics;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tests.Shared.Dsl;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>配置并安装了 <see cref="EditorDslPluginFactory"/> 的临时项目</summary>
internal sealed class DslTestProject : IDisposable
{
    public const string PackageId = "test.editor";
    private readonly TemporaryDirectory _directory = new("o8-dsl-editor");

    public DslTestProject(string entryAssembly = "Old8Lang.Tests.Shared.dll", bool install = true)
    {
        if (install)
        {
            Install();
        }

        _directory.WriteFile("o8package.json", $$"""
            {
              "name": "dsleditor",
              "old8lang": {
                "plugins": [
                  { "packageId": "{{PackageId}}", "entryAssembly": "{{entryAssembly}}", "entryType": "{{typeof(EditorDslPluginFactory).FullName}}" }
                ]
              },
              "References": [ { "PackageId": "{{PackageId}}", "Version": "1.0.0" } ]
            }
            """);
    }

    public string Root => _directory.Path;

    public string PackageDirectory => _directory.Combine("packages", $"{PackageId}@1.0.0");

    public string Uri(string file = "main.old8") => DocumentUri.FromFileSystemPath(_directory.Combine(file)).ToString();

    public string ManifestUri => Uri("o8package.json");

    /// <summary>加载过插件的进程编号，每次加载一个</summary>
    public int[] LoadedBy => ReadMarker(EditorDslPluginFactory.LoadedFile) is { } text
        ? [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)]
        : [];

    public bool WasExecuted => ReadMarker(EditorDslPluginFactory.ExecutedFile) is not null;

    public void Install()
    {
        Directory.CreateDirectory(PackageDirectory);
        var source = typeof(EditorDslPluginFactory).Assembly.Location;
        File.Copy(source, Path.Combine(PackageDirectory, Path.GetFileName(source)));
    }

    /// <summary>模拟更新插件包：行为改变，同时 DLL 的修改时间改变</summary>
    public void UpdatePlugin(string version)
    {
        File.WriteAllText(Path.Combine(PackageDirectory, EditorDslPluginFactory.VersionFile), version);
        var assembly = Path.Combine(PackageDirectory, "Old8Lang.Tests.Shared.dll");
        File.SetLastWriteTimeUtc(assembly, File.GetLastWriteTimeUtc(assembly).AddMinutes(1));
    }

    public static string Source(string body) => $"piece <- dsl edit \"\"\"\n{body}\n\"\"\"\n";

    public static DocumentParseResult Parse(string uri, string text) => new DocumentManager().UpdateDocument(uri, text);

    /// <summary>等待进程结束；进程不存在也算结束</summary>
    public static bool WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.WaitForExit(15_000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return true;
        }
    }

    public void Dispose() => _directory.Dispose();

    private string? ReadMarker(string name)
    {
        var path = Path.Combine(PackageDirectory, name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
}
