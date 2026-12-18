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
        var scope = new GlobalVariableScope
        {
            // 入口程序也要记录 import 提升进来的模块变量（原始名 → 提供方隔离槽位），
            // 入口函数体才能像模块函数一样绑定到提供方模块的同一份存储（批次 50）。
            ActiveModuleImports = new Dictionary<string, string>(StringComparer.Ordinal)
        };

        try
        {
            var assignments = new List<TopLevelAssignment>();
            var functions = new List<FuncLangValue>();
            CollectTopLevelDeclarations(program, assignments, functions);

            foreach (var assignment in assignments)
            {
                scope.Types.TryAdd(assignment.Name, typeof(object));

                // 保留声明注解：后续无注解写入（含函数体写全局）继续按原注解校验（G1）。
                var annotation = assignment.Id.AssumptionType;
                if (!string.IsNullOrEmpty(annotation))
                {
                    scope.Annotations.TryAdd(assignment.Name, annotation.Trim());
                }
            }

            var referencedNames = new HashSet<string>(StringComparer.Ordinal);
            // 解析器确认源码里没有函数/类/lambda 时，独立方法体不存在，函数引用必然为空，
            // 跳过对全 AST 的反射扫描；手工构造的 AST 保持完整分析（SyntaxHints 为 Unknown）。
            if (!program.GetSyntaxHints().HasFlag(SyntaxFeatureHints.Scanned) ||
                program.GetSyntaxHints().HasFlag(SyntaxFeatureHints.FunctionLikeDeclaration))
            {
                CollectFunctionReferences(program, referencedNames);
            }

            // 选择性导入的入口本地名由入口函数在独立 DynamicMethod 中读取，
            // 即使入口没有同名顶层赋值也必须为它预留入口槽位；导入执行时把导出值写入该槽。
            var selectiveImportSlots = new HashSet<string>(StringComparer.Ordinal);
            if (referencedNames.Count > 0)
            {
                CollectSelectiveImportVariableSlots(program, path, interpreter, referencedNames, selectiveImportSlots);
            }
            foreach (var name in selectiveImportSlots)
            {
                scope.Types.TryAdd(name, typeof(object));
                scope.SlotNames.Add(name);
            }

            if (assignments.Count > 0)
            {
                InferTopLevelTypes(assignments, functions, scope, path, interpreter, selectiveImportSlots);

                // 函数体对已声明全局的写入也参与保守类型合并：
                // null 写入或类型冲突必须把槽位保留为 object，不能按某个 int 写入收窄。
                MergeGlobalWriteTypes(program, assignments, scope, path, interpreter);

                // 可能被 `del` 的全局在删除后注解失效，可能重新绑定 null 等任意值；
                // 槽位一律用 object，否则读回时按声明类型拆箱会把 null 变成默认值。
                var deletedNames = DeletionAnalysis.Current.Value?.DeletedNames;
                if (deletedNames is { Count: > 0 })
                {
                    foreach (var name in deletedNames)
                    {
                        if (scope.Types.ContainsKey(name))
                        {
                            scope.Types[name] = typeof(object);
                        }
                    }
                }

                foreach (var assignment in assignments)
                {
                    if (referencedNames.Contains(assignment.Name))
                    {
                        scope.SlotNames.Add(assignment.Name);
                    }
                }
            }
        }
        catch
        {
            // 分析失败时退回旧行为：所有顶层变量保持为局部变量，
            // 由后续编译阶段按原逻辑报告未声明变量。
            return new GlobalVariableScope
            {
                ActiveModuleImports = new Dictionary<string, string>(StringComparer.Ordinal)
            };
        }

        return scope;
    }

    private sealed record TopLevelAssignment(string Name, LangId Id, LangExpression Value);

    /// <summary>
    /// 收集顶层选择性导入中被入口函数引用的模块变量本地名。
    /// </summary>
    /// <remarks>
    /// 改名后的入口本地名（<c>import { base as b }</c> 的 <c>b</c>）不在模块导出名里，
    /// 现有预登记按源名过滤会跳过它。这里解析模块源码确认导出的是顶层变量后，
    /// 按入口本地名预留槽位，避免函数体编译成独立方法时看不到别名绑定。
    /// </remarks>
    private static void CollectSelectiveImportVariableSlots(
        BlockStatement program,
        string path,
        ILangInterpreter interpreter,
        HashSet<string> referencedNames,
        HashSet<string> slots)
    {
        var imports = new List<ImportStatement>();
        CollectTopLevelSelectiveImports(program, imports);
        if (imports.Count == 0)
        {
            return;
        }

        var standardLibraries = interpreter.Manager.StandardLibraries;
        var moduleVariablesByPath = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var import in imports)
        {
            if (import.GetModuleAlias() is not null || !import.FromClause ||
                import.IsDynamicImport || import.Specifiers.Count == 0)
            {
                continue;
            }

            if (standardLibraries.IsStandardLibrary(import.ImportString))
            {
                continue;
            }

            string moduleAbsolutePath;
            try
            {
                var resolution = new ModuleResolver(standardLibraries)
                    .ResolveModule(import.ImportString, path);
                if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
                {
                    continue;
                }

                moduleAbsolutePath = Path.GetFullPath(resolution.ResolvedPath);
            }
            catch
            {
                continue;
            }

            if (!moduleVariablesByPath.TryGetValue(moduleAbsolutePath, out var moduleVariables))
            {
                moduleVariables = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    BlockStatement? moduleBlock;
                    if (!interpreter.ModuleCache.TryGetValue(moduleAbsolutePath, out moduleBlock))
                    {
                        var isDirectory = Directory.Exists(moduleAbsolutePath);
                        var code = isDirectory
                            ? Apis.FromDirectory(moduleAbsolutePath)
                            : Apis.FromFile(moduleAbsolutePath);
                        var previousPath = interpreter.Manager.Path;
                        try
                        {
                            moduleBlock = interpreter.BuildModule(code, moduleAbsolutePath);
                        }
                        finally
                        {
                            interpreter.Manager.Path = previousPath;
                        }
                    }

                    if (moduleBlock is not null)
                    {
                        foreach (var statement in moduleBlock.OtherStatements)
                        {
                            CollectModuleAssignedNames(statement, moduleVariables);
                        }
                    }
                }
                catch
                {
                    // 解析失败交给真正的导入编译按原口径报错。
                }

                moduleVariablesByPath[moduleAbsolutePath] = moduleVariables;
            }

            if (moduleVariables.Count == 0)
            {
                continue;
            }

            foreach (var specifier in import.Specifiers)
            {
                if (string.IsNullOrEmpty(specifier.Name) || string.IsNullOrEmpty(specifier.Alias))
                {
                    continue;
                }

                if (moduleVariables.Contains(specifier.Name) &&
                    referencedNames.Contains(specifier.Alias))
                {
                    slots.Add(specifier.Alias);
                }
            }
        }
    }

    private static void CollectTopLevelSelectiveImports(OldStatement statement, List<ImportStatement> imports)
    {
        switch (statement)
        {
            case BlockStatement block:
                foreach (var declaration in block.ImportStatements)
                {
                    if (declaration is ImportStatement import)
                    {
                        imports.Add(import);
                    }
                }

                foreach (var child in block.OtherStatements)
                {
                    CollectTopLevelSelectiveImports(child, imports);
                }

                return;

            case ImportStatement import:
                imports.Add(import);
                return;
        }
    }

    private static void CollectModuleAssignedNames(OldStatement statement, HashSet<string> names)
    {
        switch (statement)
        {
            case SetStatement { Id: { } id } when !string.IsNullOrEmpty(id.IdName):
                names.Add(id.IdName);
                return;
            case FuncInit or AsyncFuncInit or ClassInit or ClassFuncInitStatement or ClassFieldSetStatement
                or ExtensionDeclaration or ImportStatement or NativeStatement or ExternStatement or EnumInit:
                return;
        }

        for (var i = 0; i < statement.Count; i++)
        {
            if (statement[i] is { } child)
            {
                CollectModuleAssignedNames(child, names);
            }
        }
    }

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
    /// 收集函数体中引用的自由标识符（形参、函数自身名字与嵌套声明都已绑定）。
    /// </summary>
    internal static HashSet<string> CollectFreeNames(IOldLangTree root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectIdentifiers(root, names);
        return names;
    }

    /// <summary>
    /// 判断 AST 子树是否词法引用当前实例（<c>this</c>）。
    /// 嵌套函数/lambda 中的 <c>this</c> 仍指外层实例，因此照常深入；
    /// 嵌套类声明有自己的 <c>this</c>，不参与判断。
    /// </summary>
    internal static bool ReferencesThis(IOldLangTree root)
    {
        var references = false;
        WalkTree(root, tree =>
        {
            switch (tree)
            {
                case ClassInit:
                    return true;
                case ThisExpression:
                case LangId { IdName: "this" }:
                    references = true;
                    return true;
                default:
                    return false;
            }
        });
        return references;
    }

    /// <summary>
    /// 收集函数体（不含嵌套函数/lambda/类自身作用域）中会建立局部绑定的名字：
    /// <c>SetStatement</c> 的目标名与 for-in 循环变量。
    /// 这些名字在函数体内稍后赋值时成为该函数的局部变量。
    /// </summary>
    internal static HashSet<string> CollectAssignedLocalNames(IOldLangTree body)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        WalkTree(body, tree =>
        {
            switch (tree)
            {
                case FuncInit:
                case AsyncFuncInit:
                case FuncLangValue:
                case AsyncFuncLangValue:
                case LambdaExpression:
                case ClassInit:
                    // 嵌套函数/lambda/类内部的赋值属于其自身作用域。
                    return true;

                case SetStatement { Id: { } id } when !string.IsNullOrEmpty(id.IdName):
                    names.Add(id.IdName);
                    return false;

                case ForInStatement forIn when !string.IsNullOrEmpty(forIn.Id.IdName):
                    names.Add(forIn.Id.IdName);
                    return false;

                default:
                    return false;
            }
        });
        return names;
    }

    /// <summary>
    /// 判断 AST 子树的任意位置是否出现指定名字的标识符引用（不做作用域绑定判断）。
    /// 成员位置的名字（<c>b.get</c> 的 <c>get</c>、<c>b.c</c> 的 <c>c</c>）不是对同名函数的引用，
    /// 遍历时跳过，避免与嵌套函数同名时误判为自递归。
    /// </summary>
    internal static bool ReferencesName(IOldLangTree root, string name)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        var children = new List<object>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (current is null || current is string || !visited.Add(current))
            {
                continue;
            }

            if (current is LangId id)
            {
                if (id.IdName == name)
                {
                    return true;
                }

                children.Clear();
                AppendChildren(id, children);
                for (var i = 0; i < children.Count; i++)
                {
                    stack.Push(children[i]);
                }

                continue;
            }

            if (current is Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } operation)
            {
                if (operation.Left is not null)
                {
                    stack.Push(operation.Left);
                }
                switch (operation.Right)
                {
                    // 成员调用的参数仍参与引用判断，成员名本身不算。
                    case Instance instance:
                        foreach (var argument in instance.Ids)
                        {
                            if (argument is not null)
                            {
                                stack.Push(argument);
                            }
                        }

                        foreach (var namedArgument in instance.NamedArgs)
                        {
                            stack.Push(namedArgument);
                        }

                        break;
                    case LangId:
                        break;
                    default:
                        if (operation.Right is not null)
                        {
                            stack.Push(operation.Right);
                        }

                        break;
                }

                continue;
            }

            children.Clear();
            AppendChildren(current, children);
            for (var i = 0; i < children.Count; i++)
            {
                stack.Push(children[i]);
            }
        }

        return false;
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
