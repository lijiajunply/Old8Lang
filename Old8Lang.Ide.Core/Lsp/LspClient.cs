using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Core.Lsp;

/// <summary>
/// 面向 <c>Old8Lang.LanguageServer</c> 的原生 stdio JSON-RPC 2.0 客户端。
/// 完整覆盖 E01–E12 语言能力、<c>old8lang/ast</c> 与 <c>old8lang/updateDebugSnapshot</c>。
/// </summary>
public sealed class LspClient(ToolPathsResolver pathsResolver) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = ToolingProtocolConstants.JsonOptions;

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly object _documentSyncGate = new();
    private Task _documentSyncChain = Task.CompletedTask;
    private Process? _process;
    private CancellationTokenSource? _readLoopCts;
    private Task? _readLoopTask;
    private int _nextId;
    private bool _isInitialized;

    public bool IsRunning => _process is { HasExited: false } && _isInitialized;
    public bool TraceEnabled { get; set; }
    public string? RootUri { get; private set; }
    public JsonElement ServerCapabilities { get; private set; }
    public IReadOnlyList<string> SemanticTokenTypes { get; private set; } = [];
    public IReadOnlyList<string> SemanticTokenModifiers { get; private set; } = [];

    public event Action<LspPublishDiagnosticsParams>? DiagnosticsReceived;
    public event Action<LspProjectInspectionProgress>? ProjectInspectionProgressReceived;
    public event Action<string>? TraceMessage;
    public event Action<string>? ServerErrorReceived;
    public event Action? ServerExited;

    public async Task StartAsync(string? rootDirectory, CancellationToken cancellationToken = default)
    {
        await StopAsync();

        var psi = pathsResolver.CreateLspStartInfo(rootDirectory);
        _process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Old8Lang.LanguageServer 进程。");
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) =>
        {
            _isInitialized = false;
            FailAllPending(new IOException("Old8Lang.LanguageServer 进程已退出。"));
            ServerExited?.Invoke();
        };

        _ = Task.Run(() => PumpStderrAsync(_process));

        _readLoopCts = new CancellationTokenSource();
        _readLoopTask = Task.Run(() => ReadLoopAsync(_process.StandardOutput.BaseStream, _readLoopCts.Token));

        RootUri = string.IsNullOrWhiteSpace(rootDirectory) ? null : ToDocumentUri(rootDirectory);
        var workspaceFolders = RootUri is not null
            ? new[] { new { uri = RootUri, name = Path.GetFileName(rootDirectory!.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) } }
            : [];

        var initializeResult = await SendRequestAsync<JsonElement>("initialize", new
        {
            processId = Environment.ProcessId,
            rootUri = RootUri,
            workspaceFolders,
            capabilities = new
            {
                workspace = new
                {
                    workspaceFolders = true,
                    symbol = new { },
                    workspaceEdit = new { documentChanges = true }
                },
                textDocument = new
                {
                    synchronization = new { didSave = true, willSave = false, dynamicRegistration = false },
                    completion = new { completionItem = new { snippetSupport = true } },
                    hover = new { contentFormat = new[] { "markdown", "plaintext" } },
                    signatureHelp = new { },
                    definition = new { },
                    references = new { },
                    rename = new { prepareSupport = true },
                    documentSymbol = new { hierarchicalDocumentSymbolSupport = true },
                    formatting = new { },
                    codeAction = new
                    {
                        codeActionLiteralSupport = new
                        {
                            codeActionKind = new
                            {
                                valueSet = new[] { "quickfix", "refactor", "refactor.extract" }
                            }
                        },
                        isPreferredSupport = true,
                        disabledSupport = true
                    },
                    foldingRange = new { },
                    documentHighlight = new { },
                    semanticTokens = new { },
                    documentLink = new { },
                    codeLens = new { },
                    selectionRange = new { },
                    inlayHint = new { },
                    inlineValue = new { },
                    callHierarchy = new { },
                    typeHierarchy = new { }
                }
            }
        }, cancellationToken);
        CaptureInitializeResult(initializeResult);

        await SendNotificationAsync("initialized", new { }, cancellationToken);
        _isInitialized = true;
    }

    public async Task StopAsync()
    {
        _isInitialized = false;
        var proc = _process;
        _process = null;

        if (proc is { HasExited: false })
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await SendRequestRawAsync(proc, "shutdown", null, cts.Token);
                await SendNotificationRawAsync(proc, "exit", null, cts.Token);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
            {
                // 忽略关闭期异常，直接终止进程树
            }

            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) {
                // 忽略已退出
            }
        }

        if (_readLoopCts is not null)
        {
            await _readLoopCts.CancelAsync();
            _readLoopCts.Dispose();
            _readLoopCts = null;
        }

        if (_readLoopTask is not null)
        {
            try { await _readLoopTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { Trace.TraceWarning("{0}", caughtException); }
            _readLoopTask = null;
        }

        proc?.Dispose();
        FailAllPending(new OperationCanceledException("LSP 客户端已停止。"));
    }

    /// <summary>
    /// 只有 Old8Lang 源码进入 LSP 文档同步；其它文档（JSON、环境文件、普通文本）完全本地处理。
    /// </summary>
    public static bool IsSyncableDocument(string filePath)
        => Documents.DocumentClassifier.IsOld8Source(filePath);

    public Task DidOpenAsync(string filePath, string text, int version, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return Task.CompletedTask;
        }

        return EnqueueDocumentSync(() => SendNotificationAsync("textDocument/didOpen", new
        {
            textDocument = new
            {
                uri = ToDocumentUri(filePath),
                languageId = "old8lang",
                version,
                text
            }
        }, ct));
    }

    public Task DidChangeAsync(string filePath, string fullText, int version, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return Task.CompletedTask;
        }

        return EnqueueDocumentSync(() => SendNotificationAsync("textDocument/didChange", new
        {
            textDocument = new { uri = ToDocumentUri(filePath), version },
            contentChanges = new[] { new { text = fullText } }
        }, ct));
    }

    public Task DidSaveAsync(string filePath, string? text = null, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return Task.CompletedTask;
        }

        return EnqueueDocumentSync(() => SendNotificationAsync("textDocument/didSave", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            text
        }, ct));
    }

    public Task DidCloseAsync(string filePath, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return Task.CompletedTask;
        }

        return EnqueueDocumentSync(() => SendNotificationAsync("textDocument/didClose", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) }
        }, ct));
    }

    /// <summary>
    /// 等待已排队的文档同步发送完毕，保证后续交互请求看到最新版本。
    /// </summary>
    public async Task FlushDocumentSyncAsync(CancellationToken ct = default)
    {
        Task tail;
        lock (_documentSyncGate)
        {
            tail = _documentSyncChain;
        }

        try
        {
            await tail.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            // 单次同步失败不阻塞后续请求，诊断与状态由调用方展示。
        }
    }

    private Task EnqueueDocumentSync(Func<Task> send)
    {
        lock (_documentSyncGate)
        {
            var previous = _documentSyncChain;
            _documentSyncChain = RunDocumentSyncAsync(previous, send);
            return _documentSyncChain;
        }
    }

    private static async Task RunDocumentSyncAsync(Task previous, Func<Task> send)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException)
        {
            // 前一条失败不影响后续通知继续发送
        }

        await send().ConfigureAwait(false);
    }

    private void CaptureInitializeResult(JsonElement initializeResult)
    {
        ServerCapabilities = default;
        SemanticTokenTypes = [];
        SemanticTokenModifiers = [];
        if (initializeResult.ValueKind != JsonValueKind.Object ||
            !initializeResult.TryGetProperty("capabilities", out var capabilities))
        {
            return;
        }

        ServerCapabilities = capabilities.Clone();
        if (capabilities.TryGetProperty("semanticTokensProvider", out var provider) &&
            provider.ValueKind == JsonValueKind.Object &&
            provider.TryGetProperty("legend", out var legend))
        {
            SemanticTokenTypes = ReadStringArray(legend, "tokenTypes");
            SemanticTokenModifiers = ReadStringArray(legend, "tokenModifiers");
        }
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement parent, string property)
    {
        if (!parent.TryGetProperty(property, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. array.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty)];
    }

    public bool SupportsCapability(string capabilityName)
    {
        return ServerCapabilities.ValueKind == JsonValueKind.Object &&
               ServerCapabilities.TryGetProperty(capabilityName, out var value) &&
               value.ValueKind is not JsonValueKind.Null and not JsonValueKind.False and not JsonValueKind.Undefined;
    }

    /// <summary>按项目根下发编辑器设置（不包含环境变量值）；服务端会重新分析打开文档。</summary>
    public Task DidChangeConfigurationAsync(object settings, int configRevision = 0, CancellationToken ct = default)
        => SendNotificationAsync("workspace/didChangeConfiguration", new
        {
            settings,
            configRevision = configRevision > 0 ? (int?)configRevision : null
        }, ct);

    /// <summary>告知使用者信任的全部项目；语言服务器只在其中运行 DSL 插件。</summary>
    public Task NotifyWorkspaceTrustAsync(IReadOnlyList<string> trustedRoots, CancellationToken ct = default)
        => SendNotificationAsync(ToolingProtocolConstants.LspWorkspaceTrustMethod, new { trustedRoots }, ct);

    /// <summary>显式检查一个项目根下的 .old8 文件（打开缓冲优先），可取消并报告跳过原因。</summary>
    public async Task<LspProjectInspectionResult?> RequestProjectInspectionAsync(
        LspProjectInspectionRequest request,
        CancellationToken ct = default)
    {
        var raw = await SendRequestAsync<JsonElement>("old8lang/inspectProject", new
        {
            rootUri = request.RootUri,
            runId = request.RunId,
            fileBudget = request.FileBudget,
            chunkSize = request.ChunkSize
        }, ct);
        if (raw.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return raw.Deserialize<LspProjectInspectionResult>(JsonOptions);
    }

    public Task UpdateWorkspaceFoldersAsync(IReadOnlyList<string> addedPaths, IReadOnlyList<string> removedPaths, CancellationToken ct = default)
        => SendNotificationAsync("workspace/didChangeWorkspaceFolders", new
        {
            @event = new
            {
                added = addedPaths.Select(p => new { uri = ToDocumentUri(p), name = Path.GetFileName(p) }).ToArray(),
                removed = removedPaths.Select(p => new { uri = ToDocumentUri(p), name = Path.GetFileName(p) }).ToArray()
            }
        }, ct);

    public async Task<AstSnapshotDto?> RequestAstAsync(
        string filePath,
        int? documentVersion,
        int maxDepth = 64,
        int maxNodes = 20_000,
        string? preprocessorSignature = null,
        CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return null;
        }

        var result = await SendRequestAsync<AstSnapshotDto>(ToolingProtocolConstants.LspAstMethod, new
        {
            uri = ToDocumentUri(filePath),
            documentVersion,
            maxDepth,
            maxNodes,
            preprocessorSignature
        }, ct);
        return result;
    }

    public async Task<bool> UpdateDebugSnapshotAsync(
        string filePath,
        int frameId,
        int stoppedLine,
        IReadOnlyDictionary<string, string>? variables,
        bool clear = false,
        CancellationToken ct = default,
        string? sessionId = null,
        int pauseGeneration = 0,
        int? documentVersion = null)
    {
        if (!IsSyncableDocument(filePath))
        {
            return false;
        }

        return await SendRequestAsync<bool>(ToolingProtocolConstants.LspUpdateDebugSnapshotMethod, new
        {
            uri = ToDocumentUri(filePath),
            frameId,
            stoppedLine,
            variables = variables ?? new Dictionary<string, string>(),
            clear,
            sessionId,
            pauseGeneration,
            documentVersion
        }, ct);
    }

    public async Task<LspTestDiscoveryResponse?> DiscoverTestsAsync(
        string filePath,
        CancellationToken ct = default)
    {
        return await SendRequestAsync<LspTestDiscoveryResponse>(
            "old8lang/discoverTests",
            new { uri = ToDocumentUri(filePath) },
            ct);
    }

    public async Task<WorkspaceIndexStatusDto> RequestWorkspaceIndexStatusAsync(CancellationToken ct = default)
    {
        return await SendRequestAsync<WorkspaceIndexStatusDto>("old8lang/workspaceIndexStatus", new { }, ct)
               ?? throw new InvalidOperationException("语言服务器未返回工作区索引状态。");
    }

    public async Task<WorkspaceIndexStatusDto> ContinueWorkspaceIndexingAsync(
        int additionalFiles = 500,
        CancellationToken ct = default)
    {
        return await SendRequestAsync<WorkspaceIndexStatusDto>(
                   "old8lang/workspaceIndexContinue",
                   new { additionalFiles },
                   ct)
               ?? throw new InvalidOperationException("语言服务器未返回工作区索引状态。");
    }

    public async Task<WorkspaceIndexStatusDto> RebuildWorkspaceIndexAsync(CancellationToken ct = default)
    {
        return await SendRequestAsync<WorkspaceIndexStatusDto>("old8lang/workspaceIndexRebuild", new { }, ct)
               ?? throw new InvalidOperationException("语言服务器未返回工作区索引状态。");
    }

    public async Task<IReadOnlyList<LspCompletionItem>> RequestCompletionAsync(
        string filePath,
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
        => (await RequestCompletionListAsync(
            filePath, line, character, triggerKind, triggerCharacter, ct)).Items;

    public async Task<LspCompletionList> RequestCompletionListAsync(
        string filePath,
        int line,
        int character,
        int triggerKind = 1,
        string? triggerCharacter = null,
        CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return new LspCompletionList([], false);
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/completion", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character },
            context = new { triggerKind, triggerCharacter }
        }, ct);

        return ParseCompletionResponse(raw);
    }

    public static LspCompletionList ParseCompletionResponse(JsonElement raw)
    {
        if (raw.ValueKind == JsonValueKind.Array)
        {
            return new LspCompletionList(
                raw.Deserialize<List<LspCompletionItem>>(JsonOptions) ?? [],
                false);
        }

        if (raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("items", out var items))
        {
            var incomplete = raw.TryGetProperty("isIncomplete", out var flag) &&
                             flag.ValueKind == JsonValueKind.True;
            return new LspCompletionList(
                items.Deserialize<List<LspCompletionItem>>(JsonOptions) ?? [],
                incomplete);
        }

        return new LspCompletionList([], false);
    }

    public async Task<LspHoverResult?> RequestHoverAsync(string filePath, int line, int character, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return null;
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/hover", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character }
        }, ct);

        if (raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("contents", out var contents))
        {
            return null;
        }

        string text = contents.ValueKind switch
        {
            JsonValueKind.String => contents.GetString() ?? "",
            JsonValueKind.Object when contents.TryGetProperty("value", out var v) => v.GetString() ?? "",
            JsonValueKind.Array => string.Join("\n\n", contents.EnumerateArray().Select(e =>
                e.ValueKind == JsonValueKind.String ? e.GetString() :
                e.TryGetProperty("value", out var v) ? v.GetString() : "")),
            _ => ""
        };

        if (string.IsNullOrWhiteSpace(text)) return null;
        LspRange? range = raw.TryGetProperty("range", out var r) ? r.Deserialize<LspRange>(JsonOptions) : null;
        return new LspHoverResult(text, range);
    }

    public async Task<LspSignatureHelpResult?> RequestSignatureHelpAsync(string filePath, int line, int character, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return null;
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/signatureHelp", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character }
        }, ct);

        if (raw.ValueKind != JsonValueKind.Object ||
            !raw.TryGetProperty("signatures", out var sigs) ||
            sigs.ValueKind != JsonValueKind.Array ||
            sigs.GetArrayLength() == 0)
        {
            return null;
        }

        int activeSig = raw.TryGetProperty("activeSignature", out var aSig) && aSig.ValueKind == JsonValueKind.Number
            ? aSig.GetInt32()
            : 0;
        int activeParam = raw.TryGetProperty("activeParameter", out var aParam) && aParam.ValueKind == JsonValueKind.Number
            ? aParam.GetInt32()
            : 0;

        activeSig = Math.Clamp(activeSig, 0, sigs.GetArrayLength() - 1);
        var sig = sigs[activeSig];
        var label = sig.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "";
        string? doc = null;
        if (sig.TryGetProperty("documentation", out var d))
        {
            doc = d.ValueKind == JsonValueKind.String ? d.GetString()
                : d.ValueKind == JsonValueKind.Object && d.TryGetProperty("value", out var dv) ? dv.GetString()
                : null;
        }

        var parameters = new List<string>();
        if (sig.TryGetProperty("parameters", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in pArr.EnumerateArray())
            {
                if (p.TryGetProperty("label", out var pl))
                {
                    parameters.Add(pl.ValueKind == JsonValueKind.String ? pl.GetString() ?? "" : pl.GetRawText());
                }
            }
        }

        return new LspSignatureHelpResult(label, doc, activeSig, activeParam, parameters);
    }

    public async Task<IReadOnlyList<LspLocation>> RequestDefinitionAsync(string filePath, int line, int character, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/definition", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character }
        }, ct);

        return ParseLocations(raw);
    }

    public async Task<IReadOnlyList<LspLocation>> RequestReferencesAsync(string filePath, int line, int character, bool includeDeclaration = true, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/references", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character },
            context = new { includeDeclaration }
        }, ct);

        return ParseLocations(raw);
    }

    public async Task<LspChangeSignatureImpactResult?> RequestChangeSignatureImpactAsync(
        string filePath,
        int line,
        int character,
        string? parameterName = null,
        string? newName = null,
        CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return null;
        }

        var raw = await SendRequestAsync<JsonElement>("old8lang/changeSignatureImpact", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character },
            parameterName,
            newName
        }, ct);
        if (raw.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return raw.Deserialize<LspChangeSignatureImpactResult>(JsonOptions);
    }

    public async Task<LspWorkspaceEdit?> RequestRenameAsync(string filePath, int line, int character, string newName, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return null;
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/rename", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character },
            newName
        }, ct);

        return ParseWorkspaceEdit(raw);
    }

    public async Task<IReadOnlyList<LspDocumentSymbol>> RequestDocumentSymbolsAsync(string filePath, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/documentSymbol", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) }
        }, ct);

        if (raw.ValueKind != JsonValueKind.Array) return [];
        var list = new List<LspDocumentSymbol>();
        foreach (var item in raw.EnumerateArray())
        {
            if (item.TryGetProperty("selectionRange", out _))
            {
                var sym = item.Deserialize<LspDocumentSymbol>(JsonOptions);
                if (sym is not null) list.Add(sym);
            }
            else if (item.TryGetProperty("location", out var loc) && loc.TryGetProperty("range", out var r))
            {
                var range = r.Deserialize<LspRange>(JsonOptions);
                if (range is not null)
                {
                    list.Add(new LspDocumentSymbol(
                        item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                        null,
                        item.TryGetProperty("kind", out var k) ? k.GetInt32() : 1,
                        range,
                        range));
                }
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<LspWorkspaceSymbol>> RequestWorkspaceSymbolsAsync(string query, CancellationToken ct = default)
    {
        var raw = await SendRequestAsync<JsonElement>("workspace/symbol", new { query }, ct);
        if (raw.ValueKind != JsonValueKind.Array) return [];

        var results = new List<LspWorkspaceSymbol>();
        foreach (var item in raw.EnumerateArray())
        {
            if (!item.TryGetProperty("location", out var locEl)) continue;
            var loc = locEl.Deserialize<LspLocation>(JsonOptions);
            if (loc is null) continue;
            results.Add(new LspWorkspaceSymbol(
                item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                item.TryGetProperty("kind", out var k) ? k.GetInt32() : 1,
                item.TryGetProperty("containerName", out var c) ? c.GetString() : null,
                loc));
        }

        return results;
    }

    public async Task<IReadOnlyList<LspTextEdit>> RequestFormattingAsync(string filePath, int tabSize = 4, bool insertSpaces = true, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/formatting", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            options = new { tabSize, insertSpaces }
        }, ct);

        return raw.ValueKind == JsonValueKind.Array
            ? raw.Deserialize<List<LspTextEdit>>(JsonOptions) ?? []
            : [];
    }

    public async Task<IReadOnlyList<LspTextEdit>> RequestRangeFormattingAsync(
        string filePath,
        LspRange range,
        int tabSize = 4,
        bool insertSpaces = true,
        CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/rangeFormatting", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            range,
            options = new { tabSize, insertSpaces }
        }, ct);

        return raw.ValueKind == JsonValueKind.Array
            ? raw.Deserialize<List<LspTextEdit>>(JsonOptions) ?? []
            : [];
    }

    public async Task<IReadOnlyList<LspCodeAction>> RequestCodeActionsAsync(
        string filePath,
        LspRange range,
        IReadOnlyList<LspDiagnostic> diagnostics,
        CancellationToken ct = default,
        IReadOnlyList<string>? only = null)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/codeAction", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            range,
            context = new { diagnostics, only }
        }, ct);

        if (raw.ValueKind != JsonValueKind.Array) return [];
        var list = new List<LspCodeAction>();
        foreach (var item in raw.EnumerateArray())
        {
            var title = item.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            var kind = item.TryGetProperty("kind", out var k) ? k.GetString() : null;
            var edit = item.TryGetProperty("edit", out var e) ? ParseWorkspaceEdit(e) : null;
            var disabledReason = item.TryGetProperty("disabled", out var disabled) &&
                                 disabled.ValueKind == JsonValueKind.Object &&
                                 disabled.TryGetProperty("reason", out var reason)
                ? reason.GetString()
                : null;
            var isPreferred = item.TryGetProperty("isPreferred", out var preferred) &&
                              preferred.ValueKind == JsonValueKind.True;
            if (!string.IsNullOrEmpty(title))
            {
                list.Add(new LspCodeAction(title, kind, edit, disabledReason, isPreferred));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<LspFoldingRange>> RequestFoldingRangesAsync(string filePath, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/foldingRange", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) }
        }, ct);

        return raw.ValueKind == JsonValueKind.Array
            ? raw.Deserialize<List<LspFoldingRange>>(JsonOptions) ?? []
            : [];
    }

    public async Task<IReadOnlyList<LspDocumentHighlight>> RequestDocumentHighlightsAsync(string filePath, int line, int character, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/documentHighlight", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character }
        }, ct);

        return raw.ValueKind == JsonValueKind.Array
            ? raw.Deserialize<List<LspDocumentHighlight>>(JsonOptions) ?? []
            : [];
    }

    public async Task<IReadOnlyList<LspSemanticToken>> RequestSemanticTokensAsync(string filePath, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath) || SemanticTokenTypes.Count == 0)
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/semanticTokens/full", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) }
        }, ct);
        if (raw.ValueKind != JsonValueKind.Object ||
            !raw.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var values = data.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Number)
            .Select(v => v.GetInt32()).ToArray();
        var tokens = new List<LspSemanticToken>();
        var line = 0;
        var character = 0;
        for (var i = 0; i + 4 < values.Length; i += 5)
        {
            var deltaLine = values[i];
            var deltaStart = values[i + 1];
            if (i == 0)
            {
                line = deltaLine;
                character = deltaStart;
            }
            else if (deltaLine == 0)
            {
                character += deltaStart;
            }
            else
            {
                line += deltaLine;
                character = deltaStart;
            }

            var tokenType = values[i + 3];
            var modifierBits = values[i + 4];
            var modifierNames = SemanticTokenModifiers
                .Where((_, index) => index < 31 && (modifierBits & (1 << index)) != 0)
                .ToArray();
            tokens.Add(new LspSemanticToken(
                line,
                character,
                values[i + 2],
                tokenType,
                modifierBits)
            {
                TypeName = tokenType >= 0 && tokenType < SemanticTokenTypes.Count
                    ? SemanticTokenTypes[tokenType]
                    : null,
                ModifierNames = modifierNames
            });
        }

        return tokens;
    }

    public async Task<IReadOnlyList<LspDocumentLink>> RequestDocumentLinksAsync(string filePath, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/documentLink", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) }
        }, ct);

        return raw.ValueKind == JsonValueKind.Array
            ? raw.Deserialize<List<LspDocumentLink>>(JsonOptions) ?? []
            : [];
    }

    public async Task<IReadOnlyList<LspCodeLens>> RequestCodeLensAsync(string filePath, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/codeLens", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) }
        }, ct);

        if (raw.ValueKind != JsonValueKind.Array) return [];
        var list = new List<LspCodeLens>();
        foreach (var item in raw.EnumerateArray())
        {
            var range = item.TryGetProperty("range", out var r) ? r.Deserialize<LspRange>(JsonOptions) : null;
            string? title = null;
            string? commandName = null;
            JsonElement? arguments = null;
            if (item.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.Object)
            {
                if (cmd.TryGetProperty("title", out var t)) title = t.GetString();
                if (cmd.TryGetProperty("command", out var c)) commandName = c.GetString();
                if (cmd.TryGetProperty("arguments", out var args)) arguments = args.Clone();
            }

            if (range is not null)
            {
                list.Add(new LspCodeLens(range, title, commandName, arguments));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<LspInlayHint>> RequestInlayHintsAsync(string filePath, LspRange range, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/inlayHint", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            range
        }, ct);

        if (raw.ValueKind != JsonValueKind.Array) return [];
        var list = new List<LspInlayHint>();
        foreach (var item in raw.EnumerateArray())
        {
            var pos = item.TryGetProperty("position", out var p) ? p.Deserialize<LspPosition>(JsonOptions) : null;
            if (pos is null) continue;
            string label = "";
            if (item.TryGetProperty("label", out var l))
            {
                label = l.ValueKind == JsonValueKind.String
                    ? l.GetString() ?? ""
                    : l.ValueKind == JsonValueKind.Array
                        ? string.Concat(l.EnumerateArray().Select(part => part.TryGetProperty("value", out var v) ? v.GetString() : ""))
                        : "";
            }

            int? kind = item.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.Number ? k.GetInt32() : null;
            list.Add(new LspInlayHint(pos, label, kind));
        }

        return list;
    }

    public async Task<IReadOnlyList<LspInlineValue>> RequestInlineValuesAsync(
        string filePath,
        LspRange range,
        LspRange stoppedLocation,
        int frameId = 0,
        CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/inlineValue", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            range,
            context = new { frameId, stoppedLocation }
        }, ct);

        if (raw.ValueKind != JsonValueKind.Array) return [];
        var list = new List<LspInlineValue>();
        foreach (var item in raw.EnumerateArray())
        {
            var r = item.TryGetProperty("range", out var re) ? re.Deserialize<LspRange>(JsonOptions) : null;
            var hasText = item.TryGetProperty("text", out var te);
            var text = hasText ? te.GetString()
                : item.TryGetProperty("variableName", out var ve) ? ve.GetString()
                : null;
            if (r is not null && !string.IsNullOrEmpty(text))
            {
                // 只有 InlineValueText 来自运行期快照；VariableLookup/EvaluatableExpression 交给宿主 DAP。
                list.Add(new LspInlineValue(r, text, hasText));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<LspRange>> RequestSelectionRangesAsync(string filePath, int line, int character, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/selectionRange", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            positions = new[] { new { line, character } }
        }, ct);

        var ranges = new List<LspRange>();
        if (raw.ValueKind == JsonValueKind.Array && raw.GetArrayLength() > 0)
        {
            var current = raw[0];
            while (current.ValueKind == JsonValueKind.Object)
            {
                if (current.TryGetProperty("range", out var r))
                {
                    var range = r.Deserialize<LspRange>(JsonOptions);
                    if (range is not null) ranges.Add(range);
                }

                if (!current.TryGetProperty("parent", out var parent) || parent.ValueKind != JsonValueKind.Object)
                {
                    break;
                }

                current = parent;
            }
        }

        return ranges;
    }

    public async Task<IReadOnlyList<LspHierarchyItem>> RequestCallHierarchyAsync(string filePath, int line, int character, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/prepareCallHierarchy", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character }
        }, ct);

        return ParseHierarchyItems(raw);
    }

    public async Task<IReadOnlyList<LspCallHierarchyEdge>> RequestIncomingCallEdgesAsync(LspHierarchyItem item, CancellationToken ct = default)
        => await RequestCallEdgesAsync(item, "callHierarchy/incomingCalls", "from", ct);

    public async Task<IReadOnlyList<LspCallHierarchyEdge>> RequestOutgoingCallEdgesAsync(LspHierarchyItem item, CancellationToken ct = default)
        => await RequestCallEdgesAsync(item, "callHierarchy/outgoingCalls", "to", ct);

    private async Task<IReadOnlyList<LspCallHierarchyEdge>> RequestCallEdgesAsync(
        LspHierarchyItem item,
        string method,
        string sideProperty,
        CancellationToken ct)
    {
        if (!IsSyncableDocument(FromDocumentUri(item.Uri)))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>(method, new { item = item.RawItem }, ct);
        if (raw.ValueKind != JsonValueKind.Array) return [];
        var edges = new List<LspCallHierarchyEdge>();
        foreach (var call in raw.EnumerateArray())
        {
            if (!call.TryGetProperty(sideProperty, out var sideEl)) continue;
            var items = ParseHierarchyItems(sideEl);
            if (items.Count == 0) continue;
            var ranges = new List<LspRange>();
            if (call.TryGetProperty("fromRanges", out var rangesEl) && rangesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var rangeEl in rangesEl.EnumerateArray())
                {
                    var range = rangeEl.Deserialize<LspRange>(JsonOptions);
                    if (range is not null) ranges.Add(range);
                }
            }

            edges.Add(new LspCallHierarchyEdge(items[0], ranges));
        }

        return edges;
    }

    public async Task<IReadOnlyList<LspHierarchyItem>> RequestIncomingCallsAsync(LspHierarchyItem item, CancellationToken ct = default)
        => [.. (await RequestIncomingCallEdgesAsync(item, ct)).Select(edge => edge.Item)];

    public async Task<IReadOnlyList<LspHierarchyItem>> RequestOutgoingCallsAsync(LspHierarchyItem item, CancellationToken ct = default)
        => [.. (await RequestOutgoingCallEdgesAsync(item, ct)).Select(edge => edge.Item)];

    public async Task<IReadOnlyList<LspHierarchyItem>> RequestTypeHierarchyAsync(string filePath, int line, int character, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(filePath))
        {
            return [];
        }

        var raw = await SendRequestAsync<JsonElement>("textDocument/prepareTypeHierarchy", new
        {
            textDocument = new { uri = ToDocumentUri(filePath) },
            position = new { line, character }
        }, ct);

        return ParseHierarchyItems(raw);
    }

    public async Task<IReadOnlyList<LspHierarchyItem>> RequestSupertypesAsync(LspHierarchyItem item, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(FromDocumentUri(item.Uri))) return [];
        var raw = await SendRequestAsync<JsonElement>("typeHierarchy/supertypes", new { item = item.RawItem }, ct);
        return ParseHierarchyItems(raw);
    }

    public async Task<IReadOnlyList<LspHierarchyItem>> RequestSubtypesAsync(LspHierarchyItem item, CancellationToken ct = default)
    {
        if (!IsSyncableDocument(FromDocumentUri(item.Uri))) return [];
        var raw = await SendRequestAsync<JsonElement>("typeHierarchy/subtypes", new { item = item.RawItem }, ct);
        return ParseHierarchyItems(raw);
    }

    public static string ToDocumentUri(string path)
    {
        if (path.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return new Uri(DocumentPathConverter.NormalizeLocalPath(Path.GetFullPath(path))).AbsoluteUri;
    }

    public static string FromDocumentUri(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile)
        {
            return DocumentPathConverter.NormalizeLocalPath(parsed.LocalPath);
        }

        return uri;
    }

    private async Task<T?> SendRequestAsync<T>(string method, object? parameters, CancellationToken ct)
    {
        await FlushDocumentSyncAsync(ct).ConfigureAwait(false);
        var proc = _process ?? throw new InvalidOperationException("LSP 客户端未启动。");
        var element = await SendRequestRawAsync(proc, method, parameters, ct);
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return default;
        }

        if (typeof(T) == typeof(JsonElement))
        {
            return (T)(object)element;
        }

        return element.Deserialize<T>(JsonOptions);
    }

    private async Task<JsonElement> SendRequestRawAsync(Process proc, string method, object? parameters, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        using var reg = ct.Register(() =>
        {
            if (_pending.TryRemove(id, out var pendingTcs))
            {
                pendingTcs.TrySetCanceled(ct);
                _ = SendCancelNotificationAsync(proc, id);
            }
        });

        var payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            method,
            @params = parameters
        }, JsonOptions);

        if (TraceEnabled) TraceMessage?.Invoke($"[LSP ->] {method} (#{id})");
        await WriteMessageAsync(proc.StandardInput.BaseStream, payload, ct);
        return await tcs.Task;
    }

    private async Task SendCancelNotificationAsync(Process proc, int requestId)
    {
        try
        {
            if (proc.HasExited) return;
            var payload = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "$/cancelRequest",
                @params = new { id = requestId }
            }, JsonOptions);
            if (TraceEnabled) TraceMessage?.Invoke($"[LSP ->] $/cancelRequest (#{requestId})");
            await WriteMessageAsync(proc.StandardInput.BaseStream, payload, CancellationToken.None);
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            // 取消通知是最佳努力，请求本身已经以取消结束。
        }
    }

    private Task SendNotificationAsync(string method, object? parameters, CancellationToken ct)
    {
        if (_process is not { HasExited: false } proc)
        {
            return Task.CompletedTask;
        }

        return SendNotificationRawAsync(proc, method, parameters, ct);
    }

    private async Task SendNotificationRawAsync(Process proc, string method, object? parameters, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            method,
            @params = parameters
        }, JsonOptions);

        if (TraceEnabled) TraceMessage?.Invoke($"[LSP ->] {method} (notify)");
        await WriteMessageAsync(proc.StandardInput.BaseStream, payload, ct);
    }

    private async Task WriteMessageAsync(Stream stream, string json, CancellationToken ct)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(json);
        var headerBytes = Encoding.ASCII.GetBytes($"Content-Length: {bodyBytes.Length}\r\n\r\n");

        await _writeLock.WaitAsync(ct);
        try
        {
            await stream.WriteAsync(headerBytes, ct);
            await stream.WriteAsync(bodyBytes, ct);
            await stream.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var contentLength = await ReadHeadersAsync(stream, ct);
                if (contentLength <= 0)
                {
                    break;
                }

                var buffer = new byte[contentLength];
                int read = 0;
                while (read < contentLength)
                {
                    var n = await stream.ReadAsync(buffer.AsMemory(read, contentLength - read), ct);
                    if (n == 0) return;
                    read += n;
                }

                using var doc = JsonDocument.Parse(buffer);
                HandleIncomingMessage(doc.RootElement);
            }
        }
        catch (OperationCanceledException caughtException) { Trace.TraceWarning("{0}", caughtException); }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            ServerErrorReceived?.Invoke($"LSP 读取循环异常：{ex.Message}");
        }
    }

    private void HandleIncomingMessage(JsonElement root)
    {
        if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number &&
            !root.TryGetProperty("method", out _))
        {
            var id = idEl.GetInt32();
            if (_pending.TryRemove(id, out var tcs))
            {
                if (root.TryGetProperty("error", out var err))
                {
                    var msg = err.TryGetProperty("message", out var m) ? m.GetString() : err.GetRawText();
                    tcs.TrySetException(new InvalidOperationException($"LSP Error: {msg}"));
                }
                else if (root.TryGetProperty("result", out var res))
                {
                    tcs.TrySetResult(res.Clone());
                }
                else
                {
                    tcs.TrySetResult(default);
                }
            }

            return;
        }

        if (root.TryGetProperty("method", out var methodEl))
        {
            var method = methodEl.GetString();
            if (TraceEnabled) TraceMessage?.Invoke($"[LSP <-] {method}");

            if (method == "textDocument/publishDiagnostics" && root.TryGetProperty("params", out var p))
            {
                var diagParams = p.Deserialize<LspPublishDiagnosticsParams>(JsonOptions);
                if (diagParams is not null)
                {
                    DiagnosticsReceived?.Invoke(diagParams with { Uri = DocumentPathConverter.NormalizeServerUri(diagParams.Uri) });
                }
            }
            else if (method == "old8lang/inspectProject/progress" && root.TryGetProperty("params", out var progressParams))
            {
                var progress = progressParams.Deserialize<LspProjectInspectionProgress>(JsonOptions);
                if (progress is not null)
                {
                    ProjectInspectionProgressReceived?.Invoke(progress);
                }
            }
            else if (method == "window/logMessage" && root.TryGetProperty("params", out var lp) &&
                     lp.TryGetProperty("message", out var lm))
            {
                TraceMessage?.Invoke($"[LSP log] {lm.GetString()}");
            }
        }
    }

    private static async Task<int> ReadHeadersAsync(Stream stream, CancellationToken ct)
    {
        var headerBuffer = new List<byte>(128);
        var single = new byte[1];
        int contentLength = -1;

        while (true)
        {
            var n = await stream.ReadAsync(single, ct);
            if (n == 0) return -1;
            headerBuffer.Add(single[0]);

            int count = headerBuffer.Count;
            if (count >= 4 &&
                headerBuffer[count - 4] == '\r' &&
                headerBuffer[count - 3] == '\n' &&
                headerBuffer[count - 2] == '\r' &&
                headerBuffer[count - 1] == '\n')
            {
                var headerText = Encoding.ASCII.GetString([.. headerBuffer]);
                foreach (var line in headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (int.TryParse(line["Content-Length:".Length..].Trim(), out var len))
                        {
                            contentLength = len;
                        }
                    }
                }

                return contentLength;
            }
        }
    }

    private async Task PumpStderrAsync(Process proc)
    {
        try
        {
            while (!proc.HasExited)
            {
                var line = await proc.StandardError.ReadLineAsync();
                if (line is null) break;
                ServerErrorReceived?.Invoke(line);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException or ObjectDisposedException or JsonException or System.Net.Sockets.SocketException or HttpRequestException or InvalidOperationException or ArgumentException) { Trace.TraceWarning("{0}", caughtException); }
    }

    private void FailAllPending(Exception ex)
    {
        foreach (var kv in _pending)
        {
            if (_pending.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetException(ex);
            }
        }
    }

    private static IReadOnlyList<LspLocation> ParseLocations(JsonElement raw)
    {
        if (raw.ValueKind == JsonValueKind.Object)
        {
            var single = raw.Deserialize<LspLocation>(JsonOptions);
            return single is not null ? [single] : [];
        }

        if (raw.ValueKind == JsonValueKind.Array)
        {
            var list = new List<LspLocation>();
            foreach (var item in raw.EnumerateArray())
            {
                if (item.TryGetProperty("targetUri", out var targetUri) &&
                    item.TryGetProperty("targetSelectionRange", out var targetRange))
                {
                    var range = targetRange.Deserialize<LspRange>(JsonOptions);
                    if (range is not null)
                    {
                        list.Add(new LspLocation(targetUri.GetString() ?? "", range));
                    }
                }
                else
                {
                    var loc = item.Deserialize<LspLocation>(JsonOptions);
                    if (loc is not null) list.Add(loc);
                }
            }

            return list;
        }

        return [];
    }

    /// <summary>
    /// 解析 WorkspaceEdit：保留 documentChanges 中的目标版本，缺少时兼容 changes；
    /// 包含不支持的资源操作或畸形字段时整体返回 null，避免部分应用。
    /// </summary>
    public static LspWorkspaceEdit? ParseWorkspaceEdit(JsonElement raw)
    {
        try
        {
            if (raw.ValueKind != JsonValueKind.Object) return null;
            var map = new Dictionary<string, IReadOnlyList<LspTextEdit>>(StringComparer.Ordinal);

            if (raw.TryGetProperty("changes", out var changes) &&
                changes.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                if (changes.ValueKind != JsonValueKind.Object) return null;
                foreach (var prop in changes.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Array) return null;
                    var edits = prop.Value.Deserialize<List<LspTextEdit>>(JsonOptions);
                    if (edits is null) return null;
                    map[prop.Name] = edits;
                }
            }

            List<LspTextDocumentEdit>? documentChanges = null;
            if (raw.TryGetProperty("documentChanges", out var docChanges) &&
                docChanges.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                if (docChanges.ValueKind != JsonValueKind.Array) return null;
                documentChanges = [];
                foreach (var dc in docChanges.EnumerateArray())
                {
                    if (dc.ValueKind != JsonValueKind.Object ||
                        !dc.TryGetProperty("textDocument", out var td) ||
                        td.ValueKind != JsonValueKind.Object ||
                        !td.TryGetProperty("uri", out var uriEl) ||
                        uriEl.ValueKind != JsonValueKind.String ||
                        !dc.TryGetProperty("edits", out var editsEl) ||
                        editsEl.ValueKind != JsonValueKind.Array)
                    {
                        // create/rename/delete 等资源操作无法按文本编辑验证，整体拒绝。
                        return null;
                    }

                    var uri = uriEl.GetString();
                    if (string.IsNullOrWhiteSpace(uri)) return null;

                    int? version = null;
                    if (td.TryGetProperty("version", out var versionEl))
                    {
                        if (versionEl.ValueKind == JsonValueKind.Number && versionEl.TryGetInt32(out var parsedVersion))
                        {
                            version = parsedVersion;
                        }
                        else if (versionEl.ValueKind != JsonValueKind.Null)
                        {
                            return null;
                        }
                    }

                    var edits = editsEl.Deserialize<List<LspTextEdit>>(JsonOptions);
                    if (edits is null) return null;
                    documentChanges.Add(new LspTextDocumentEdit(uri, version, edits));
                }

                if (documentChanges.Count == 0)
                {
                    documentChanges = null;
                }
            }

            if (documentChanges is { Count: > 0 })
            {
                return new LspWorkspaceEdit(map, documentChanges);
            }

            return map.Count > 0 ? new LspWorkspaceEdit(map) : null;
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return null;
        }
    }

    private static IReadOnlyList<LspHierarchyItem> ParseHierarchyItems(JsonElement raw)
    {
        var list = new List<LspHierarchyItem>();
        void AddOne(JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.Object) return;
            var range = el.TryGetProperty("range", out var r) ? r.Deserialize<LspRange>(JsonOptions) : null;
            var sel = el.TryGetProperty("selectionRange", out var s) ? s.Deserialize<LspRange>(JsonOptions) : range;
            if (range is null || sel is null) return;
            list.Add(new LspHierarchyItem(
                el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                el.TryGetProperty("kind", out var k) ? k.GetInt32() : 1,
                el.TryGetProperty("uri", out var u) ? u.GetString() ?? "" : "",
                range,
                sel,
                el.Clone(),
                el.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null));
        }

        if (raw.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in raw.EnumerateArray()) AddOne(el);
        }
        else if (raw.ValueKind == JsonValueKind.Object)
        {
            AddOne(raw);
        }

        return list;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _writeLock.Dispose();
    }
}
