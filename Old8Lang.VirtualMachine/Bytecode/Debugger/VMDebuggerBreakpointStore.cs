using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.Debugger;

/// <summary>虚拟机调试器断点存储：按 ID 与文件/行号维护断点、分配断点 ID 并解析调试信息位置。</summary>
internal sealed class VMDebuggerBreakpointStore(DebugInfo? debugInfo)
{
    private readonly Dictionary<int, Breakpoint> _breakpoints = new();
    private readonly Dictionary<string, Dictionary<int, Breakpoint>> _breakpointsByLocation = new();
    private int _nextBreakpointId = 1;

    public IReadOnlyCollection<Breakpoint> All => _breakpoints.Values;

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
        if (debugInfo != null)
        {
            foreach (var (offset, location) in debugInfo.InstructionLocations)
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
        if (debugInfo != null)
        {
            var location = debugInfo.GetSourceLocation(instructionOffset);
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

    public void Clear()
    {
        _breakpoints.Clear();
        _breakpointsByLocation.Clear();
    }

    public bool Remove(int breakpointId)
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

    public bool Enable(int breakpointId)
    {
        if (!_breakpoints.TryGetValue(breakpointId, out var breakpoint))
            return false;

        breakpoint.Enabled = true;
        return true;
    }

    public bool Disable(int breakpointId)
    {
        if (!_breakpoints.TryGetValue(breakpointId, out var breakpoint))
            return false;

        breakpoint.Enabled = false;
        return true;
    }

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
}
