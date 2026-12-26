using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Server;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Services;
using Old8Lang.LanguageServer.Handlers;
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

        // LSP 需要与 CLI 暴露相同的官方模块目录，用于补全和导入诊断。
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.Build().InstallAsDefault();

        // 在启动时立即初始化全局函数，避免在请求处理时阻塞
        GlobalFunctionInitializer.EnsureInitialized();

        var server = await OmniSharp.Extensions.LanguageServer.Server.LanguageServer.From(options =>
            options
                .WithInput(Console.OpenStandardInput())
                .WithOutput(Console.OpenStandardOutput())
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

        // 初始化完成后设置工作区索引根目录，绑定到 DocumentManager，并在工作区文件夹变化时刷新
        await server.WasStarted;
        var workspaceIndex = server.Services.GetRequiredService<WorkspaceIndex>();
        var documentManager = server.Services.GetRequiredService<DocumentManager>();
        documentManager.AttachWorkspaceIndex(workspaceIndex);
        documentManager.AttachConfigurationStore(server.Services.GetRequiredService<WorkspaceConfigurationStore>());
        workspaceIndex.SetRoots(ResolveWorkspaceRoots(server));
        server.Services.GetRequiredService<WorkspaceInitializationGate>().MarkReady();
        server.WorkspaceFolderManager.WorkspaceFolders.Subscribe(
            new WorkspaceFolderObserver(workspaceIndex));

        await server.WaitForExit;
        server.Services.GetRequiredService<DslEditorService>().Dispose();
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
