using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;

namespace Old8Lang.Compiler;

/// <summary>
/// 一次编译内与 `del` 相关的名称集合。
/// </summary>
/// <remarks>
/// 分析必须保守：任意作用域里出现 `del name`，同名绑定在各后端都按「可能被删除」处理。
/// 未使用 `del` 的程序得到空集合，普通变量访问不增加任何状态检查。
/// <para>
/// <see cref="ReadonlyNames"/> 只收顶层（函数/类体之外）的 `const` 声明名：
/// 顶层 `const` 是全局槽位绑定，函数体里写同名全局槽位时据此拒绝；
/// 函数体内的 `const` 是局部绑定，由各后端在声明点登记到所在作用域，不进入本集合。
/// </para>
/// </remarks>
public sealed record DeletionScope(IReadOnlySet<string> DeletedNames, IReadOnlySet<string> ReadonlyNames)
{
    public static readonly DeletionScope Empty =
        new(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
}

/// <summary>
/// 扫描 AST 收集 `del` 目标名与顶层 `const` 声明名，供 IL/VM 编译期保守分析。
/// </summary>
/// <remarks>
/// `del` 仍然全局保守：任意作用域里的 `del name` 都让同名绑定在各后端按「可能被删除」处理。
/// `const` 只收集**函数/类体之外**的声明：函数体内的 `const` 是函数局部绑定，
/// 由各后端在编译声明点时登记到所在函数作用域，不能泄漏成全局只读名。
/// </remarks>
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
            if (node is DelStatement del && !string.IsNullOrEmpty(del.Id.IdName))
            {
                deleted.Add(del.Id.IdName);
            }
        }, descendIntoFunctionScopes: true);

        WalkTree(program, node =>
        {
            if (node is SetStatement { Id: { } id } && IsConstAnnotation(id.AssumptionType))
            {
                readOnly.Add(id.IdName);
            }
        }, descendIntoFunctionScopes: false);

        return new DeletionScope(deleted, readOnly);
    }

    /// <summary>
    /// 该节点是否开启新的声明作用域（函数体、lambda 体、类体）。
    /// 顶层 `const` 分析在这些节点处停止下沉。
    /// </summary>
    private static bool IsDeclarationScopeBoundary(IOldLangTree node) =>
        node is FuncInit or AsyncFuncInit or ClassInit or ClassFuncInitStatement
            or LambdaExpression or FuncLangValue or AsyncFuncLangValue;

    public static bool IsConstAnnotation(string? annotation) =>
        !string.IsNullOrEmpty(annotation) &&
        (annotation.Equals("const", StringComparison.OrdinalIgnoreCase) ||
         annotation.StartsWith("const ", StringComparison.OrdinalIgnoreCase));

    private static void WalkTree(object? root, Action<IOldLangTree> visit, bool descendIntoFunctionScopes)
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

                // 函数/类体是新的声明作用域：顶层 `const` 分析不进入其内部。
                if (!descendIntoFunctionScopes && IsDeclarationScopeBoundary(tree))
                {
                    continue;
                }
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
