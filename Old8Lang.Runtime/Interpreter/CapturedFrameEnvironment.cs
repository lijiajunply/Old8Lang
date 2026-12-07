using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Interpreter;

/// <summary>
/// 定义帧的共享捕获环境：同一帧内创建的闭包与惰性推导式共享同一组作用域字典。
/// </summary>
/// <remarks>
/// 作用域出栈时本环境接管对应字典（不清空、不回池），因此：
/// 1. 闭包在函数返回后的写回落入与惰性推导式相同的绑定单元（三后端语义一致）；
/// 2. 消费时读取的是绑定当前值，不在创建时或跨线程时静默快照；
/// 3. 全部局部作用域出栈后立即注销监听并从管理器解绑，管理器存活不会使历史捕获常驻；
/// 4. C 风格 for 循环作用域按捕获时刻复制一份迭代单元，后续轮次不影响已创建的捕获，
///    同一迭代内后创建的捕获仍能看到此前声明的变量。
/// 全局作用域（索引 0）随管理器共享引用，不参与出栈/注销判断。
/// </remarks>
internal sealed class CapturedFrameEnvironment : IFramePoppingListener
{
    private sealed class Slot
    {
        public required Dictionary<string, LangValueType> Bindings;
        public bool Popped;
    }

    private readonly VariateManager _home;
    private readonly object _gate = new();
    private readonly Dictionary<object, Slot> _slots = new(ReferenceEqualityComparer.Instance);
    private bool _listening;

    public CapturedFrameEnvironment(VariateManager home)
    {
        _home = home;
    }

    /// <summary>
    /// 为管理器当前所有作用域登记绑定字典；有局部作用域时注册出栈监听。
    /// 迭代作用域按此刻内容复制，其余作用域共享原字典。
    /// 调用方需持有管理器的作用域锁。
    /// </summary>
    public FrameCaptureHandle EnsureScopes(VariateManager manager, List<int> iterationScopeIndexes)
    {
        Dictionary<string, LangValueType>[] scopes;
        object[] tokens;
        lock (_gate)
        {
            var count = manager.Scopes.Count;
            scopes = new Dictionary<string, LangValueType>[count];
            tokens = new object[count];
            for (var i = 0; i < count; i++)
            {
                var token = manager.ScopeTokens[i];
                tokens[i] = token;
                if (iterationScopeIndexes.Contains(i))
                {
                    scopes[i] = new Dictionary<string, LangValueType>(manager.Scopes[i]);
                }
                else
                {
                    if (!_slots.TryGetValue(token, out var slot))
                    {
                        slot = new Slot { Bindings = manager.Scopes[i] };
                        _slots[token] = slot;
                    }

                    scopes[i] = slot.Bindings;
                }
            }
        }

        if (!_listening && manager.Scopes.Count > 1)
        {
            manager.AddFramePoppingListener(this);
            _listening = true;
        }

        return new FrameCaptureHandle(this, scopes, tokens);
    }

    void IFramePoppingListener.OnFramePopping(VariateManager manager)
    {
        if (!ReferenceEquals(manager, _home))
        {
            return;
        }

        lock (_gate)
        {
            var poppedIndex = manager.Scopes.Count - 1;
            if (poppedIndex >= 0 && poppedIndex < manager.ScopeTokens.Count &&
                _slots.TryGetValue(manager.ScopeTokens[poppedIndex], out var slot))
            {
                slot.Popped = true;
            }
        }

        // 只剩全局作用域时不会再出现需要接管的局部帧：
        // 立即注销并从管理器解绑，保证宿主管理器存活时不会累积历史捕获。
        if (manager.Scopes.Count == 2)
        {
            if (_listening)
            {
                manager.RemoveFramePoppingListener(this);
                _listening = false;
            }

            manager.ReleaseCapturedFrame(this);
        }
    }

    bool IFramePoppingListener.RetainsPoppedScope(VariateManager manager)
    {
        var poppedIndex = manager.Scopes.Count - 1;
        if (poppedIndex < 0 || poppedIndex >= manager.ScopeTokens.Count)
        {
            return false;
        }

        lock (_gate)
        {
            return _slots.TryGetValue(manager.ScopeTokens[poppedIndex], out var slot) && slot.Popped;
        }
    }

    internal VariateManager CreateView(
        Dictionary<string, LangValueType>[] scopes,
        object[] tokens)
    {
        var view = new VariateManager
        {
            LangInfo = _home.LangInfo,
            Path = _home.Path,
            Interpreter = _home.Interpreter,
            StandardLibraries = _home.StandardLibraries,
            IsFunc = _home.IsFunc,
            CurrentFunctionReturnType = _home.CurrentFunctionReturnType,
            CurrentFunctionTypeArgumentMapping = _home.CurrentFunctionTypeArgumentMapping,
            DebugHook = _home.DebugHook
        };

        view.Scopes.Clear();
        view.ScopeTokens.Clear();
        foreach (var scope in scopes)
        {
            view.Scopes.Add(scope);
        }

        foreach (var token in tokens)
        {
            view.ScopeTokens.Add(token);
        }

        view.AddImportInfoRange(_home.ImportInfos);
        return view;
    }
}

/// <summary>
/// 一次捕获的作用域视图；据此从共享环境重建与捕获深度一致的作用域视图。
/// </summary>
internal sealed class FrameCaptureHandle
{
    private readonly CapturedFrameEnvironment _environment;
    private readonly Dictionary<string, LangValueType>[] _scopes;
    private readonly object[] _tokens;

    internal FrameCaptureHandle(
        CapturedFrameEnvironment environment,
        Dictionary<string, LangValueType>[] scopes,
        object[] tokens)
    {
        _environment = environment;
        _scopes = scopes;
        _tokens = tokens;
    }

    public VariateManager CreateView() => _environment.CreateView(_scopes, _tokens);
}
