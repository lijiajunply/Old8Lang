using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.ExternProviders;
using Old8Lang.ModuleSystem.Core;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

partial class InterpreterVisitor
{
    /// <summary>
    /// 访问 CaseStatement 节点
    /// </summary>
    public LangValueType VisitCaseStatement(CaseStatement node)
    {
        node.BlockStatement.Accept(this);
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 TryStatement 节点
    /// </summary>
    public LangValueType VisitTryStatement(TryStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 YieldStatement 节点
    /// </summary>
    public LangValueType VisitYieldStatement(YieldStatement node)
    {

        // 计算yield表达式的值
        var yieldValue = node.YieldExpression.Accept(this);

        // 通过生成器上下文设置yield值和标志
        var genContext = manager.GeneratorContext;
        if (genContext is not null)
        {
            genContext.CurrentValue = yieldValue;
            genContext.HasYielded = true;

            // 保存当前执行路径与活跃异常处理器，以便下次从这里恢复
            genContext.ExecutionPath = genContext.GetCurrentPath() + "/yield";
            genContext.ErrorHandlerSnapshot = LangErrorRuntime.CaptureHandlerSnapshot();
        }
        else
        {
            // 如果在非生成器上下文中使用yield，设置全局标志（用于兼容旧代码）
            manager.Result = yieldValue;
            manager.IsYield = true;
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ImportStatement 节点
    /// </summary>
    public LangValueType VisitImportStatement(ImportStatement node)
    {

        var moduleName = node.ImportString;

        // 动态导入处理
        if (node.IsDynamicImport)
        {
            node.HandleDynamicImport(manager);
            return new VoidLangValue();
        }

        // 懒导入处理
        if (node.IsLazy)
        {
            node.HandleLazyImport(manager);
            return new VoidLangValue();
        }

        var symbolAliases = node.Specifiers
            .Where(item => item.Name != item.Alias)
            .ToDictionary(item => item.Name, item => item.Alias);

        var options = new ImportOptions
        {
            IsFromClause = node.FromClause,
            ModuleAlias = node.ModuleAlias,
            ImportSpecifiers = [.. node.Specifiers.Select(item => item.Name)],
            SymbolAliases = symbolAliases.Count > 0 ? symbolAliases : null,
            IsLazy = node.IsLazy,
            IsSelective = node.IsSelective
        };

        var result = ImportStatementRuntimeExtensions.ModuleService.ImportModule(moduleName, manager, options);

        if (!result.IsSuccess)
        {
            if (result.Error is not null)
            {
                throw result.Error;
            }

            // 使用 ModuleResolutionResult 提供详细错误信息
            if (result.ResolutionResult is not null)
            {
                throw new ImportError(node, moduleName, result.ResolutionResult);
            }

            throw new ImportError(node, moduleName, "模块导入失败");
        }
    
    
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 NativeStatement 节点
    /// </summary>
    public LangValueType VisitNativeStatement(NativeStatement node)
    {

        // 使用 DllPathResolver 查找 DLL 路径
        string path;
        try
        {
            path = DllPathResolver.ResolveDllPath(
                node.DllName,
                null, // 不再使用 importPath
                manager.Path,
                manager.StandardLibraries);
        }
        catch (FileNotFoundException ex)
        {
            // 包装异常，添加源代码位置信息
            throw new ImportError(node.Position, $"导入原生库失败：\n{ex.Message}");
        }

        // 加载程序集并获取类型：默认加载上下文按规范路径复用，避免同类型出现两份程序集身份
        Assembly assembly;
        try
        {
            assembly = NativeAssemblyLoader.Load(path);
        }
        catch (Exception ex)
        {
            throw new ImportError(node.Position, $"加载 DLL 文件失败：{path}\n错误：{ex.Message}");
        }

        var type = assembly.GetType($"{node.DllName}.{node.ClassName}");

        if (!string.IsNullOrEmpty(node.Name))
        {
            type = assembly.GetType($"{node.Name}.{node.ClassName}");
            if (type is null)
            {
                type = Type.GetType($"{node.Name}.{node.ClassName}");
                if (type is null)
                    throw new TypeError(node, $"找不到类型 {node.Name}.{node.ClassName}");
            }

            manager.AddClassAndFunc(new NativeStaticAny(node.ClassName, type));
            return new VoidLangValue();
        }

        if (!string.IsNullOrEmpty(node.MethodName))
        {
            var methodInfo = type?.GetMethod(node.MethodName);
            if (methodInfo is null) throw new InvalidOperationError(node, $"找不到方法 {node.MethodName} 在 {node.ClassName} 类中");
            if (string.IsNullOrEmpty(node.NativeName))
                node.NativeName = node.MethodName;
            var func = new FuncLangValue(node.NativeName, methodInfo, node.GetFuncValue());
            manager.AddClassAndFunc(func);
            return new VoidLangValue();
        }

        // 处理批量导入所有方法：native "DllName" ClassName *
        if (node.ImportAll)
        {
            var methods = type?.GetMethods(BindingFlags.Public | BindingFlags.Static);
            if (methods is null || methods.Length == 0)
            {
                throw new InvalidOperationError(node, $"类 {node.ClassName} 中没有找到公共静态方法");
            }

            foreach (var method in methods)
            {
                // 过滤掉 Object 基类的方法
                if (method.DeclaringType == typeof(object))
                    continue;

                var func = new FuncLangValue(method.Name, method);
                manager.AddClassAndFunc(func);
            }

            return new VoidLangValue();
        }

        // 处理选择性导入多个方法：native "DllName" ClassName { Method1, Method2 }
        if (node.MethodList is { Count: > 0 })
        {
            foreach (var methodName in node.MethodList)
            {
                var methodInfo = type?.GetMethod(methodName);
                if (methodInfo is null)
                {
                    throw new InvalidOperationError(node, $"找不到方法 {methodName} 在 {node.ClassName} 类中");
                }

                var func = new FuncLangValue(methodName, methodInfo);
                manager.AddClassAndFunc(func);
            }

            return new VoidLangValue();
        }

        // 处理类导入（支持别名）：native "DllName" ClassName 或 native "DllName" ClassName as Alias
        var registerName = !string.IsNullOrEmpty(node.ClassAlias) ? node.ClassAlias : node.ClassName;
        var nativeClass = new NativeAnyLangValue(node.DllName, node.ClassName, path, registerName);
        var importInfo = (ImportInfo)nativeClass.Accept(this);
        manager.AddClassAndFunc(importInfo);
    
    
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 AsyncForInStatement 节点
    /// </summary>
    public LangValueType VisitAsyncForInStatement(AsyncForInStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 DeferStatement 节点
    /// </summary>
    public LangValueType VisitDeferStatement(DeferStatement node)
    {

        // defer语句不立即执行，而是注册到defer栈中
        // 由函数执行器负责在函数返回前执行
        manager.RegisterDefer(node.Statement);

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 SelectStatement 节点
    /// </summary>
    public LangValueType VisitSelectStatement(SelectStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 EnumInit 节点
    /// </summary>
    public LangValueType VisitEnumInit(EnumInit node)
    {

        // 检查枚举是否已存在
        var existingEnum = manager.GetAny(new LangId(node.EnumName));
        if (existingEnum is not null)
        {
            throw new DuplicateNameError(node, node.EnumName, "枚举");
        }

        // 计算枚举成员的实际值
        var enumValues = new Dictionary<string, int>();
        int currentValue = 0;

        foreach (var (memberName, memberValueExpr) in node.Members)
        {
            if (memberValueExpr is not null)
            {
                // 有显式赋值，计算表达式的值
                var result = memberValueExpr.Accept(this);
                if (result is IntLangValue intValue)
                {
                    currentValue = intValue.Value;
                }
                else
                {
                    throw new SyntaxError(node.Position, $"枚举成员 '{memberName}' 的值必须是整数");
                }
            }

            // 检查成员名是否重复
            if (!enumValues.TryAdd(memberName, currentValue))
            {
                throw new DuplicateNameError(node, memberName, "枚举成员");
            }

            currentValue++; // 下一个未赋值的成员值自动递增
        }

        // 创建枚举模板并注册
        var enumTemplate = new EnumTemplate(node.EnumName, enumValues, node.Position);
        manager.AddClassAndFunc(enumTemplate);

        // 注册枚举类型到类型系统
        try
        {
            TypeChecker.RegisterEnumType(node.EnumName, [.. enumValues.Keys]);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 类型注册失败不影响枚举定义的正常执行
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ExternStatement 节点
    /// </summary>
    public LangValueType VisitExternStatement(ExternStatement node)
    {

        // 宿主目录注入的注册表是唯一来源，未注册时与 VM 一致报可捕获的语言错误。
        var registry = manager.StandardLibraries.ExternProviders;
        if (!registry.TryCreateProvider(node.ExternType, out var provider) || provider is null)
        {
            throw new InvalidOperationError(node.Position,
                $"{node.ExternType} 类型的 extern 需要外部提供器；请在组合根注册对应 ExternProvider");
        }

        // 委托给提供者执行
        provider.LoadFunctions(node.DllName, node.Functions, node.DefaultCallingConvention, manager);

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 UsingStatement 节点
    /// </summary>
    public LangValueType VisitUsingStatement(UsingStatement node)
    {
        if (node.IsAwait)
        {
            var lowered = Old8Lang.Execution.AwaitUsingLowering.Lower(node);
            foreach (var statement in lowered)
                statement.Accept(this);
            return new VoidLangValue();
        }

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 FuncRunStatement 节点（表达式语句）
    /// </summary>
    public LangValueType VisitFuncRunStatement(FuncRunStatement node)
    {
        // 迁移自 FuncRunStatement.Run()
        node.Expression?.Accept(this);
        return new VoidLangValue();
    }

    /// <summary>
    /// 执行带剩余捕获的数组解构：先校验长度并暂存元素与 tail，再从左到右写入目标。
    /// </summary>
    private LangValueType ExecuteRestDestructuring(SetStatement node, ArrayDestructuringPattern pattern,
        LangValueType value)
    {
        var items = value switch
        {
            ListLangValue list => list.Values.ToList(),
            ArrayLangValue array => [.. array.RunResult],
            _ => throw new TypeError(node, "数组解构赋值右侧必须是数组或列表类型")
        };

        var fixedCount = pattern.Targets.Count;
        if (items.Count < fixedCount)
        {
            throw new InvalidOperationError(node,
                $"数组解构赋值元素不足：需要至少 {fixedCount} 个，实际 {items.Count} 个");
        }

        ListLangValue? tail = null;
        if (!pattern.Rest.IsDiscard)
            tail = new ListLangValue(items.Skip(fixedCount).ToList());

        for (var i = 0; i < fixedCount; i++)
        {
            var target = pattern.Targets[i];
            if (target.IsDiscard)
                continue;
            manager.Set(new LangId(target.Name), items[i]);
        }

        if (tail is not null)
            manager.Set(new LangId(pattern.Rest.Name), tail);

        return new VoidLangValue();
    }
} 
