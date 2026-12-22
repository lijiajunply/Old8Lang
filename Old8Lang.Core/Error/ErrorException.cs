using System.Globalization;
namespace Old8Lang.Error;

/// <summary>
/// 调用栈帧信息
/// </summary>
public class CallStackFrame
{
    /// <summary>
    /// 函数名称
    /// </summary>
    public string FunctionName { get; set; }
    
    /// <summary>
    /// 源代码位置
    /// </summary>
    public SourcePosition Position { get; set; }

    /// <summary>所属类名；语言层未知时为 null。</summary>
    public string? ClassName { get; set; }

    /// <summary>所属模块名；语言层未知时为 null。</summary>
    public string? ModuleName { get; set; }

    /// <summary>该帧是否为语言异步边界。</summary>
    public bool IsAsync { get; set; }

    /// <summary>该帧是否为运行时桥接/反射辅助帧（不进语言可见调用栈）。</summary>
    public bool IsInternal { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="functionName">函数名称</param>
    /// <param name="position">源代码位置</param>
    public CallStackFrame(string functionName, SourcePosition position)
    {
        FunctionName = functionName;
        Position = position;
    }
    
    public override string ToString()
    {
        return $"{FunctionName} at {Position}";
    }
}

/// <summary>
/// Old8语言错误的基类
/// </summary>
public class Old8Exception : Exception
{
    private static readonly AsyncLocal<ISourceContextProvider?> CurrentSourceContextProviderSlot = new();

    /// <summary>
    /// 当前解释器实例，用于获取源代码上下文（按异步流隔离，避免并行编译/测试互相污染）
    /// </summary>
    public static ISourceContextProvider? CurrentSourceContextProvider
    {
        get => CurrentSourceContextProviderSlot.Value;
        set => CurrentSourceContextProviderSlot.Value = value;
    }

    /// <summary>
    /// 错误代码
    /// </summary>
    public string ErrorCode { get; }

    /// <summary>
    /// 源代码位置信息
    /// </summary>
    public SourcePosition Position { get; }

    /// <summary>
    /// 错误建议
    /// </summary>
    public string? Suggestion { get; }

    /// <summary>
    /// AST节点
    /// </summary>
    public ISourceLocated? Node { get; }

    /// <summary>
    /// 源代码上下文
    /// </summary>
    public string[]? SourceContext { get; }

    /// <summary>
    /// 源代码上下文窗口中第一行的真实行号（从1开始），0 表示未知
    /// </summary>
    public int SourceContextStartLine { get; }

    /// <summary>
    /// 错误发生时间戳
    /// </summary>
    public DateTime Timestamp { get; }

    /// <summary>
    /// 请求ID，用于跟踪分布式系统中的请求
    /// </summary>
    public Guid RequestId { get; }
    
    /// <summary>
    /// Old8Lang调用栈
    /// </summary>
    public List<CallStackFrame> CallStack { get; set; }

    /// <summary>
    /// 原始错误消息（不包含格式化信息）
    /// </summary>
    public string OriginalMessage { get; }

    /// <summary>
    /// 友好的错误消息（用于字符串拼接和显示）
    /// </summary>
    public virtual string FriendlyMessage => OriginalMessage.Split('\n')[0];
    
    /// <summary>
    /// 变量状态信息
    /// </summary>
    public Dictionary<string, string> VariableStates { get; set; }
    
    /// <summary>
    /// 不可变调用栈链表节点：配合 <see cref="AsyncLocal{T}"/> 实现零锁写时分支，
    /// 子线程 / 并发 async 任务继承父调用栈前缀但绝不会共享可变 List 实例。
    /// </summary>
    private sealed class CallStackNode(CallStackFrame frame, CallStackNode? previous, int count)
    {
        public CallStackFrame Frame { get; } = frame;
        public CallStackNode? Previous { get; } = previous;
        public int Count { get; } = count;
    }

    private sealed class ExternalFrameProviderScope(Func<IReadOnlyList<CallStackFrame>>? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _externalFrameProvider.Value = previous;
        }
    }

    /// <summary>
    /// 使用 AsyncLocal 存放不可变调用栈链头，确保每个异步/多线程上下文写时完全隔离
    /// </summary>
    private static readonly AsyncLocal<CallStackNode?> _asyncCallStack = new();

    /// <summary>
    /// 外部执行器（如 VM）按需提供当前活动调用帧的惰性来源：
    /// 只在构建调用栈快照时求值，避免逐函数调用登记帧的开销。
    /// Provider 返回的帧排在显式登记的调用链之后（更内层）。
    /// </summary>
    private static readonly AsyncLocal<Func<IReadOnlyList<CallStackFrame>>?> _externalFrameProvider = new();

    /// <summary>
    /// 注册外部调用帧来源，返回作用域对象用于恢复到上一来源。
    /// </summary>
    public static IDisposable PushExternalFrameProvider(Func<IReadOnlyList<CallStackFrame>> provider)
    {
        var previous = _externalFrameProvider.Value;
        _externalFrameProvider.Value = previous is null
            ? provider
            : () => [.. previous(), .. provider()];
        return new ExternalFrameProviderScope(previous);
    }

    /// <summary>
    /// 当前调用栈快照（从外层到内层），用于在错误发生时收集
    /// </summary>
    public static List<CallStackFrame> CurrentCallStack
    {
        get
        {
            var head = _asyncCallStack.Value;
            var external = _externalFrameProvider.Value?.Invoke();
            if (head is null)
            {
                return external is { Count: > 0 } ? [.. external] : [];
            }

            var frames = new CallStackFrame[head.Count];
            var index = head.Count - 1;
            for (var node = head; node is not null && index >= 0; node = node.Previous)
            {
                frames[index--] = node.Frame;
            }

            if (external is not { Count: > 0 })
            {
                return [.. frames];
            }

            var combined = new List<CallStackFrame>(frames.Length + external.Count);
            combined.AddRange(frames);
            combined.AddRange(external);
            return combined;
        }
        set
        {
            CallStackNode? head = null;
            if (value is not null)
            {
                var count = 0;
                foreach (var frame in value)
                {
                    head = new CallStackNode(frame, head, ++count);
                }
            }

            _asyncCallStack.Value = head;
        }
    }

    /// <summary>
    /// 入栈，记录函数调用
    /// </summary>
    /// <param name="isAsync">参数。</param>
    /// <param name="isInternal">参数。</param>
    /// <param name="functionName">函数名称</param>
    /// <param name="position">源代码位置</param>
    public static void PushCallStack(string functionName, SourcePosition position,
        bool isAsync = false, bool isInternal = false)
    {
        var head = _asyncCallStack.Value;
        _asyncCallStack.Value = new CallStackNode(
            new CallStackFrame(functionName, position) { IsAsync = isAsync, IsInternal = isInternal },
            head,
            (head?.Count ?? 0) + 1);
    }

    /// <summary>
    /// 出栈，函数调用结束
    /// </summary>
    public static void PopCallStack()
    {
        var head = _asyncCallStack.Value;
        if (head is not null)
        {
            _asyncCallStack.Value = head.Previous;
        }
    }

    /// <summary>
    /// 清空调用栈
    /// </summary>
    public static void ClearCallStack()
    {
        _asyncCallStack.Value = null;
    }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="errorCode">错误代码</param>
    /// <param name="message">错误信息</param>
    /// <param name="position">位置信息</param>
    /// <param name="node">AST节点</param>
    /// <param name="suggestion">建议</param>
    /// <param name="sourceContext">源代码上下文</param>
    /// <param name="requestId">请求ID，用于跟踪分布式系统中的请求</param>
    /// <param name="innerException">内部异常</param>
    public Old8Exception(
        string errorCode,
        string message,
        SourcePosition position,
        ISourceLocated? node = null,
        string? suggestion = null,
        string[]? sourceContext = null,
        Guid? requestId = null,
        Exception? innerException = null)
        : this(errorCode, message, position, node, suggestion, sourceContext, requestId, innerException, new Dictionary<string, string>())
    {
    }
    
    /// <summary>
    /// 构造函数，支持变量状态收集
    /// </summary>
    /// <param name="errorCode">错误代码</param>
    /// <param name="message">错误信息</param>
    /// <param name="position">位置信息</param>
    /// <param name="node">AST节点</param>
    /// <param name="suggestion">建议</param>
    /// <param name="sourceContext">源代码上下文</param>
    /// <param name="requestId">请求ID</param>
    /// <param name="innerException">内部异常</param>
    /// <param name="variableStates">变量状态信息</param>
    public Old8Exception(
        string errorCode,
        string message,
        SourcePosition position,
        ISourceLocated? node,
        string? suggestion,
        string[]? sourceContext,
        Guid? requestId,
        Exception? innerException,
        Dictionary<string, string> variableStates)
        : this(errorCode, message, position, node, suggestion,
            ResolveSourceContext(position, sourceContext), requestId, innerException, variableStates)
    {
    }

    /// <summary>
    /// 构造函数：直接接收上下文窗口，用于调用方已知窗口首行真实行号的场景（如解析器）
    /// </summary>
    /// <param name="errorCode">错误代码</param>
    /// <param name="message">错误信息</param>
    /// <param name="position">位置信息</param>
    /// <param name="node">AST节点</param>
    /// <param name="suggestion">建议</param>
    /// <param name="sourceContext">源代码上下文窗口</param>
    /// <param name="requestId">请求ID</param>
    /// <param name="innerException">内部异常</param>
    /// <param name="variableStates">变量状态信息</param>
    public Old8Exception(
        string errorCode,
        string message,
        SourcePosition position,
        ISourceLocated? node,
        string? suggestion,
        SourceContextWindow sourceContext,
        Guid? requestId,
        Exception? innerException,
        Dictionary<string, string> variableStates)
        : base(FormatErrorMessage(errorCode, message, position, suggestion,
            sourceContext, DateTime.Now, requestId ?? Guid.NewGuid(),
            GetCombinedCallStack(innerException), variableStates), innerException)
    {
        ErrorCode = errorCode;
        Position = position;
        Node = node;
        Suggestion = suggestion;
        SourceContext = sourceContext.Lines;
        SourceContextStartLine = sourceContext.StartLine;
        Timestamp = DateTime.Now;
        RequestId = requestId ?? Guid.NewGuid();
        // 保存原始消息
        OriginalMessage = message;
        // 获取合并后的调用栈
        CallStack = GetCombinedCallStack(innerException);
        // 初始化变量状态
        VariableStates = variableStates;
    }
    
    /// <summary>
    /// 从AST节点创建错误
    /// </summary>
    /// <param name="errorCode">错误代码</param>
    /// <param name="message">错误信息</param>
    /// <param name="node">AST节点</param>
    /// <param name="suggestion">建议</param>
    /// <param name="sourceContext">源代码上下文</param>
    /// <param name="requestId">请求ID，用于跟踪分布式系统中的请求</param>
    /// <param name="innerException">内部异常</param>
    public Old8Exception(
        string errorCode,
        string message,
        ISourceLocated node,
        string? suggestion = null,
        string[]? sourceContext = null,
        Guid? requestId = null,
        Exception? innerException = null)
        : this(errorCode, message, node.Position, node, suggestion,
            ResolveSourceContext(node.Position, sourceContext), requestId, innerException, new Dictionary<string, string>())
    {
    }
    
    /// <summary>
    /// 从AST节点创建错误，支持变量状态收集
    /// </summary>
    /// <param name="errorCode">错误代码</param>
    /// <param name="message">错误信息</param>
    /// <param name="node">AST节点</param>
    /// <param name="suggestion">建议</param>
    /// <param name="sourceContext">源代码上下文</param>
    /// <param name="requestId">请求ID</param>
    /// <param name="innerException">内部异常</param>
    /// <param name="variableStates">变量状态信息</param>
    public Old8Exception(
        string errorCode,
        string message,
        ISourceLocated node,
        string? suggestion,
        string[]? sourceContext,
        Guid? requestId,
        Exception? innerException,
        Dictionary<string, string> variableStates)
        : this(errorCode, message, node.Position, node, suggestion,
            ResolveSourceContext(node.Position, sourceContext), requestId, innerException, variableStates)
    {
    }

    /// <summary>
    /// 合并当前调用栈和内部异常的调用栈
    /// </summary>
    /// <param name="innerException">内部异常</param>
    /// <returns>合并后的调用栈</returns>
    private static List<CallStackFrame> GetCombinedCallStack(Exception? innerException)
    {
        // 复制当前调用栈
        var combinedCallStack = new List<CallStackFrame>(CurrentCallStack);
        
        // 如果有内部异常，并且是 Old8Exception 类型，合并其调用栈
        if (innerException is Old8Exception old8InnerException)
        {
            // 将内部异常的调用栈添加到当前调用栈前面
            // 这样可以保持调用链的正确顺序：最外层调用 -> 内层调用 -> 实际异常发生点
            combinedCallStack.InsertRange(0, old8InnerException.CallStack);
        }
        
        return combinedCallStack;
    }

    /// <summary>
    /// 从当前解释器获取源代码上下文
    /// </summary>
    /// <param name="position">位置信息</param>
    /// <param name="providedContext">提供的上下文信息</param>
    /// <returns>源代码上下文</returns>
    private static SourceContextWindow ResolveSourceContext(SourcePosition position, string[]? providedContext)
    {
        // 如果提供了上下文，直接使用（起始行号未知，由渲染器按旧假设估算）
        if (providedContext is not null && providedContext.Length > 0)
        {
            return SourceContextWindow.FromLines(providedContext);
        }

        // 否则从当前解释器获取
        if (CurrentSourceContextProvider is not null)
        {
            return CurrentSourceContextProvider.GetSourceContextWindow(position);
        }

        // 如果没有解释器，返回空窗口
        return SourceContextWindow.Empty;
    }

    /// <summary>
    /// 格式化错误信息
    /// </summary>
    /// <param name="errorCode">错误代码</param>
    /// <param name="message">错误信息</param>
    /// <param name="position">位置信息</param>
    /// <param name="suggestion">建议</param>
    /// <param name="sourceContext">源代码上下文</param>
    /// <param name="timestamp">错误发生时间</param>
    /// <param name="requestId">请求ID</param>
    /// <param name="callStack">调用栈信息</param>
    /// <param name="variableStates">变量状态信息</param>
    /// <returns>格式化后的错误信息</returns>
    private static string FormatErrorMessage(string errorCode, string message, SourcePosition position,
        string? suggestion, SourceContextWindow sourceContext, DateTime timestamp, Guid requestId,
        List<CallStackFrame> callStack, Dictionary<string, string> variableStates)
    {
        var sb = new System.Text.StringBuilder();

        // 彩色输出 - 使用ANSI颜色代码
        const string reset = "\u001b[0m";
        const string red = "\u001b[31m";
        const string blue = "\u001b[34m";
        const string green = "\u001b[32m";
        const string cyan = "\u001b[36m";
        const string magenta = "\u001b[35m";

        // 错误标题 - 标准化格式，避免重复显示错误代码
        sb.AppendLine($"{red}[{errorCode}]{reset} {message}");

        // 基本信息
        sb.AppendLine(CultureInfo.InvariantCulture, $"{blue}时间:{reset} {timestamp:yyyy-MM-dd HH:mm:ss.fff}");
        sb.AppendLine($"{blue}请求ID:{reset} {requestId}");
        sb.AppendLine($"{blue}位置:{reset} {position}");

        // 源代码上下文
        if (!sourceContext.IsEmpty)
        {
            sb.AppendLine($"{blue}上下文:{reset}");

            // 窗口首行的真实行号：优先使用随上下文一起传递的起始行号，
            // 未提供时才退回"窗口以错误行为中心"的估算（窗口在文件首尾被裁剪后该估算会整体错位）
            var firstLineNumber = sourceContext.ResolveStartLine(position.Line);

            for (int i = 0; i < sourceContext.Lines.Length; i++)
            {
                var lineNumber = firstLineNumber + i;
                var isErrorLine = lineNumber == position.Line;

                // 显示行号
                sb.Append($"{blue}{lineNumber,3}{reset} | ");

                // 显示源代码行
                var line = sourceContext.Lines[i];
                sb.AppendLine(line);

                // 如果是错误行，显示错误位置指示器
                if (isErrorLine)
                {
                    sb.Append($"{blue}      {reset} | ");
                    // 标记列号是以行首为 0 的偏移量，直接作为缩进宽度即为脱字符所在列
                    var spaceCount = Math.Max(0, position.Column);
                    sb.Append(new string(' ', spaceCount));
                    sb.AppendLine($"{red}^ 错误发生在这里{reset}");
                }
            }
        }

        // 变量状态
        if (variableStates.Count > 0)
        {
            sb.AppendLine($"{magenta}相关变量状态:{reset}");
            foreach (var (varName, varValue) in variableStates)
            {
                sb.AppendLine($"  {varName} = {varValue}");
            }
        }

        // 建议
        if (!string.IsNullOrEmpty(suggestion))
        {
            sb.AppendLine($"{green}建议:{reset} {suggestion}");
        }

        // Old8Lang调用栈
        if (callStack.Count > 0)
        {
            sb.AppendLine($"{cyan}Old8Lang调用栈:{reset}");
            for (int i = 0; i < callStack.Count; i++)
            {
                var frame = callStack[i];
                var indent = new string(' ', i * 2);
                sb.AppendLine($"{indent}{frame.FunctionName} at {frame.Position}");
            }
        }

        return sb.ToString();
    }
}
