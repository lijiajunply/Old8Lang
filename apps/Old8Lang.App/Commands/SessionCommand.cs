using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.App.Commands;

/// <summary>
/// 持久解释会话：从标准输入逐行读取 JSON 请求，在同一个 <see cref="LangInterpreter"/> 实例中增量执行片段，
/// 通过标准输出发送版本化 JSON 事件。用户输出由自定义 OutputProvider 转为事件，避免污染协议通道。
/// </summary>
public sealed class SessionCommand : ICommand
{
    public string Name => "session";
    public string Description => "启动持久解释会话（JSON lines stdin/stdout 协议，保留变量与定义）";
    public string Help =>
        "使用: Old8Lang.App session\n" +
        "  协议版本 1：stdin 每行一个 JSON 请求\n" +
        "    {\"id\":\"1\",\"type\":\"execute\",\"code\":\"...\",\"source\":\"/abs/file.old8\",\"lineOffset\":0}\n" +
        "    {\"id\":\"2\",\"type\":\"stdin\",\"data\":\"文本\"}\n" +
        "    {\"id\":\"3\",\"type\":\"reset\"}\n" +
        "    {\"id\":\"4\",\"type\":\"cancel\"}（取消运行中片段，保留会话）\n" +
        "    {\"id\":\"5\",\"type\":\"exit\"}\n" +
        "  stdout 每行一个 JSON 事件（protocolVersion/kind/id/...）。";

    public int Execute(string[] args)
    {
        var session = new InterpreterSessionProcess(
            Console.In,
            new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });

        try
        {
            return session.Run();
        }
        finally
        {
            session.Dispose();
        }
    }
}

/// <summary>协议事件。</summary>
public sealed class SessionEvent
{
    [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; set; } = 1;
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("stream")] public string? Stream { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("line")] public int? Line { get; set; }
    [JsonPropertyName("column")] public int? Column { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("prompt")] public string? Prompt { get; set; }
    [JsonPropertyName("resetCount")] public int? ResetCount { get; set; }
}

/// <summary>JSON lines 解释会话核心。</summary>
public sealed class InterpreterSessionProcess : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly System.Text.RegularExpressions.Regex AnsiPattern =
        new("\u001b\\[[0-9;]*[A-Za-z]", System.Text.RegularExpressions.RegexOptions.Compiled);

    private readonly TextReader _input;
    private readonly TextWriter _output;
    private LangInterpreter _interpreter;
    private string? _currentId;
    private string _currentSource = "";
    private int _currentLineOffset;
    private int _resetCount;
    private readonly ConcurrentQueue<SessionExecuteRequest> _commands = [];
    private readonly BlockingCollection<string> _stdinQueue = [];
    private readonly SemaphoreSlim _commandSignal = new(0);
    private readonly object _emitLock = new();
    private Thread? _workerThread;
    private string? _pendingPrompt;
    private volatile bool _inputEnded;
    private volatile bool _hasActiveExecution;
    private bool _disposed;

    public InterpreterSessionProcess(TextReader input, TextWriter output)
    {
        _input = input;
        _output = output;
        _interpreter = CreateInterpreter();
    }

    private LangInterpreter CreateInterpreter()
    {
        var interpreter = new LangInterpreter(StandardLibraryRegistry.DefaultCatalog)
        {
            OutputProvider = new SessionOutputProvider(this)
        };
        return interpreter;
    }

    public int Run()
    {
        _workerThread = new Thread(ProcessCommands)
        {
            Name = "Old8Lang-Session-Executor",
            IsBackground = false
        };
        _workerThread.Start();

        var exitQueued = false;
        string? line;
        while ((line = _input.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            SessionExecuteRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<SessionExecuteRequest>(line);
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
                Emit(new SessionEvent
                {
                    Kind = "result",
                    Status = "error",
                    Error = $"无效的会话请求 JSON：{ex.Message}"
                });
                continue;
            }

            if (request == null || string.IsNullOrWhiteSpace(request.Type))
            {
                Emit(new SessionEvent { Kind = "result", Id = request?.Id, Status = "error", Error = "缺少 type 字段" });
                continue;
            }

            switch (request.Type)
            {
                case "stdin":
                    _stdinQueue.Add(request.Data ?? string.Empty);
                    break;
                case "cancel":
                    if (_hasActiveExecution)
                    {
                        ExecutionCancellation.Request();
                    }

                    Emit(new SessionEvent { Kind = "result", Id = request.Id, Status = "ok" });
                    break;
                case "exit":
                    if (_hasActiveExecution)
                    {
                        ExecutionCancellation.Request();
                    }

                    Enqueue(request);
                    exitQueued = true;
                    break;
                default:
                    if (string.Equals(request.Type, "execute", StringComparison.Ordinal))
                    {
                        _hasActiveExecution = true;
                    }

                    Enqueue(request);
                    break;
            }

            if (exitQueued)
            {
                break;
            }
        }

        _inputEnded = true;
        if (_hasActiveExecution)
        {
            ExecutionCancellation.Request();
        }

        if (!exitQueued)
        {
            Enqueue(new SessionExecuteRequest { Type = "exit" });
        }

        _workerThread.Join();
        return 0;
    }

    private void Enqueue(SessionExecuteRequest request)
    {
        _commands.Enqueue(request);
        _commandSignal.Release();
    }

    private void ProcessCommands()
    {
        while (true)
        {
            _commandSignal.Wait();
            if (!_commands.TryDequeue(out var request))
            {
                continue;
            }

            switch (request.Type)
            {
                case "execute":
                    ExecuteSnippet(request);
                    break;
                case "reset":
                    Reset(request);
                    break;
                case "ping":
                    Emit(new SessionEvent { Kind = "result", Id = request.Id, Status = "ok" });
                    break;
                case "exit":
                    Emit(new SessionEvent { Kind = "result", Id = request.Id, Status = "ok" });
                    return;
                default:
                    Emit(new SessionEvent
                    {
                        Kind = "result",
                        Id = request.Id,
                        Status = "error",
                        Error = $"未知的会话请求类型 '{request.Type}'"
                    });
                    break;
            }
        }
    }

    private void Reset(SessionExecuteRequest request)
    {
        ExecutionCancellation.Reset();
        _interpreter = CreateInterpreter();
        _resetCount++;
        Emit(new SessionEvent
        {
            Kind = "result",
            Id = request.Id,
            Status = "ok",
            ResetCount = _resetCount
        });
    }

    private void ExecuteSnippet(SessionExecuteRequest request)
    {
        _currentId = request.Id;
        _currentSource = request.Source ?? "";
        _currentLineOffset = Math.Max(0, request.LineOffset);

        try
        {
            var ast = _interpreter.Build(request.Code ?? "", string.IsNullOrWhiteSpace(_currentSource) ? null : _currentSource);
            ExecutionModeDispatcher.Execute(ast, _interpreter.Manager);
            Emit(new SessionEvent
            {
                Kind = "result",
                Id = request.Id,
                Status = "ok",
                Source = string.IsNullOrWhiteSpace(_currentSource) ? null : _currentSource
            });
        }
        catch (OperationCanceledException)
        {
            EmitCancelled(request);
        }
        catch (Old8Exception) when (ExecutionCancellation.IsRequested)
        {
            EmitCancelled(request);
        }
        catch (Old8Exception ex)
        {
            var adjustedLine = ex.Position.Line is > 0 and < 100000
                ? ex.Position.Line + _currentLineOffset
                : ex.Position.Line;
            Emit(new SessionEvent
            {
                Kind = "result",
                Id = request.Id,
                Status = "error",
                Error = AnsiPattern.Replace(ex.Message, string.Empty),
                Line = adjustedLine > 0 ? adjustedLine : null,
                Column = ex.Position.Line > 0 ? ex.Position.Column : null,
                Source = string.IsNullOrWhiteSpace(_currentSource) ? null : _currentSource
            });
        }
        catch (Exception ex) when (ExecutionCancellation.IsRequested && ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            EmitCancelled(request);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) {
            Emit(new SessionEvent
            {
                Kind = "result",
                Id = request.Id,
                Status = "error",
                Error = AnsiPattern.Replace(ex.Message, string.Empty),
                Source = string.IsNullOrWhiteSpace(_currentSource) ? null : _currentSource
            });
        }
        finally
        {
            ExecutionCancellation.Reset();
            _currentId = null;
            _hasActiveExecution = false;
        }
    }

    private void EmitCancelled(SessionExecuteRequest request)
    {
        Emit(new SessionEvent
        {
            Kind = "result",
            Id = request.Id,
            Status = "cancelled",
            Error = "执行已取消",
            Source = string.IsNullOrWhiteSpace(_currentSource) ? null : _currentSource
        });
    }

    internal void EmitOutput(string text, string stream)
    {
        if (text.Length == 0)
        {
            return;
        }

        Emit(new SessionEvent
        {
            Kind = "output",
            Id = _currentId,
            Stream = stream,
            Text = text
        });
    }

    internal string ReadInputLine()
    {
        Emit(new SessionEvent
        {
            Kind = "input",
            Id = _currentId,
            Prompt = _pendingPrompt
        });
        _pendingPrompt = null;

        while (true)
        {
            if (ExecutionCancellation.IsRequested)
            {
                throw new OperationCanceledException("执行已取消");
            }

            if (_stdinQueue.TryTake(out var value, 50))
            {
                return value;
            }

            if (_inputEnded)
            {
                return string.Empty;
            }
        }
    }

    private void Emit(SessionEvent @event)
    {
        lock (_emitLock)
        {
            _output.WriteLine(JsonSerializer.Serialize(@event, JsonOptions));
            _output.Flush();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ExecutionCancellation.Reset();
        TestRunnerFilterCleanup();
    }

    private static void TestRunnerFilterCleanup()
    {
        AST.Expression.StaticValues.TestRunner.Filter = null;
        AST.Expression.StaticValues.TestRunner.TestRegistered = null;
        AST.Expression.StaticValues.TestRunner.TestCompleted = null;
    }

    private sealed class SessionOutputProvider(InterpreterSessionProcess session) : AbsOutputProvider
    {
        public override void WriteLine(string? text) => session.EmitOutput((text ?? string.Empty) + "\n", "stdout");
        public override void Write(string text) => session.EmitOutput(text, "stdout");
        public override void Error(string text) => session.EmitOutput(text + "\n", "stderr");

        public override string ReadLine() => session.ReadInputLine();

        public override void Clear() => session.EmitOutput("\u001b[2J\u001b[H", "stdout");
    }
}

public sealed class SessionExecuteRequest
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("code")] public string? Code { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("lineOffset")] public int LineOffset { get; set; }
    [JsonPropertyName("data")] public string? Data { get; set; }
}
