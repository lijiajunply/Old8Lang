using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.Profiler;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机的调试 / 性能分析 / 反汇编接入点。
/// </summary>
/// <remarks>
/// <para><see cref="Profiler"/>、<see cref="Debugger"/> 默认都是 null：虚拟机正常执行时
/// 每帧只多一次 null 判断（见 <c>ExecuteFrameLoop</c> 的 <see cref="_toolingEnabled"/>），
/// 不改变热路径的指令分发。</para>
///
/// <para>调试暂停点通过 <see cref="DebugPaused"/> 事件交给宿主（CLI 的交互式调试器），
/// 虚拟机本身不读取控制台，便于测试时替换成一个自动继续的处理器。</para>
/// </remarks>
public partial class VirtualMachine
{
    private bool _toolingEnabled;

    /// <summary>性能分析器（null 表示不分析）</summary>
    public VMProfiler? Profiler
    {
        get => field;
        set
        {
            field = value;
            _toolingEnabled = value is not null || Debugger is not null;
        }
    }

    /// <summary>调试器（null 表示不调试）</summary>
    public VMDebugger? Debugger
    {
        get => field;
        set
        {
            field = value;
            _toolingEnabled = value is not null || Profiler is not null;
        }
    }

    /// <summary>
    /// 命中暂停点（断点或单步）时触发。参数依次为虚拟机、当前帧、即将执行的指令。
    /// </summary>
    /// <remarks>
    /// 处理器负责调用 <see cref="VMDebugger.Continue"/>/<see cref="VMDebugger.StepInto"/> 等方法
    /// 让执行继续；没有订阅者时虚拟机自动继续，避免死等。
    /// </remarks>
    public Action<VirtualMachine, CallFrame, Instruction>? DebugPaused { get; set; }

    /// <summary>
    /// 模块（含动态导入）加载完成时触发，参数为模块名。
    /// 调试宿主可借此为刚加载的模块补挂断点。
    /// </summary>
    public event Action<string>? ModuleLoaded;

    /// <summary>进入新帧时记录（性能分析计时 + 调试器调用栈）</summary>
    private void OnFrameEnter(CallFrame frame)
    {
        if (!_toolingEnabled)
        {
            return;
        }

        frame.ProfileSample = Profiler?.BeginFunction(frame.Function.Name);
        Debugger?.EnterFunction(frame.Function.Name, 0);
    }

    /// <summary>离开帧时记录</summary>
    private void OnFrameExit(CallFrame frame)
    {
        if (!_toolingEnabled)
        {
            return;
        }

        if (frame.ProfileSample is not null)
        {
            Profiler?.EndFunction(frame.Function.Name, frame.ProfileSample);
            // 帧是从池里复用的，必须清掉，避免下一次租到同一帧时串数据
            frame.ProfileSample = null;
        }

        Debugger?.ExitFunction();
    }

    /// <summary>每条指令执行前的探针（仅工具开启时调用）</summary>
    private void ProbeInstruction(Instruction instruction, CallFrame frame)
    {
        Profiler?.RecordInstruction(instruction.OpCode);

        var debugger = Debugger;
        if (debugger is null || !debugger.Enabled)
        {
            return;
        }

        // frame.IP 在取指后已经自增，指令下标要减一
        int instructionOffset = frame.IP - 1;
        if (!debugger.ShouldPauseBeforeInstruction(frame.Function.Name, instructionOffset, instruction.LineNumber))
        {
            return;
        }

        var handler = DebugPaused;
        if (handler is null)
        {
            // 没有宿主接管时自动继续，否则会一直卡在同一个断点
            debugger.Continue();
            return;
        }

        handler(this, frame, instruction);
    }

    /// <summary>
    /// 在字节码里按源码行号设置断点，返回命中的指令下标（没有命中时为空）。
    /// </summary>
    /// <remarks>
    /// <see cref="VMDebugger.AddBreakpoint(string, int)"/> 依赖 <c>DebugInfo</c>，
    /// 而当前编译器只在部分路径填充它；直接按指令自带的 <see cref="Instruction.LineNumber"/>
    /// 建立断点更可靠。扫描所有函数，命中位置按函数名限定。
    /// </remarks>
    /// <param name="sourceLine">源码行号</param>
    /// <param name="condition">条件表达式（为空表示无条件）</param>
    /// <param name="hitCondition">命中次数条件（"5"、"%2"、">=3" 等）</param>
    /// <param name="logMessage">logpoint 消息（非空时只输出日志、不暂停）</param>
    /// <param name="sourceFile">限定源文件路径（为空表示不按文件过滤；模块断点必须传入）</param>
    public IReadOnlyList<int> AddBreakpointsAtLine(
        int sourceLine,
        string? condition = null,
        string? hitCondition = null,
        string? logMessage = null,
        string? sourceFile = null)
    {
        var debugger = Debugger ?? throw new InvalidOperationException("调试器未启用");
        var offsets = new List<int>();

        foreach (var (function, offset) in EnumerateLineBreakpointSites(sourceLine, sourceFile))
        {
            debugger.AddFunctionBreakpoint(
                function.Name, offset, condition, sourceLine, hitCondition, logMessage);
            offsets.Add(offset);
        }

        return offsets;
    }

    /// <summary>
    /// 指定的源码行（可限定文件）是否有可挂断点的指令位置。
    /// 供 DAP 在补挂断点前校验，不会真正添加断点。
    /// </summary>
    public bool HasBreakpointsAtLine(int sourceLine, string? sourceFile = null)
    {
        return EnumerateLineBreakpointSites(sourceLine, sourceFile).Any();
    }

    private IEnumerable<(FunctionMetadata Function, int Offset)> EnumerateLineBreakpointSites(
        int sourceLine,
        string? sourceFile)
    {
        var normalizedSource = string.IsNullOrWhiteSpace(sourceFile) ? null : NormalizeSourceFile(sourceFile);

        foreach (var function in _bytecodeFile.Functions)
        {
            foreach (var offset in EnumerateInFunction(function, normalizedSource, sourceLine))
            {
                yield return (function, offset);
            }
        }

        // 模块函数不在主字节码文件里：已加载模块的字节码也要扫描，
        // 否则在模块源码里设置的断点永远挂不上。
        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            var functions = module?.BytecodeFile.Functions;
            if (functions is null)
            {
                continue;
            }

            foreach (var function in functions)
            {
                foreach (var offset in EnumerateInFunction(function, normalizedSource, sourceLine))
                {
                    yield return (function, offset);
                }
            }
        }
    }

    private static IEnumerable<int> EnumerateInFunction(
        FunctionMetadata function,
        string? normalizedSource,
        int sourceLine)
    {
        // 同一行通常对应多条指令，只在「刚进入该行」的那条指令上设断点，否则会连续暂停多次。
        int? previousLine = null;
        for (int i = 0; i < function.Instructions.Count; i++)
        {
            var instruction = function.Instructions[i];
            var line = instruction.LineNumber;
            var file = string.IsNullOrWhiteSpace(instruction.SourceFile)
                ? null
                : NormalizeSourceFile(instruction.SourceFile);

            // 指定了源文件时，只在该文件的指令上挂断点；没有源文件信息的指令视为不匹配，
            // 避免主文件同号行被误判为模块断点。
            var fileMatches = normalizedSource is null ||
                              (file is not null && string.Equals(file, normalizedSource, StringComparison.OrdinalIgnoreCase));

            if (line == sourceLine && previousLine != sourceLine && fileMatches)
            {
                yield return i;
            }

            previousLine = line;
        }
    }

    internal void NotifyModuleLoaded(string moduleName)
    {
        ModuleLoaded?.Invoke(moduleName);
    }

    private static string NormalizeSourceFile(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return path;
        }
    }

    /// <summary>按函数名在函数首条指令上设置函数断点，返回是否命中函数定义</summary>
    public bool AddFunctionEntryBreakpoint(string functionName, string? condition = null)
    {
        var debugger = Debugger ?? throw new InvalidOperationException("调试器未启用");
        var matched = false;
        foreach (var function in _bytecodeFile.Functions)
        {
            if (string.Equals(function.Name, functionName, StringComparison.Ordinal) &&
                function.Instructions.Count > 0)
            {
                debugger.AddFunctionBreakpoint(function.Name, 0, condition, line: 0);
                matched = true;
            }
        }

        return matched;
    }

    /// <summary>获取当前执行线程的实时调用栈帧（栈顶在前）</summary>
    public IReadOnlyList<CallFrame> GetLiveCallStackFrames()
    {
        return [.. CallStack];
    }

    /// <summary>获取当前虚拟机的用户全局变量快照（供 DAP Globals 作用域使用）</summary>
    public IReadOnlyDictionary<string, object?> GetGlobalVariables()
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var name in _bytecodeFile.GlobalVariables)
        {
            if (_globals.TryGetValue(name, out var slot))
            {
                result[name] = slot.Value;
            }
        }

        // 补充运行期写入但未在编译期列出的普通全局变量（跳过函数/类元数据）
        foreach (var (name, slot) in _globals)
        {
            if (result.ContainsKey(name))
            {
                continue;
            }

            if (slot.Value is ClassMetadata or FunctionMetadata)
            {
                continue;
            }

            result[name] = slot.Value;
        }

        return result;
    }

    /// <summary>当前帧的局部变量与参数快照（供调试器 REPL 与 DAP 使用）</summary>
    public static IReadOnlyDictionary<string, object?> GetFrameVariables(CallFrame frame)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);

        // 闭包函数没有把捕获变量放进局部槽位，它们只存在于帧的闭包环境中；
        // 调试器需要把 Upvalue 一并暴露，否则在闭包内部暂停时看不到外层变量。
        if (frame.ClosureEnvironment is { IsEmpty: false } closure)
        {
            foreach (var (name, value) in closure.SnapshotToDictionary())
            {
                result[name] = value;
            }
        }

        var parameters = frame.Function.Parameters;
        for (int i = 0; i < parameters.Count && i < frame.Locals.Length; i++)
        {
            result[parameters[i]] = frame.Locals[i].ToObject();
        }

        foreach (var (index, name) in frame.Function.LocalVariableNames)
        {
            if (index >= 0 && index < frame.Locals.Length && index < frame.LocalCount)
            {
                result[name] = frame.Locals[index].ToObject();
            }
        }

        return result;
    }
}
