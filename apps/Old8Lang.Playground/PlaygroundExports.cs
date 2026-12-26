using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using Old8Lang.Playground.Core;

namespace Old8Lang.Playground;

/// <summary>供 <c>worker.js</c> 调用的入口。</summary>
[SupportedOSPlatform("browser")]
internal static partial class PlaygroundExports
{
    private static readonly PlaygroundRunner Runner = new();

    // 让 wasm 工具链有入口点；Worker 不运行它，只使用导出方法。
    private static void Main()
    {
    }

    /// <summary>运行代码，返回 <see cref="PlaygroundResult"/> 的 JSON。输出通过 <see cref="PostOutput"/> 交付。</summary>
    [JSExport]
    internal static string Run(string source, string input) =>
        JsonSerializer.Serialize(Runner.Run(source, input, PostOutput), PlaygroundJson.Default.PlaygroundResult);

    /// <summary>返回 <see cref="PlaygroundKeywords"/> 的 JSON，供编辑器高亮。</summary>
    [JSExport]
    internal static string Keywords() =>
        JsonSerializer.Serialize(PlaygroundKeywords.Current, PlaygroundJson.Default.PlaygroundKeywords);

    [JSImport("postOutput", "playground-worker")]
    private static partial void PostOutput(string text);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PlaygroundResult))]
[JsonSerializable(typeof(PlaygroundKeywords))]
internal sealed partial class PlaygroundJson : JsonSerializerContext;
