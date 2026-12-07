using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// 惰性推导式对定义帧的捕获：外层变量按绑定读取，消费时读到绑定的当前值。
/// </summary>
/// <remarks>
/// 捕获通过 <see cref="VariateManager.CaptureFrame"/> 取得与同帧闭包共享的
/// <see cref="CapturedFrameEnvironment"/>：
/// 作用域未出栈时读取活字典；出栈后字典由捕获环境接管（不清空/不回池），
/// 因此函数返回后闭包的写回、同一帧的多次消费都按共享绑定观察。
/// 既不在创建时也不在跨线程消费时做静默快照；
/// 只有生成器恢复出的管理器（令牌与作用域不一一对应）无法建立共享帧时使用快照。
/// </remarks>
internal sealed class LazyComprehensionCapture
{
    private readonly FrameCaptureHandle? _frame;
    private readonly VariateManager _fallbackSnapshot;

    private LazyComprehensionCapture(FrameCaptureHandle? frame, VariateManager fallbackSnapshot)
    {
        _frame = frame;
        _fallbackSnapshot = fallbackSnapshot;
    }

    public static LazyComprehensionCapture Capture(VariateManager manager)
    {
        // 令牌与作用域不能一一对应时（如生成器恢复出的管理器）无法建立共享帧，只用快照
        if (manager.ScopeTokens.Count != manager.Scopes.Count)
        {
            return new LazyComprehensionCapture(null, manager.Clone());
        }

        return new LazyComprehensionCapture(manager.CaptureFrame(), manager.Clone());
    }

    /// <summary>解析本次求值应使用的作用域视图：共享定义帧的绑定字典（活帧或已接管的出栈帧）。</summary>
    public VariateManager Resolve() =>
        _frame is not null ? _frame.CreateView() : _fallbackSnapshot;
}
