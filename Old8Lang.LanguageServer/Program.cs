using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Server;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Services;
using Old8Lang.LanguageServer.Handlers;
using Old8Lang.Extern.Scripting;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer;

class Program
{
    static async Task Main(string[] args)
    {
        // 同一可执行文件兼作 DSL 插件进程：此时不启动语言服务器。
        if (args.Contains(DslHostProtocol.HostArgument))
        {
            DslHostProcess.Run();
            return;
        }

        await RunServerAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
    }

    internal static async Task RunServerAsync(Stream standardInput, Stream standardOutput, TimeProvider? timeProvider = null)
    {
        // LSP 需要与 CLI 暴露相同的官方模块目录，用于补全和导入诊断。
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.UseExternProviders(ScriptingExterns.Register);
        hostBuilder.Build().InstallAsDefault();

        // 在启动时立即初始化全局函数，避免在请求处理时阻塞
        GlobalFunctionInitializer.EnsureInitialized();

        // OmniSharp 不会因输入关闭而结束等待；编辑器异常消失时不会发送 exit，需要自行退出。
        using var input = new ClientInputStream(standardInput);
        var server = OmniSharp.Extensions.LanguageServer.Server.LanguageServer.Create(options =>
            options
                .WithInput(input)
                .WithOutput(standardOutput)
                .ConfigureLogging(x => x
                    .AddLanguageProtocolLogging()
                    .SetMinimumLevel(LogLevel.Warning)) // 降低日志级别，减少干扰
                .WithServices(ConfigureServices)
                // 核心功能
                .WithHandler<TextDocumentSyncHandler>()
                .WithHandler<CompletionHandler>()
                .WithHandler<DefinitionHandler>()
                .WithHandler<ReferencesHandler>()
                .WithHandler<RenameHandler>()
                .WithHandler<HoverHandler>()
                // 新增高优先级功能
                .WithHandler<DocumentSymbolHandler>()
                .WithHandler<SignatureHelpHandler>()
                .WithHandler<DocumentFormattingHandler>()
                .WithHandler<CodeActionHandler>()
                // 新增 LSP 高级功能
                .WithHandler<WorkspaceSymbolHandler>()
                .WithHandler<DocumentHighlightHandler>()
                .WithHandler<FoldingRangeHandler>()
                .WithHandler<SemanticTokensHandler>()
                // 新增更多 LSP 功能
                .WithHandler<DocumentLinkHandler>()
                .WithHandler<CodeLensHandler>()
                .WithHandler<SelectionRangeHandler>()
                .WithHandler<InlayHintHandler>()
                .WithHandler<InlineValuesHandler>()
                .WithHandler<CallHierarchyHandler>()
                .WithHandler<TypeHierarchyHandler>()
                // Debug and Profiler Handlers
                .WithHandler<StartProfilingHandler>()
                .WithHandler<StopProfilingHandler>()
                .WithHandler<GetProfilingStatusHandler>()
                .WithHandler<StartDebuggingHandler>()
                .WithHandler<StopDebuggingHandler>()
                .WithHandler<AddBreakpointHandler>()
                .WithHandler<RemoveBreakpointHandler>()
                .WithHandler<DebugControlHandler>()
                .WithHandler<UpdateDebugSnapshotHandler>()
                .WithHandler<AstHandler>()
                // 工作区索引状态与预算控制
                .WithHandler<WorkspaceIndexStatusHandler>()
                .WithHandler<WorkspaceIndexContinueHandler>()
                .WithHandler<WorkspaceIndexRebuildHandler>()
                // 测试静态发现
                .WithHandler<TestDiscoveryHandler>()
                // 项目配置与按需项目检查
                .WithHandler<DidChangeConfigurationHandler>()
                .WithHandler<WorkspaceTrustHandler>()
                .WithHandler<ProjectInspectionHandler>()
                // 更改签名：只读影响清单与受限参数改名预览
                .WithHandler<ChangeSignatureImpactHandler>()
                // 统一跨文件重构协议 (P3)
                .WithHandler<CrossFileRefactorHandler>()
        );

        await LanguageServerLifetime.RunAsync(async token =>
        {
            await server.Initialize(token);
            // EOF 的宽限同时覆盖 initialize 回复和 initialized 后的工作区装配。
            await server.WasStarted.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            var workspaceIndex = server.Services.GetRequiredService<WorkspaceIndex>();
            var documentManager = server.Services.GetRequiredService<DocumentManager>();
            documentManager.AttachWorkspaceIndex(workspaceIndex);
            documentManager.AttachConfigurationStore(server.Services.GetRequiredService<WorkspaceConfigurationStore>());
            workspaceIndex.SetRoots(ResolveWorkspaceRoots(server));
            server.Services.GetRequiredService<WorkspaceInitializationGate>().MarkReady();
            server.WorkspaceFolderManager.WorkspaceFolders.Subscribe(
                new WorkspaceFolderObserver(workspaceIndex));
        }, server.WaitForExit, input.Closed, () =>
        {
            try
            {
                server.Services.GetRequiredService<DslEditorService>().Dispose();
            }
            finally
            {
                server.Dispose();
            }
        }, timeProvider: timeProvider);
    }

    private static IEnumerable<string> ResolveWorkspaceRoots(
        OmniSharp.Extensions.LanguageServer.Server.LanguageServer server)
    {
        var roots = new List<string>();

        foreach (var folder in server.WorkspaceFolderManager.CurrentWorkspaceFolders)
        {
            var path = DocumentUriPaths.ToFilePath(folder.Uri);
            if (!string.IsNullOrEmpty(path))
            {
                roots.Add(path);
            }
        }

        if (roots.Count == 0 && server.ClientSettings.RootUri is { } rootUri)
        {
            var path = DocumentUriPaths.ToFilePath(rootUri);
            if (!string.IsNullOrEmpty(path))
            {
                roots.Add(path);
            }
        }

        if (roots.Count == 0)
        {
            roots.Add(Directory.GetCurrentDirectory());
        }

        return roots;
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<DocumentManager>();
        services.AddSingleton<DiagnosticsSchedulerOptions>(_ => new DiagnosticsSchedulerOptions
        {
            DebounceDelay = TimeSpan.FromMilliseconds(150),
            RunInBackground = true
        });
        services.AddSingleton<DiagnosticsScheduler>();
        services.AddSingleton<WorkspaceIndex>();
        services.AddSingleton<WorkspaceInitializationGate>();
        services.AddSingleton<DebugProfilerService>();
        services.AddSingleton<FormattingService>();
        services.AddSingleton<ClientCapabilityStore>();
        services.AddSingleton<WorkspaceConfigurationStore>();
        services.AddSingleton(provider => new DslEditorService(provider.GetRequiredService<WorkspaceIndex>()));
        services.AddSingleton<DiagnosticsPublisher>();
    }

    /// <summary>
    /// 编辑器的输入；读到末尾时 <see cref="Closed"/> 完成。
    /// OmniSharp 一读到末尾就关闭输出，尚未写出的回复会丢失。因此末尾只通知 <see cref="Closed"/>，
    /// 传输层的异步读取保持等待，直到服务器停止读取或本流释放。
    /// </summary>
    private sealed class ClientInputStream(Stream inner) : Stream
    {
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Closed => _closed.Task;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Observe(inner.Read(buffer, offset, count), count);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = Observe(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false), buffer.Length);
            if (read == 0 && !buffer.IsEmpty)
            {
                await _released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return read;
        }

        private int Observe(int read, int requested)
        {
            if (read == 0 && requested > 0)
            {
                _closed.TrySetResult();
            }

            return read;
        }

        public override void Flush()
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                _released.TrySetResult();
            }

            base.Dispose(disposing);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>把工作区文件夹变化同步到索引根目录</summary>
    private sealed class WorkspaceFolderObserver(WorkspaceIndex workspaceIndex)
        : IObserver<IEnumerable<WorkspaceFolder>>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(IEnumerable<WorkspaceFolder> value)
        {
            var roots = value
                .Select(folder => DocumentUriPaths.ToFilePath(folder.Uri))
                .Where(path => !string.IsNullOrEmpty(path))
                .ToList();

            workspaceIndex.SetRoots(roots);
        }
    }
}
