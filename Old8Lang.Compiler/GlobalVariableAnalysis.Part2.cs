using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;
using Old8Lang.LangParser;
using Old8Lang.Semantic;

namespace Old8Lang.Compiler;

/// <summary>Partial implementation split from GlobalVariableAnalysis.</summary>
public static partial class GlobalVariableAnalysis
{

    /// <summary>
    /// 递归收集 AST 子树中的自由标识符名称。
    /// 进入函数、方法或 lambda 作用域时，形参与成员声明名不算对顶层变量的引用，
    /// 否则同名形参会把顶层变量误提升为 object 槽位。
    /// </summary>
    private static void CollectIdentifiers(IOldLangTree root, HashSet<string> names)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(object? Node, HashSet<string> Bound)>();
        var children = new List<object>();
        stack.Push((root, []));

        while (stack.Count > 0)
        {
            var (current, bound) = stack.Pop();
            if (current is null || current is string || !visited.Add(current))
            {
                continue;
            }

            if (current is LangId id)
            {
                if (!string.IsNullOrEmpty(id.IdName) && !bound.Contains(id.IdName))
                {
                    names.Add(id.IdName);
                }

                // 形参默认值等子表达式仍按当前作用域收集。
                children.Clear();
                AppendChildren(id, children);
                for (var i = 0; i < children.Count; i++)
                {
                    stack.Push((children[i], bound));
                }

                continue;
            }

            var inner = bound;
            switch (current)
            {
                case FuncLangValue function:
                    inner = BindParameters(bound, function.Ids, function.Id?.IdName);
                    break;

                case AsyncFuncLangValue asyncFunction:
                    inner = BindParameters(bound, asyncFunction.Ids, asyncFunction.Id?.IdName);
                    break;

                case LambdaExpression lambda:
                    inner = BindParameters(bound, lambda.Parameters, lambda.Id?.IdName);
                    break;

                case FuncInit funcInit:
                    inner = BindParameters(bound, funcInit.Parameters, funcInit.Id?.IdName);
                    break;

                case AsyncFuncInit asyncFuncInit:
                    inner = BindParameters(bound, asyncFuncInit.Parameters, asyncFuncInit.Id?.IdName);
                    break;

                case FunctionSyntax syntax:
                    inner = BindParameters(bound, syntax.Parameters, syntax.Id?.IdName);
                    break;

                case ClassFuncInitStatement classFunction:
                {
                    var methodBound = BindParameters(
                        bound, classFunction.Function.Parameters, classFunction.Id.IdName);
                    children.Clear();
                    AppendChildren(classFunction.Function, children);
                    for (var i = 0; i < children.Count; i++)
                    {
                        stack.Push((children[i], methodBound));
                    }

                    continue;
                }

                case ClassFieldSetStatement classField:
                {
                    var fieldBound = BindMemberName(bound, classField.Id.IdName);
                    if (classField.Value is not null)
                    {
                        stack.Push((classField.Value, fieldBound));
                    }

                    continue;
                }
            }

            children.Clear();
            AppendChildren(current, children);
            for (var i = 0; i < children.Count; i++)
            {
                stack.Push((children[i], inner));
            }
        }
    }

    private static HashSet<string> BindParameters(
        HashSet<string> bound, List<LangId>? parameters, string? declarationName)
    {
        var inner = new HashSet<string>(bound, StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(declarationName))
        {
            inner.Add(declarationName);
        }

        if (parameters is null)
        {
            return inner;
        }

        foreach (var parameter in parameters)
        {
            if (!string.IsNullOrEmpty(parameter.IdName))
            {
                inner.Add(parameter.IdName);
            }
        }

        return inner;
    }

    private static HashSet<string> BindMemberName(HashSet<string> bound, string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return bound;
        }

        return new HashSet<string>(bound, StringComparer.Ordinal) { name };
    }

    /// <summary>
    /// 通用 AST 遍历。访问回调返回 true 表示不再深入该节点的子节点。
    /// </summary>
    private static void WalkTree(object? root, Func<IOldLangTree, bool> visit)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        var children = new List<object>();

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

            if (current is IOldLangTree tree && visit(tree))
            {
                continue;
            }

            children.Clear();
            AppendChildren(current, children);
            for (var i = 0; i < children.Count; i++)
            {
                stack.Push(children[i]);
            }
        }
    }

    private static void AppendChildren(object node, List<object> target)
        => AstTreeChildEnumerator.AppendChildren(node, target,
            value => value is SelectCase selectCase ? EnumerateSelectCase(selectCase) : null);

    /// <summary>
    /// 展开 <see cref="SelectCase"/> 中会在函数体内求值的子表达式。
    /// </summary>
    private static IEnumerable<object> EnumerateSelectCase(SelectCase selectCase)
    {
        yield return selectCase.ChannelExpression;
        if (selectCase.SendValueExpression is not null)
        {
            yield return selectCase.SendValueExpression;
        }

        yield return selectCase.BlockStatement;
    }

    /// <summary>
    /// 推断顶层变量的静态类型。多次迭代以处理前向引用（例如变量由稍后定义的函数初始化）。
    /// </summary>
    private static void InferTopLevelTypes(
        List<TopLevelAssignment> assignments,
        List<FuncLangValue> functions,
        GlobalVariableScope scope,
        string path,
        ILangInterpreter interpreter,
        HashSet<string> pinnedToObjectNames)
    {
        var analysisLocal = new LocalManager
        {
            FilePath = path,
            Interpreter = interpreter,
            Globals = scope
        };
        Compiler.RegisterGlobalStaticClasses(analysisLocal);

        foreach (var assignment in assignments)
        {
            analysisLocal.LocalVarTypes[assignment.Name] = typeof(object);
        }

        // 预先登记顶层函数的返回类型，使 `g <- f()` 这类初始化表达式也能推断出类型。
        foreach (var function in functions)
        {
            if (function.Id is null)
            {
                continue;
            }

            var returnType = function.Id.Accept(new TypeInferenceVisitor(analysisLocal));
            if (returnType is not null && returnType != typeof(void))
            {
                analysisLocal.LocalDelegateReturnTypes.TryAdd(function.Id.IdName, returnType);
            }
        }

        var decided = new HashSet<string>(StringComparer.Ordinal);

        for (var pass = 0; pass < 4; pass++)
        {
            var changed = false;

            foreach (var assignment in assignments)
            {
                // 选择性导入入口槽位会先写入导入值（可能是任意类型），再被顶层跨类型重赋值，
                // 类型推断不能按某一次赋值把槽位收窄，否则导入值读取会 InvalidCastException。
                if (pinnedToObjectNames.Contains(assignment.Name))
                {
                    scope.Types[assignment.Name] = typeof(object);
                    decided.Add(assignment.Name);
                    analysisLocal.LocalVarTypes[assignment.Name] = typeof(object);
                    continue;
                }

                Type? type = null;
                var keepStorageType = false;

                if (!string.IsNullOrEmpty(assignment.Id.AssumptionType))
                {
                    var annotated = assignment.Id.Accept(new TypeInferenceVisitor(analysisLocal));
                    if (annotated is not null && annotated != typeof(void))
                    {
                        // 可空值类型用 object 承载 null；该结论不能被右值推断覆盖。
                        type = IlReturnTypeHelper.ResolveStorage(annotated, assignment.Id.AssumptionType);
                        keepStorageType = type != annotated;
                    }
                }

                if (!keepStorageType && (type is null || type == typeof(object) || type == typeof(void)))
                {
                    type = assignment.Value.Accept(new TypeInferenceVisitor(analysisLocal));
                }

                if (type is null || type == typeof(void))
                {
                    type = typeof(object);
                }

                scope.Types.TryGetValue(assignment.Name, out var existing);
                var firstDecision = !decided.Contains(assignment.Name);
                var merged = firstDecision || keepStorageType
                    ? type
                    : MergeStorageType(existing ?? typeof(object), type);
                if (merged != existing)
                {
                    scope.Types[assignment.Name] = merged;
                    changed = true;
                }

                decided.Add(assignment.Name);
                analysisLocal.LocalVarTypes[assignment.Name] = scope.Types[assignment.Name];
            }

            if (!changed)
            {
                break;
            }
        }
    }

    /// <summary>
    /// 合并同一全局变量多路写入的存储类型。类型不一致、或出现 object（含 null 起步）时保持 object。
    /// </summary>
    private static Type MergeStorageType(Type existing, Type incoming)
    {
        if (existing == incoming)
        {
            return existing;
        }

        if (existing == typeof(object) || incoming == typeof(object))
        {
            return typeof(object);
        }

        // int 与 double 可安全共存于 double 槽位；其余不一致一律退化为 object。
        if ((existing == typeof(int) && incoming == typeof(double)) ||
            (existing == typeof(double) && incoming == typeof(int)))
        {
            return typeof(double);
        }

        return typeof(object);
    }

    /// <summary>
    /// 扫描整个程序（含函数、lambda、类方法体）中对已声明顶层变量的赋值，
    /// 把写入类型保守并入全局槽位类型。
    /// </summary>
    private static void MergeGlobalWriteTypes(
        BlockStatement program,
        List<TopLevelAssignment> assignments,
        GlobalVariableScope scope,
        string path,
        ILangInterpreter interpreter)
    {
        var declaredNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assignment in assignments)
        {
            declaredNames.Add(assignment.Name);
        }
        if (declaredNames.Count == 0)
        {
            return;
        }

        var analysisLocal = new LocalManager
        {
            FilePath = path,
            Interpreter = interpreter,
            Globals = scope
        };
        Compiler.RegisterGlobalStaticClasses(analysisLocal);

        foreach (var (name, type) in scope.Types)
        {
            analysisLocal.LocalVarTypes[name] = type;
        }

        WalkTree(program, node =>
        {
            if (node is not SetStatement set || set.Id is not { } id ||
                string.IsNullOrEmpty(id.IdName) || !declaredNames.Contains(id.IdName))
            {
                return false;
            }

            Type? writeType = null;
            if (!string.IsNullOrEmpty(id.AssumptionType))
            {
                var annotated = id.Accept(new TypeInferenceVisitor(analysisLocal));
                if (annotated is not null && annotated != typeof(void))
                {
                    writeType = IlReturnTypeHelper.ResolveStorage(annotated, id.AssumptionType);
                }
            }

            writeType ??= set.Value.Accept(new TypeInferenceVisitor(analysisLocal));

            // 函数体内的局部类型信息在分析阶段不完整，未知类型按 object 保守处理。
            if (writeType is null || writeType == typeof(void))
            {
                writeType = typeof(object);
            }

            var existing = scope.GetType(id.IdName);
            scope.Types[id.IdName] = MergeStorageType(existing, writeType);
            return false;
        });
    }
}
