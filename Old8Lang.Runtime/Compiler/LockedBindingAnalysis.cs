using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;

namespace Old8Lang.Compiler;

/// <summary>
/// 编译前扫描顶层代码里的 <c>lock(标识符)</c> 调用，收集被锁定的绑定名（T10）。
/// </summary>
/// <remarks>
/// IL/VM 的 del 检查在编译期完成，而函数体通常先于顶层语句编译：只靠顺序登记
/// 会漏掉「顶层 lock 之后、函数体里 del 同名全局」的情况。因此先扫描顶层代码，
/// 调用方再按「是否全局绑定」过滤。函数、lambda 与类体内部跳过——它们内部的 lock
/// 在各自编译时顺序登记，形参/局部变量同名遮蔽不会被误判。
/// 与 <see cref="DeletionAnalysis"/> 一样属于保守的编译期分析。
/// </remarks>
public static class LockedBindingAnalysis
{
    /// <summary>
    /// 收集顶层代码中 <c>lock(标识符)</c> 的目标名（不区分该名字是否全局）。
    /// </summary>
    public static HashSet<string> CollectTopLevelLockedNames(BlockStatement program)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        WalkSkippingNestedUnits(program, node =>
        {
            // 源码里的 lock(x) 解析为 CallExpression，Instance 只在编译期由
            // CallExpression 适配产生，两种形态都要识别。
            if (node is CallExpression call &&
                (call.Id.IdName == "Lock" || call.Id.IdName == "lock") &&
                call.Arguments.Count == 1 && call.Arguments[0] is LangId callArg)
            {
                names.Add(callArg.IdName);
            }
            else if (node is FunctionCallExpression funcCall &&
                     funcCall.FunctionExpression is LangId fn &&
                     (fn.IdName == "Lock" || fn.IdName == "lock") &&
                     funcCall.Arguments.Count == 1 && funcCall.Arguments[0] is LangId arg)
            {
                names.Add(arg.IdName);
            }
            else if (node is Instance instance &&
                     (instance.Id.IdName == "Lock" || instance.Id.IdName == "lock") &&
                     instance.Ids.Count == 1 && instance.Ids[0] is LangId id)
            {
                names.Add(id.IdName);
            }
        });

        return names;
    }

    private static bool IsNestedExecutionUnit(object node) => node switch
    {
        FuncLangValue => true,
        AsyncFuncLangValue => true,
        LambdaExpression => true,
        FuncInit => true,
        AsyncFuncInit => true,
        ClassInit => true,
        _ => false
    };

    private static void WalkSkippingNestedUnits(object? root, Action<IOldLangTree> visit)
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

            if (!ReferenceEquals(current, root) && IsNestedExecutionUnit(current))
            {
                continue;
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
