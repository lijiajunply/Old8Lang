using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Compiler;

/// <summary>
/// 一次编译内与 `del` 相关的名称集合。
/// </summary>
/// <remarks>
/// 分析必须保守：任意作用域里出现 `del name`，同名绑定在各后端都按「可能被删除」处理。
/// 未使用 `del` 的程序得到空集合，普通变量访问不增加任何状态检查。
/// </remarks>
public sealed record DeletionScope(IReadOnlySet<string> DeletedNames, IReadOnlySet<string> ReadonlyNames)
{
    public static readonly DeletionScope Empty =
        new(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
}

/// <summary>
/// 扫描 AST 收集 `del` 目标名与 `const` 声明名，供 IL/VM 编译期保守分析。
/// </summary>
public static class DeletionAnalysis
{
    /// <summary>
    /// 当前正在编译的程序的删除分析结果；子作用域创建 LocalManager 时自动继承。
    /// </summary>
    public static readonly AsyncLocal<DeletionScope?> Current = new();

    public static DeletionScope Analyze(BlockStatement program)
    {
        var deleted = new HashSet<string>(StringComparer.Ordinal);
        var readOnly = new HashSet<string>(StringComparer.Ordinal);

        WalkTree(program, node =>
        {
            switch (node)
            {
                case DelStatement del when !string.IsNullOrEmpty(del.Id.IdName):
                    deleted.Add(del.Id.IdName);
                    break;
                case SetStatement { Id: { } id } when IsConstAnnotation(id.AssumptionType):
                    readOnly.Add(id.IdName);
                    break;
            }
        });

        return new DeletionScope(deleted, readOnly);
    }

    public static bool IsConstAnnotation(string? annotation) =>
        !string.IsNullOrEmpty(annotation) &&
        (annotation.Equals("const", StringComparison.OrdinalIgnoreCase) ||
         annotation.StartsWith("const ", StringComparison.OrdinalIgnoreCase));

    private static void WalkTree(object? root, Action<IOldLangTree> visit)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();

        if (root is not null)
        {
            stack.Push(root);
        }

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (current is null || current is string || !visited.Add(current))
            {
                continue;
            }

            if (current is IOldLangTree tree)
            {
                visit(tree);
            }

            foreach (var child in GetChildren(current))
            {
                stack.Push(child);
            }
        }
    }

    private static IEnumerable<object> GetChildren(object node)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var type = node.GetType();

        foreach (var property in type.GetProperties(flags))
        {
            if (property.GetIndexParameters().Length != 0)
            {
                continue;
            }

            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch
            {
                continue;
            }

            foreach (var child in EnumerateTrees(value))
            {
                yield return child;
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            object? value;
            try
            {
                value = field.GetValue(node);
            }
            catch
            {
                continue;
            }

            foreach (var child in EnumerateTrees(value))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<object> EnumerateTrees(object? value)
    {
        switch (value)
        {
            case null:
            case string:
                yield break;
            case IOldLangTree tree:
                yield return tree;
                yield break;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key is IOldLangTree keyTree)
                    {
                        yield return keyTree;
                    }

                    if (entry.Value is IOldLangTree valueTree)
                    {
                        yield return valueTree;
                    }
                }

                yield break;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                {
                    if (item is IOldLangTree itemTree)
                    {
                        yield return itemTree;
                    }
                }

                yield break;
        }
    }
}
