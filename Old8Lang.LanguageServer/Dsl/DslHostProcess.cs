using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Old8Lang.Hosting;
using Old8Lang.Runtime.Dsl;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Dsl;

/// <summary>
/// 插件进程：加载项目配置的 DSL 插件，回答语言服务器的编辑请求。从不调用插件的 <c>Execute</c>
/// </summary>
/// <remarks>
/// 标准输入关闭（语言服务器退出或被结束）或长时间没有请求时退出。
/// </remarks>
internal sealed class DslHostProcess(TextWriter output)
{
    private const int MaxDiagnostics = 1000;
    private const int MaxCompletions = 2000;
    private const int MaxTokens = 20000;
    private static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(10);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Dictionary<string, IDslPluginFactory> _factories = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _active = new();

    public static void Run()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Utf8);
        var protocol = new StreamWriter(Console.OpenStandardOutput(), Utf8) { NewLine = "\n", AutoFlush = true };

        // 加载插件前先占住标准流：插件打印的内容不能混入协议。
        Console.SetOut(Console.Error);
        Console.SetIn(TextReader.Null);
        new DslHostProcess(protocol).Serve(input);
    }

    private void Serve(TextReader input)
    {
        using var idle = new Timer(_ => Exit(), null, IdleLimit, Timeout.InfiniteTimeSpan);
        var requests = new BlockingCollection<(DslHostRequest Request, CancellationToken Token)>();
        new Thread(() =>
        {
            foreach (var (request, token) in requests.GetConsumingEnumerable())
            {
                Respond(Handle(request, token));
                _active.TryRemove(request.Id, out _);
            }
        })
        {
            IsBackground = true,
            Name = "dsl-plugin"
        }.Start();

        while (input.ReadLine() is { } line)
        {
            idle.Change(IdleLimit, Timeout.InfiniteTimeSpan);
            if (JsonSerializer.Deserialize<DslHostRequest>(line, ToolingProtocolConstants.JsonOptions) is not { } request)
            {
                continue;
            }

            if (request.Method == DslHostProtocol.CancelMethod)
            {
                if (_active.TryGetValue(request.Id, out var running))
                {
                    running.Cancel();
                }

                continue;
            }

            var cancellation = _active[request.Id] = new CancellationTokenSource();
            requests.Add((request, cancellation.Token));
        }

        Exit();
    }

    /// <summary>插件可能留下前台线程或卡住的退出回调，因此直接结束进程</summary>
    private static void Exit() => Process.GetCurrentProcess().Kill();

    private DslHostResponse Handle(DslHostRequest request, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            return request.Method == DslHostProtocol.LoadMethod
                ? new DslHostResponse(request.Id, Plugins: Load(request))
                : Edit(request, token);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return new DslHostResponse(request.Id, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private List<DslHostPluginStatusDto> Load(DslHostRequest request)
    {
        var statuses = new List<DslHostPluginStatusDto>();
        foreach (var plugin in request.Plugins ?? [])
        {
            try
            {
                var factory = DslPluginLoader.Load(
                    request.PackageRoots ?? [], plugin.PackageId, plugin.Version, plugin.EntryAssembly, plugin.EntryType);
                foreach (var id in factory.Descriptor.DslIds)
                {
                    _factories.TryAdd(id, factory);
                }

                statuses.Add(new DslHostPluginStatusDto(
                    plugin.PackageId, factory.Descriptor.DslIds, factory is IDslLanguageService));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                var cause = ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : ex;
                statuses.Add(new DslHostPluginStatusDto(plugin.PackageId, [], false, cause.Message));
            }
        }

        return statuses;
    }

    private DslHostResponse Edit(DslHostRequest request, CancellationToken token)
    {
        if (request.Document is not { } source ||
            _factories.GetValueOrDefault(source.DslId) is not IDslLanguageService service)
        {
            return new DslHostResponse(request.Id);
        }

        var document = new DslTextDocument(source.DslId, source.Text, source.SourceFile, source.SourceDirectory);
        var position = new DslTextPosition(request.Position?.Line ?? 1, request.Position?.Column ?? 0);
        return request.Method switch
        {
            DslHostProtocol.AnalyzeMethod => new DslHostResponse(request.Id, Diagnostics:
            [
                .. service.Analyze(document, token).Take(MaxDiagnostics).Select(item => new DslHostDiagnosticDto(
                    item.Code, item.Message, (int)item.Severity + 1, Point(item.Start),
                    item.End is { } end ? Point(end) : null))
            ]),
            DslHostProtocol.CompleteMethod => new DslHostResponse(request.Id, Completions:
            [
                .. service.Complete(document, position, token).Take(MaxCompletions).Select(item =>
                    new DslHostCompletionDto(item.Label, item.InsertText, item.Detail, item.Documentation))
            ]),
            DslHostProtocol.HoverMethod => new DslHostResponse(request.Id,
                Hover: service.Hover(document, position, token)?.Markdown),
            DslHostProtocol.TokenizeMethod => new DslHostResponse(request.Id, Tokens:
            [
                .. service.Tokenize(document, token).Take(MaxTokens).Select(item =>
                    new DslHostTokenDto(item.Start.Line, item.Start.Column, item.Length, item.Kind))
            ]),
            _ => new DslHostResponse(request.Id, $"未知请求 '{request.Method}'")
        };
    }

    private static DslHostPointDto Point(DslTextPosition position) => new(position.Line, position.Column);

    private void Respond(DslHostResponse response)
    {
        var line = JsonSerializer.Serialize(response, ToolingProtocolConstants.JsonOptions);
        output.WriteLine(line.Length <= DslHostProtocol.MaxResponseLength
            ? line
            : JsonSerializer.Serialize(new DslHostResponse(response.Id, "插件返回的内容过大"), ToolingProtocolConstants.JsonOptions));
    }
}
