using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Testing;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime.Testing;

/// <summary>内置测试装饰器类别。</summary>
public enum TestDecoratorKind
{
    Test,
    BeforeEach,
    AfterEach
}

/// <summary>一条已登记的测试或钩子。</summary>
public sealed record TestDecoratorEntry(TestDecoratorKind Kind, string Name, Action Action);

/// <summary>
/// 单次执行会话的 @test / @beforeEach / @afterEach 登记表。
/// 通过 <see cref="TestDecoratorRegistry.PushSession"/> 按执行会话隔离。
/// </summary>
public sealed class TestDecoratorSession
{
    private readonly List<TestDecoratorEntry> _tests = [];
    private readonly List<TestDecoratorEntry> _beforeEach = [];
    private readonly List<TestDecoratorEntry> _afterEach = [];

    public IReadOnlyList<TestDecoratorEntry> Tests => _tests;
    public IReadOnlyList<TestDecoratorEntry> BeforeEach => _beforeEach;
    public IReadOnlyList<TestDecoratorEntry> AfterEach => _afterEach;

    internal void Register(TestDecoratorKind kind, string name, Action action)
    {
        var list = kind switch
        {
            TestDecoratorKind.Test => _tests,
            TestDecoratorKind.BeforeEach => _beforeEach,
            _ => _afterEach
        };
        var existingIndex = list.FindIndex(entry => string.Equals(entry.Name, name, StringComparison.Ordinal));
        var entry = new TestDecoratorEntry(kind, name, action);
        if (existingIndex >= 0) list[existingIndex] = entry;
        else list.Add(entry);
    }
}

/// <summary>
/// @test / @beforeEach / @afterEach 装饰器识别与登记入口。
/// 装饰器本身不包装函数，而是把调用包装登记到当前执行会话；按执行会话隔离，不污染其他运行。
/// </summary>
public static class TestDecoratorRegistry
{
    private static readonly AsyncLocal<TestDecoratorSession?> PushedSession = new();
    private static readonly ConditionalWeakTable<object, TestDecoratorSession> AmbientSessions = new();
    private static readonly AsyncLocal<int> SuppressionDepth = new();

    /// <summary>当前是否处于仅做类型检查/编译登记的上下文，不应产生测试登记副作用。</summary>
    public static bool IsRegistrationSuppressed => SuppressionDepth.Value > 0;

    /// <summary>在作用域内临时屏蔽测试装饰器登记（供编译期类型检查遍历 AST 使用）。</summary>
    public static IDisposable SuppressRegistration()
    {
        SuppressionDepth.Value++;
        return new SuppressionScope();
    }

    /// <summary>当前执行会话的登记表：优先使用宿主压入的会话，否则按执行上下文键隔离。</summary>
    public static TestDecoratorSession ActiveSession =>
        PushedSession.Value ?? AmbientSessions.GetValue(
            ExecutionSessionContext.ResolveKey(), static _ => new TestDecoratorSession());

    /// <summary>压入一个测试文件会话，释放时恢复上一个会话。</summary>
    public static IDisposable PushSession(TestDecoratorSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var previous = PushedSession.Value;
        PushedSession.Value = session;
        return new SessionScope(previous);
    }

    /// <summary>尝试解析内置测试装饰器名称。</summary>
    public static bool TryParseKind(string name, out TestDecoratorKind kind)
    {
        switch (name.Trim().ToLowerInvariant())
        {
            case "test":
                kind = TestDecoratorKind.Test;
                return true;
            case "beforeeach":
            case "before_each":
                kind = TestDecoratorKind.BeforeEach;
                return true;
            case "aftereach":
            case "after_each":
                kind = TestDecoratorKind.AfterEach;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    /// <summary>把装饰器列表拆成内置测试装饰器与仍需用户函数处理的普通装饰器。</summary>
    public static List<TestDecoratorKind> SplitBuiltinDecorators(
        IReadOnlyList<FunctionDecorator>? decorators,
        out List<FunctionDecorator>? remaining)
    {
        var builtins = new List<TestDecoratorKind>();
        if (decorators is null || decorators.Count == 0)
        {
            remaining = decorators is null ? null : [.. decorators];
            return builtins;
        }

        remaining = [];
        foreach (var decorator in decorators)
        {
            if (TryParseKind(decorator.Name, out var kind))
                builtins.Add(kind);
            else
                remaining.Add(decorator);
        }

        if (remaining.Count == 0) remaining = null;
        return builtins;
    }

    /// <summary>解释器模式：登记测试/钩子动作。</summary>
    public static void RegisterInterpreter(IReadOnlyList<TestDecoratorKind> kinds, string functionName,
        LangValueType function, VariateManager manager)
    {
        if (kinds.Count == 0 || IsRegistrationSuppressed) return;
        var position = function.Position;
        void Invoke()
        {
            object? result;
            switch (function)
            {
                case AsyncFuncLangValue asyncFunc:
                    result = asyncFunc.RunAsync(manager, []);
                    break;
                case FuncLangValue func:
                    result = func.Run(manager, [], null, position);
                    break;
                default:
                    throw new TypeError(position, "function", function.TypeToString());
            }

            CallbackCompletion.Wait(result);
        }

        foreach (var kind in kinds)
            ActiveSession.Register(kind, functionName, Invoke);
    }

    /// <summary>IL 模式：登记单个内置测试装饰器。</summary>
    public static void RegisterIl(TestDecoratorKind kind, string functionName, object? callable) =>
        RegisterIl([kind], functionName, callable);

    /// <summary>IL 模式：登记基于 IlCallable 的测试/钩子动作。</summary>
    public static void RegisterIl(IReadOnlyList<TestDecoratorKind> kinds, string functionName, object? callable)
    {
        if (kinds.Count == 0 || IsRegistrationSuppressed) return;
        void Invoke()
        {
            var result = IlDynamicIntrinsics.InvokeCallable(callable, [], [], default);
            CallbackCompletion.Wait(result);
        }

        foreach (var kind in kinds)
            ActiveSession.Register(kind, functionName, Invoke);
    }

    /// <summary>登记已绑定后端调用的测试/钩子动作（虚拟机等由后端自行构造动作）。</summary>
    public static void RegisterAction(string kindName, string functionName, Action action)
    {
        if (IsRegistrationSuppressed) return;
        if (!TryParseKind(kindName, out var kind))
            throw new ArgumentException($"未知的测试装饰器类别 '{kindName}'", nameof(kindName));
        ActiveSession.Register(kind, functionName, action);
    }

    private sealed class SessionScope(TestDecoratorSession? previous) : IDisposable
    {
        public void Dispose() => PushedSession.Value = previous;
    }

    private sealed class SuppressionScope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            SuppressionDepth.Value = Math.Max(0, SuppressionDepth.Value - 1);
        }
    }
}
