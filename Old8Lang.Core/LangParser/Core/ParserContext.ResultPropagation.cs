using Old8Lang.Error;

namespace Old8Lang.LangParser.Core;

public partial class ParserContext
{
    private sealed class ResultPropagationFrame
    {
        public bool Allowed { get; init; }
        public string? IllegalContext { get; init; }
        public bool IsGenerator { get; set; }
        public int SavedCleanupDepth { get; init; }
        public List<SourcePosition> Positions { get; } = [];
    }

    /// <summary>正在解析 C 风格 for 的初始化子句（允许逗号终止 Result 后缀传播）。</summary>
    public bool IsInsideForHeader { get; private set; }

    public bool EnterForHeader()
    {
        var previous = IsInsideForHeader;
        IsInsideForHeader = true;
        return previous;
    }

    public void ExitForHeader(bool previous) => IsInsideForHeader = previous;

    private readonly Stack<ResultPropagationFrame> _resultPropagationFrames = new();
    private int _resultPropagationCleanupDepth;

    /// <summary>当前是否位于函数、Lambda 或异步流的独立执行体中。</summary>
    public bool HasYieldContext => _resultPropagationFrames.Count > 0;

    /// <summary>进入函数/方法/Lambda 体解析，记录是否允许 Result 后缀传播。</summary>
    public void EnterResultPropagationFunction(bool allowed, string? illegalContext = null)
    {
        _resultPropagationFrames.Push(new ResultPropagationFrame
        {
            Allowed = allowed,
            IllegalContext = illegalContext,
            SavedCleanupDepth = _resultPropagationCleanupDepth
        });
        // 嵌套函数拥有独立的清理块边界：外层 finally/defer 中的函数声明体不受外层清理深度影响。
        _resultPropagationCleanupDepth = 0;
    }

    public void ExitResultPropagationFunction()
    {
        if (_resultPropagationFrames.Count == 0)
            return;
        var frame = _resultPropagationFrames.Pop();
        _resultPropagationCleanupDepth = frame.SavedCleanupDepth;
    }

    /// <summary>进入 finally / defer 清理块解析。</summary>
    public void EnterResultPropagationCleanupBlock() => _resultPropagationCleanupDepth++;

    public void ExitResultPropagationCleanupBlock() =>
        _resultPropagationCleanupDepth = Math.Max(0, _resultPropagationCleanupDepth - 1);

    /// <summary>校验当前位置是否处于允许 Result 后缀传播的语法语境（不登记传播位置）。</summary>
    public void ValidateResultPropagationContext(SourcePosition position)
    {
        if (_resultPropagationFrames.Count == 0)
        {
            throw new SyntaxError(position,
                "语法错误：Result 后缀传播只能在显式返回内置 Result<T, E> 的同步函数/方法或具名普通异步函数中使用。");
        }

        var frame = _resultPropagationFrames.Peek();
        if (!frame.Allowed)
        {
            var contextName = frame.IllegalContext ?? "当前上下文";
            throw new SyntaxError(position,
                $"语法错误：Result 后缀传播不能用于{contextName}。");
        }

        if (_resultPropagationCleanupDepth > 0)
        {
            throw new SyntaxError(position,
                "语法错误：Result 后缀传播不能用于 finally 或 defer 清理块。");
        }

        if (frame.IsGenerator)
        {
            throw new SyntaxError(position,
                "语法错误：Result 后缀传播不能用于生成器函数。");
        }
    }

    /// <summary>登记赋值右端 <c>expr?</c> 传播位置并校验所在上下文。</summary>
    public void RecordResultPropagation(SourcePosition position)
    {
        ValidateResultPropagationContext(position);
        _resultPropagationFrames.Peek().Positions.Add(position);
    }

    /// <summary>登记 yield，若同一函数中已使用 Result 后缀传播则拒绝生成器上下文。</summary>
    public void MarkGeneratorYield()
    {
        if (_resultPropagationFrames.Count == 0)
            return;
        var frame = _resultPropagationFrames.Peek();
        if (!frame.Allowed)
            return;
        frame.IsGenerator = true;
        if (frame.Positions.Count > 0)
        {
            throw new SyntaxError(frame.Positions[0],
                "语法错误：Result 后缀传播不能用于生成器函数。");
        }
    }
}
