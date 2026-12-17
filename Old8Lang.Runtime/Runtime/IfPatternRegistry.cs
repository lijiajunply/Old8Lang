using Old8Lang.AST.Expression;

namespace Old8Lang.Runtime;

/// <summary>IL 后端条件模式注册表：编译期登记 AST，运行期复用共享匹配语义。</summary>
public static class IfPatternRegistry
{
    private static readonly Dictionary<int, PatternConditionExpression> Patterns = [];
    private static readonly Lock RegistryLock = new();
    private static int _nextId;

    public static int Register(PatternConditionExpression node)
    {
        lock (RegistryLock)
        {
            var id = ++_nextId;
            Patterns[id] = node;
            return id;
        }
    }

    public static PatternConditionExpression? Get(int id)
    {
        lock (RegistryLock)
            return Patterns.TryGetValue(id, out var node) ? node : null;
    }

    public static bool TryMatch(int id, object? value, out object?[] bindings) =>
        IfPatternRuntime.TryMatchById(id, value, out bindings);
}
