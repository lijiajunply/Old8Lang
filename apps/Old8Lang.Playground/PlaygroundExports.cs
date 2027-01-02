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
    private static readonly PlaygroundRunner Runner = new(static json => PostGuiFrame(json));
    private static CancellationTokenSource? _runCancellation;

    // 让 wasm 工具链有入口点；Worker 不运行它，只使用导出方法。
    private static void Main()
    {
    }

    /// <summary>真异步运行源码，返回 <see cref="PlaygroundResult"/> 的 JSON。输出通过 <see cref="PostOutput"/> 交付。</summary>
    [JSExport]
    internal static async Task<string> RunAsync(string source, string input)
    {
        var cancellation = BeginRun();
        try
        {
            var result = await Runner.RunAsync(source, input, PostOutput, cancellation.Token).ConfigureAwait(false);
            return JsonSerializer.Serialize(result, PlaygroundJson.Default.PlaygroundResult);
        }
        finally
        {
            EndRun(cancellation);
        }
    }

    /// <summary>真异步运行预编译 .o8c 字节码，返回 <see cref="PlaygroundResult"/> 的 JSON。</summary>
    [JSExport]
    internal static async Task<string> RunBytecodeAsync(byte[] o8cBytes, string input)
    {
        var cancellation = BeginRun();
        try
        {
            var result = await Runner.RunBytecodeAsync(o8cBytes, input, PostOutput, cancellation.Token)
                .ConfigureAwait(false);
            return JsonSerializer.Serialize(result, PlaygroundJson.Default.PlaygroundResult);
        }
        finally
        {
            EndRun(cancellation);
        }
    }

    /// <summary>请求优雅取消当前运行（含 GUI 会话与挂起等待）。</summary>
    [JSExport]
    internal static void Stop()
    {
        var cancellation = Volatile.Read(ref _runCancellation);
        if (cancellation is null) return;
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 运行刚好结束并释放了取消源。
        }
    }

    /// <summary>把主线程发来的 GUI 交互帧 JSON 交给托管桌面。</summary>
    [JSExport]
    internal static void DeliverGuiEvent(string json)
    {
        Runner.DeliverGuiEvent(json);
    }

    /// <summary>返回 <see cref="PlaygroundKeywords"/> 的 JSON，供编辑器高亮。</summary>
    [JSExport]
    internal static string Keywords() =>
        JsonSerializer.Serialize(PlaygroundKeywords.Current, PlaygroundJson.Default.PlaygroundKeywords);

    private static CancellationTokenSource BeginRun()
    {
        var cancellation = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _runCancellation, cancellation);
        previous?.Dispose();
        return cancellation;
    }

    private static void EndRun(CancellationTokenSource cancellation)
    {
        Interlocked.CompareExchange(ref _runCancellation, null, cancellation);
        cancellation.Dispose();
    }

    [JSImport("postOutput", "playground-worker")]
    private static partial void PostOutput(string text);

    [JSImport("postGuiFrame", "playground-worker")]
    private static partial void PostGuiFrame(string frameJson);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PlaygroundResult))]
[JsonSerializable(typeof(PlaygroundKeywords))]
internal sealed partial class PlaygroundJson : JsonSerializerContext;
