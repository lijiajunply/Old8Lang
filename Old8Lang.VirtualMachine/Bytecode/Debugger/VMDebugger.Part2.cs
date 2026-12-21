using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.Debugger;

/// <summary>Partial implementation split from VMDebugger.</summary>
public partial class VMDebugger
{


    /// <summary>
    /// 判断命中次数是否满足 VS Code 风格的 hitCondition。
    /// 支持纯数字（等于）、比较运算与取模（%N 表示每 N 次命中一次）。
    /// </summary>
    public static bool MatchesHitCondition(string? hitCondition, int hitCount)
    {
        if (string.IsNullOrWhiteSpace(hitCondition))
        {
            return true;
        }

        var text = hitCondition.Trim();
        if (int.TryParse(text, out var exact))
        {
            return hitCount == exact;
        }

        if (text.StartsWith('%') && int.TryParse(text[1..].Trim(), out var modulus) && modulus > 0)
        {
            return hitCount % modulus == 0;
        }

        foreach (var op in new[] { ">=", "<=", "==", "!=", ">", "<" })
        {
            if (!text.StartsWith(op, StringComparison.Ordinal))
            {
                continue;
            }

            if (!int.TryParse(text[op.Length..].Trim(), out var value))
            {
                return true;
            }

            return op switch
            {
                ">=" => hitCount >= value,
                "<=" => hitCount <= value,
                "==" => hitCount == value,
                "!=" => hitCount != value,
                ">" => hitCount > value,
                "<" => hitCount < value,
                _ => true
            };
        }

        return true;
    }


    /// <summary>
    /// 进入函数调用
    /// </summary>
    public void EnterFunction(string functionName, int instructionOffset)
    {
        if (!Enabled) return;

        var frame = new CallStackFrame
        {
            FunctionName = functionName,
            InstructionOffset = instructionOffset
        };

        // 如果有调试信息,填充源码位置
        if (_debugInfo != null)
        {
            var location = _debugInfo.GetSourceLocation(instructionOffset);
            if (location != null)
            {
                frame.FilePath = location.FilePath;
                frame.Line = location.Line;
            }
        }

        _callStack.Push(frame);
    }

    /// <summary>
    /// 退出函数调用
    /// </summary>
    public void ExitFunction()
    {
        if (!Enabled) return;

        if (_callStack.Count > 0)
            _callStack.Pop();
    }

    /// <summary>
    /// 获取当前调用栈
    /// </summary>
    public IReadOnlyCollection<CallStackFrame> GetCallStack()
    {
        return [.. _callStack];
    }

    /// <summary>
    /// 获取当前栈帧
    /// </summary>
    public CallStackFrame? GetCurrentFrame()
    {
        return _callStack.Count > 0 ? _callStack.Peek() : null;
    }



    /// <summary>
    /// 更新当前栈帧的局部变量
    /// </summary>
    public void UpdateLocalVariable(string name, object? value)
    {
        if (!Enabled) return;

        var frame = GetCurrentFrame();
        if (frame != null)
        {
            frame.LocalVariables[name] = value;
        }
    }

    /// <summary>
    /// 获取局部变量值
    /// </summary>
    public object? GetLocalVariable(string name)
    {
        if (!Enabled) return null;

        var frame = GetCurrentFrame();
        if (frame != null && frame.LocalVariables.TryGetValue(name, out var value))
        {
            return value;
        }

        return null;
    }

    /// <summary>
    /// 获取所有局部变量
    /// </summary>
    public IReadOnlyDictionary<string, object?> GetLocalVariables()
    {
        if (!Enabled) return new Dictionary<string, object?>();

        var frame = GetCurrentFrame();
        return frame?.LocalVariables ?? new Dictionary<string, object?>();
    }

    /// <summary>
    /// 获取指定栈帧的局部变量
    /// </summary>
    public IReadOnlyDictionary<string, object?> GetLocalVariables(int frameIndex)
    {
        if (!Enabled) return new Dictionary<string, object?>();

        var frames = _callStack.ToArray();
        if (frameIndex >= 0 && frameIndex < frames.Length)
        {
            return frames[frameIndex].LocalVariables;
        }

        return new Dictionary<string, object?>();
    }
}
