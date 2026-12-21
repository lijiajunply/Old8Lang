using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.Debugger;

/// <summary>
/// 虚拟机调试器
/// </summary>
public partial class VMDebugger
{
    /// <summary>断点集合</summary>
    private readonly Dictionary<int, Breakpoint> _breakpoints = new();

    /// <summary>按文件和行号索引的断点</summary>
    private readonly Dictionary<string, Dictionary<int, Breakpoint>> _breakpointsByLocation = new();

    /// <summary>下一个断点ID</summary>
    private int _nextBreakpointId = 1;

    /// <summary>当前调试器状态</summary>
    public DebuggerState State { get; private set; } = DebuggerState.NotStarted;

    /// <summary>当前执行的指令偏移</summary>
    public int CurrentInstructionOffset { get; private set; }

    /// <summary>调用栈</summary>
    private readonly Stack<CallStackFrame> _callStack = new();

    /// <summary>调试信息</summary>
    private readonly DebugInfo? _debugInfo;

    /// <summary>是否启用调试器</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>单步执行模式</summary>
    private StepMode _stepMode = StepMode.None;

    /// <summary>单步执行开始时的调用栈深度</summary>
    private int _stepStartDepth;

    /// <summary>按行单步时的起始行号（null 表示指令级单步）</summary>
    private int? _stepOriginLine;

    /// <summary>条件断点求值回调（由宿主如 DAP 注入）</summary>
    public Func<string, bool>? ConditionEvaluator { get; set; }

    /// <summary>最近一次触发暂停的原因（breakpoint / step / entry / pause）</summary>
    public string LastStopReason { get; private set; } = "step";

    /// <summary>是否在「会被捕获」的异常抛出点暂停</summary>
    public bool StopOnCaughtExceptions { get; set; }

    /// <summary>是否在「不会被捕获」的异常抛出点暂停</summary>
    public bool StopOnUncaughtExceptions { get; set; }

    /// <summary>最近一次异常暂停的异常值（供 DAP exceptionInfo 使用）</summary>
    public object? LastExceptionValue { get; private set; }

    /// <summary>最近一次异常暂停的异常描述</summary>
    public string? LastExceptionDescription { get; private set; }

    /// <summary>命中带 logMessage 的断点时输出一行日志（由宿主注入，如 DAP 转成 output 事件）</summary>
    public Action<string>? LogMessageSink { get; set; }

    /// <summary>把 logMessage 中的 {表达式} 替换为当前值（由宿主注入；为空时原样输出）</summary>
    public Func<string, string>? LogMessageFormatter { get; set; }

    /// <summary>记录异常暂停信息并把调试器切到暂停态（由虚拟机在 throw 处调用）。</summary>
    public void ReportException(object? value, string description)
    {
        LastExceptionValue = value;
        LastExceptionDescription = description;
        LastStopReason = "exception";
        State = DebuggerState.Paused;
    }

    /// <summary>
    /// 构造函数
    /// </summary>
    public VMDebugger(DebugInfo? debugInfo = null)
    {
        _debugInfo = debugInfo;
    }


    /// <summary>
    /// 添加断点
    /// </summary>
    public Breakpoint AddBreakpoint(string filePath, int line)
    {
        var breakpoint = new Breakpoint
        {
            Id = _nextBreakpointId++,
            FilePath = filePath,
            Line = line,
            InstructionOffset = -1,
            Enabled = true
        };

        // 如果有调试信息,尝试找到对应的指令偏移
        if (_debugInfo != null)
        {
            foreach (var (offset, location) in _debugInfo.InstructionLocations)
            {
                if (location.FilePath == filePath && location.Line == line)
                {
                    breakpoint.InstructionOffset = offset;
                    break;
                }
            }
        }

        _breakpoints[breakpoint.Id] = breakpoint;

        // 按位置索引
        if (!_breakpointsByLocation.ContainsKey(filePath))
            _breakpointsByLocation[filePath] = new Dictionary<int, Breakpoint>();

        _breakpointsByLocation[filePath][line] = breakpoint;

        return breakpoint;
    }

    /// <summary>
    /// 添加指令偏移断点
    /// </summary>
    public Breakpoint AddBreakpoint(int instructionOffset) => AddFunctionBreakpoint(null, instructionOffset);

    /// <summary>
    /// 添加指令偏移断点（限定函数名）。
    /// </summary>
    /// <remarks>
    /// 指令下标在每个函数内都从 0 开始，只按 offset 建断点会在别的函数里误命中；
    /// 指定 <paramref name="functionName"/> 后只在同名函数内命中。
    /// </remarks>
    public Breakpoint AddFunctionBreakpoint(
        string? functionName,
        int instructionOffset,
        string? condition = null,
        int line = 0,
        string? hitCondition = null,
        string? logMessage = null)
    {
        var breakpoint = new Breakpoint
        {
            Id = _nextBreakpointId++,
            FunctionName = functionName,
            InstructionOffset = instructionOffset,
            Condition = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim(),
            HitCondition = string.IsNullOrWhiteSpace(hitCondition) ? null : hitCondition.Trim(),
            LogMessage = string.IsNullOrWhiteSpace(logMessage) ? null : logMessage,
            Line = line,
            Enabled = true
        };

        // 如果有调试信息,尝试找到对应的源码位置
        if (_debugInfo != null)
        {
            var location = _debugInfo.GetSourceLocation(instructionOffset);
            if (location != null)
            {
                breakpoint.FilePath = location.FilePath;
                if (breakpoint.Line == 0)
                {
                    breakpoint.Line = location.Line;
                }
            }
        }

        _breakpoints[breakpoint.Id] = breakpoint;

        return breakpoint;
    }

    /// <summary>清除所有断点</summary>
    public void ClearBreakpoints()
    {
        _breakpoints.Clear();
        _breakpointsByLocation.Clear();
    }

    /// <summary>仅清除所有行断点（保留按函数入口 offset == 0 且 line == 0 注册的函数断点）</summary>
    public void ClearLineBreakpoints()
    {
        var toRemove = _breakpoints.Values.Where(b => b.Line > 0).Select(b => b.Id).ToList();
        foreach (var id in toRemove)
        {
            RemoveBreakpoint(id);
        }
    }

    /// <summary>仅清除所有函数入口断点</summary>
    public void ClearFunctionBreakpoints()
    {
        var toRemove = _breakpoints.Values.Where(b => b.Line == 0 && b.FunctionName != null).Select(b => b.Id).ToList();
        foreach (var id in toRemove)
        {
            RemoveBreakpoint(id);
        }
    }

    /// <summary>
    /// 移除断点
    /// </summary>
    public bool RemoveBreakpoint(int breakpointId)
    {
        if (!_breakpoints.TryGetValue(breakpointId, out var breakpoint))
            return false;

        _breakpoints.Remove(breakpointId);

        // 从位置索引中移除
        if (breakpoint.FilePath != null &&
            _breakpointsByLocation.TryGetValue(breakpoint.FilePath, out var lineBreakpoints))
        {
            lineBreakpoints.Remove(breakpoint.Line);
            if (lineBreakpoints.Count == 0)
                _breakpointsByLocation.Remove(breakpoint.FilePath);
        }

        return true;
    }

    /// <summary>
    /// 启用断点
    /// </summary>
    public bool EnableBreakpoint(int breakpointId)
    {
        if (!_breakpoints.TryGetValue(breakpointId, out var breakpoint))
            return false;

        breakpoint.Enabled = true;
        return true;
    }

    /// <summary>
    /// 禁用断点
    /// </summary>
    public bool DisableBreakpoint(int breakpointId)
    {
        if (!_breakpoints.TryGetValue(breakpointId, out var breakpoint))
            return false;

        breakpoint.Enabled = false;
        return true;
    }

    /// <summary>
    /// 获取所有断点
    /// </summary>
    public IReadOnlyCollection<Breakpoint> GetBreakpoints()
    {
        return _breakpoints.Values;
    }

    /// <summary>
    /// 检查指定位置是否有断点
    /// </summary>
    public bool HasBreakpoint(int instructionOffset) => HasBreakpoint(null, instructionOffset);

    /// <summary>
    /// 检查指定函数、指定位置是否有断点
    /// </summary>
    public bool HasBreakpoint(string? functionName, int instructionOffset)
    {
        foreach (var breakpoint in _breakpoints.Values)
        {
            if (breakpoint.Enabled && breakpoint.InstructionOffset == instructionOffset &&
                (breakpoint.FunctionName is null || breakpoint.FunctionName == functionName))
                return true;
        }

        return false;
    }



    /// <summary>
    /// 开始调试会话
    /// </summary>
    public void Start()
    {
        if (!Enabled) return;

        State = DebuggerState.Running;
        CurrentInstructionOffset = 0;
        _callStack.Clear();
    }

    /// <summary>
    /// 继续执行
    /// </summary>
    public void Continue()
    {
        if (!Enabled) return;

        State = DebuggerState.Running;
    }

    /// <summary>
    /// 暂停执行
    /// </summary>
    public void Pause()
    {
        if (!Enabled) return;

        State = DebuggerState.Paused;
        LastStopReason = "pause";
    }

    /// <summary>在入口处暂停（用于 DAP stopOnEntry）</summary>
    public void PauseOnEntry()
    {
        if (!Enabled) return;

        State = DebuggerState.Paused;
        LastStopReason = "entry";
    }

    /// <summary>
    /// 单步执行（跳过函数调用；传入 currentLine 时按源码行单步，否则按字节码指令单步）
    /// </summary>
    public void StepOver(int? currentLine = null)
    {
        if (!Enabled) return;

        State = DebuggerState.Stepping;
        _stepMode = StepMode.Over;
        _stepStartDepth = _callStack.Count;
        _stepOriginLine = currentLine;
    }

    /// <summary>
    /// 单步进入（进入函数调用；传入 currentLine 时按源码行单步，否则按字节码指令单步）
    /// </summary>
    public void StepInto(int? currentLine = null)
    {
        if (!Enabled) return;

        State = DebuggerState.Stepping;
        _stepMode = StepMode.Into;
        _stepStartDepth = _callStack.Count;
        _stepOriginLine = currentLine;
    }

    /// <summary>
    /// 单步跳出（跳出当前函数）
    /// </summary>
    public void StepOut()
    {
        if (!Enabled) return;

        State = DebuggerState.Stepping;
        _stepMode = StepMode.Out;
        _stepStartDepth = _callStack.Count;
        _stepOriginLine = null;
    }

    /// <summary>
    /// 结束调试会话
    /// </summary>
    public void Finish()
    {
        if (!Enabled) return;

        State = DebuggerState.Finished;
        _callStack.Clear();
    }



    /// <summary>
    /// 在执行指令前检查是否应该暂停
    /// </summary>
    /// <returns>是否应该暂停执行</returns>
    public bool ShouldPauseBeforeInstruction(int instructionOffset) =>
        ShouldPauseBeforeInstruction(null, instructionOffset);

    /// <summary>
    /// 在执行指令前检查是否应该暂停（限定函数名与可选源码行号）
    /// </summary>
    /// <returns>是否应该暂停执行</returns>
    public bool ShouldPauseBeforeInstruction(string? functionName, int instructionOffset, int? currentLine = null)
    {
        if (!Enabled) return false;

        CurrentInstructionOffset = instructionOffset;

        // 检查断点
        if (HasBreakpoint(functionName, instructionOffset))
        {
            foreach (var breakpoint in _breakpoints.Values)
            {
                if (breakpoint.Enabled && breakpoint.InstructionOffset == instructionOffset &&
                    (breakpoint.FunctionName is null || breakpoint.FunctionName == functionName))
                {
                    if (!string.IsNullOrEmpty(breakpoint.Condition) && ConditionEvaluator != null)
                    {
                        if (!ConditionEvaluator(breakpoint.Condition))
                        {
                            continue;
                        }
                    }

                    breakpoint.HitCount++;

                    if (breakpoint.HitCondition is not null &&
                        !MatchesHitCondition(breakpoint.HitCondition, breakpoint.HitCount))
                    {
                        continue;
                    }

                    // logMessage 断点（logpoint）：只输出日志，不打断执行。
                    if (breakpoint.LogMessage is not null)
                    {
                        var message = LogMessageFormatter?.Invoke(breakpoint.LogMessage) ?? breakpoint.LogMessage;
                        LogMessageSink?.Invoke(message);
                        continue;
                    }

                    State = DebuggerState.Paused;
                    LastStopReason = "breakpoint";
                    return true;
                }
            }
        }

        // 检查单步执行
        if (State == DebuggerState.Stepping)
        {
            bool shouldPause = _stepMode switch
            {
                StepMode.Into => _stepOriginLine == null
                    ? true
                    : (_callStack.Count != _stepStartDepth ||
                       (currentLine is > 0 && currentLine != _stepOriginLine)),
                StepMode.Over => _stepOriginLine == null
                    ? _callStack.Count <= _stepStartDepth
                    : (_callStack.Count < _stepStartDepth ||
                       (_callStack.Count == _stepStartDepth && currentLine is > 0 && currentLine != _stepOriginLine)),
                StepMode.Out => _callStack.Count < _stepStartDepth,
                _ => false
            };

            if (shouldPause)
            {
                State = DebuggerState.Paused;
                _stepMode = StepMode.None;
                _stepOriginLine = null;
                LastStopReason = "step";
                return true;
            }
        }

        return State == DebuggerState.Paused;
    }
}


/// <summary>
/// 调用栈帧
/// </summary>
public class CallStackFrame
{
    /// <summary>函数名称</summary>
    public string FunctionName { get; set; } = "";

    /// <summary>指令偏移</summary>
    public int InstructionOffset { get; set; }

    /// <summary>源文件路径</summary>
    public string? FilePath { get; set; }

    /// <summary>行号</summary>
    public int Line { get; set; }

    /// <summary>局部变量</summary>
    public Dictionary<string, object?> LocalVariables { get; set; } = new();
}

/// <summary>
/// 单步执行模式
/// </summary>
internal enum StepMode
{
    /// <summary>无单步执行</summary>
    None,

    /// <summary>单步跳过（不进入函数）</summary>
    Over,

    /// <summary>单步进入（进入函数）</summary>
    Into,

    /// <summary>单步跳出（跳出当前函数）</summary>
    Out
}
