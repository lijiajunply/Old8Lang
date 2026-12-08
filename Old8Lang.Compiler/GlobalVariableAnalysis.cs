using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Compiler;

/// <summary>
/// 分析顶层变量中哪些需要跨动态方法共享。
/// </summary>
public static class GlobalVariableAnalysis
{
    /// <summary>
    /// 扫描程序，收集顶层变量、静态类型，以及被函数体引用的变量名。
    /// </summary>
    public static GlobalVariableScope Analyze(BlockStatement program, string path, ILangInterpreter interpreter)
    {
        var scope = new GlobalVariableScope();

        try
        {
            var assignments = new List<TopLevelAssignment>();
            var functions = new List<FuncLangValue>();
            CollectTopLevelDeclarations(program, assignments, functions);

            if (assignments.Count == 0)
            {
                return scope;
            }

            foreach (var assignment in assignments)
            {
                scope.Types.TryAdd(assignment.Name, typeof(object));
            }

            var referencedNames = new HashSet<string>(StringComparer.Ordinal);
            CollectFunctionReferences(program, referencedNames);

            InferTopLevelTypes(assignments, functions, scope, path, interpreter);

            // 函数体对已声明全局的写入也参与保守类型合并：
            // null 写入或类型冲突必须把槽位保留为 object，不能按某个 int 写入收窄。
            MergeGlobalWriteTypes(program, assignments, scope, path, interpreter);

            foreach (var assignment in assignments)
            {
                if (referencedNames.Contains(assignment.Name))
                {
                    scope.SlotNames.Add(assignment.Name);
                }
            }
        }
        catch
        {
            // 分析失败时退回旧行为：所有顶层变量保持为局部变量，
            // 由后续编译阶段按原逻辑报告未声明变量。
            return new GlobalVariableScope();
        }

        return scope;
    }

    private sealed record TopLevelAssignment(string Name, LangId Id, LangExpression Value);

    /// <summary>
    /// 收集顶层作用域中的变量赋值和具名函数定义。函数、类、导入的体不属于顶层作用域。
    /// </summary>
    private static void CollectTopLevelDeclarations(
        OldStatement statement,
        List<TopLevelAssignment> assignments,
        List<FuncLangValue> functions)
    {
        switch (statement)
        {
            case BlockStatement block:
                foreach (var child in block.OtherStatements)
                {
                    CollectTopLevelDeclarations(child, assignments, functions);
                }

                return;

            case FuncInit funcInit:
                if (funcInit.GetFuncValue().Id is not null && funcInit.GetFuncValue().Method is null)
                {
                    functions.Add(funcInit.GetFuncValue());
                }

                return;

            case ClassInit:
            case ExtensionDeclaration:
            case ImportStatement:
            case NativeStatement:
            case ExternStatement:
                return;

            case SetStatement { Id: { } id } set when !string.IsNullOrEmpty(id.IdName):
                assignments.Add(new TopLevelAssignment(id.IdName, id, set.Value));
                return;

            default:
                // 控制流语句（if/for/while/try）的块在解释器中是子作用域：
                // 在其中首次赋值的变量不会成为顶层变量，因此不继续下探。
                return;
        }
    }

    /// <summary>
    /// 收集所有会在独立方法中执行的代码（具名函数、lambda、类字段初始化与方法）中出现的标识符。
    /// </summary>
    private static void CollectFunctionReferences(BlockStatement program, HashSet<string> names)
    {
        WalkTree(program, node =>
        {
            switch (node)
            {
                case FuncLangValue { Method: null } function:
                    // 包括参数默认值和函数体；它们都在独立的 DynamicMethod 中求值。
                    CollectIdentifiers(function, names);
                    return true;

                case LambdaExpression lambda:
                    // lambda 语法节点在求值时同样是独立 DynamicMethod，其中的顶层变量必须提升。
                    CollectIdentifiers(lambda, names);
                    return true;

                case FuncInit funcInit:
                    CollectIdentifiers(funcInit.Syntax, names);
                    return true;

                case AsyncFuncInit asyncFuncInit:
                    CollectIdentifiers(asyncFuncInit.Syntax, names);
                    return true;

                case ClassInit classInit:
                    // 字段初始化表达式与方法体编译进动态类型的方法，不能访问 OldLangRun 的局部变量。
                    CollectIdentifiers(classInit, names);
                    return true;

                case AsyncFuncLangValue asyncFunction:
                    CollectIdentifiers(asyncFunction, names);
                    return true;

                default:
                    return false;
            }
        });
    }

    /// <summary>
    /// 递归收集 AST 子树中的自由标识符名称。
    /// 进入函数、方法或 lambda 作用域时，形参与成员声明名不算对顶层变量的引用，
    /// 否则同名形参会把顶层变量误提升为 object 槽位。
    /// </summary>
    private static void CollectIdentifiers(IOldLangTree root, HashSet<string> names)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(object? Node, HashSet<string> Bound)>();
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
                foreach (var child in GetChildren(id))
                {
                    stack.Push((child, bound));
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
                    foreach (var child in GetChildren(classFunction.Function))
                    {
                        stack.Push((child, methodBound));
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

            foreach (var child in GetChildren(current))
            {
                stack.Push((child, inner));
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
                // 字典的键值对不是 IOldLangTree，需要单独展开；
                // 类方法的定义存放在 TypeTemplate 的字典中，必须从这里下探。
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

    /// <summary>
    /// 推断顶层变量的静态类型。多次迭代以处理前向引用（例如变量由稍后定义的函数初始化）。
    /// </summary>
    private static void InferTopLevelTypes(
        List<TopLevelAssignment> assignments,
        List<FuncLangValue> functions,
        GlobalVariableScope scope,
        string path,
        ILangInterpreter interpreter)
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
        var declaredNames = new HashSet<string>(
            assignments.Select(assignment => assignment.Name), StringComparer.Ordinal);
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
