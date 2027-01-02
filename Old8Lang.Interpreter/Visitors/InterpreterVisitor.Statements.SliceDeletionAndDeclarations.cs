using Old8Lang.Runtime.Testing;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

partial class InterpreterVisitor
{
    /// <summary>
    /// 对已求值的集合执行切片赋值，供直接切片与嵌套切片共用。
    /// 区间语义（负索引、裁剪、start&gt;end 交换）由 <see cref="ILangList.SetSlice"/> 负责。
    /// </summary>
    private LangValueType ApplySliceAssignment(SetStatement node, LangValueType collectionValue,
        LangExpression? startExpr, LangExpression? endExpr, LangExpression? stepExpr, LangValueType result)
    {
        if (collectionValue is not ILangList listCollection)
        {
            throw new InvalidOperationError(node,
                $"类型 '{collectionValue.GetType().Name}' 不支持切片赋值操作");
        }

        var length = listCollection.GetLength();
        var start1 = startExpr?.Accept(new InterpreterVisitor(manager));
        var end1 = endExpr?.Accept(new InterpreterVisitor(manager));
        var step1 = stepExpr?.Accept(new InterpreterVisitor(manager));

        var stepValue = step1?.GetValue<int>() ?? 1;

        if (stepValue == 0)
            throw new InvalidOperationError(node, "切片步长不能为0");

        if (stepValue != 1)
        {
            throw new InvalidOperationError(node,
                "切片赋值不支持步长参数。如果需要使用步长，请使用循环逐个赋值");
        }

        var startValue = start1?.GetValue<int>() ?? 0;
        var endValue = end1?.GetValue<int>() ?? length;

        IEnumerable<LangValueType> valuesList;
        if (result is ILangList resultList)
        {
            valuesList = resultList.GetItems();
        }
        else
        {
            throw new TypeError(node, "ILangList", result.GetType().Name,
                "切片赋值的右侧必须是列表、数组或其他可迭代类型");
        }

        listCollection.SetSlice(startValue, endValue, valuesList);
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 DelStatement 节点
    /// </summary>
    public LangValueType VisitDelStatement(DelStatement node)
    {
        manager.DeleteVariable(node.Id);
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 ReturnStatement 节点
    /// </summary>
    public LangValueType VisitReturnStatement(ReturnStatement node)
    {

        var result = node.Expression.Accept(this);

        // 如果当前函数有返回类型注解，进行类型检查和转换
        if (!string.IsNullOrEmpty(manager.CurrentFunctionReturnType))
        {
            var functionName = "anonymous";
            if (manager.GetValue(new LangId("this")) is AnyLangValue anyValue)
            {
                functionName = anyValue.ClassId.IdName;
            }
            // 使用新的带转换的验证方法，传递泛型类型参数映射
            result = TypeChecker.ValidateAndConvertReturnType(
                manager.CurrentFunctionReturnType,
                result,
                node,
                functionName,
                manager.CurrentFunctionTypeArgumentMapping);
        }

        manager.Result = result;
        manager.IsReturn = true;

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ThrowStatement 节点
    /// </summary>
    public LangValueType VisitThrowStatement(ThrowStatement node)
    {
        if (node.IsBare)
        {
            throw LangErrorRuntime.CreateRethrowException(node.Position);
        }

        var value = node.Expression!.Accept(this);
        LangValueType? cause = null;
        if (node.HasExplicitCause)
        {
            cause = node.CauseExpression!.Accept(this);
        }

        throw LangErrorRuntime.CreateLanguageThrowException(value, node.Position, cause,
            node.HasExplicitCause);
    }

    /// <summary>
    /// 访问 FuncInit 节点
    /// </summary>
    public LangValueType VisitFuncInit(FuncInit node)
    {

        // 验证 params 参数的合法性
        node.ValidateParamsParameter();

        // 检查函数是否已存在（只有当函数名、参数数量、参数类型和返回类型都相同时才视为重复）
        // 但对于来自不同模块的函数，允许重复（它们可能通过别名导入）
        // 在函数内部定义的函数（嵌套函数）不检查重复，因为每次调用外层函数都会重新定义
        var funcValue = node.GetFuncValue();
        var funcId = funcValue.Id;
        if (funcId is not null && !manager.IsFunc)
        {
            static string NormalizeAliasAnnotation(string? annotation) =>
                Old8Lang.TypeSystem.TypeAliasRuntime.ExpandAnnotation(annotation ?? "").Trim();
            var existingFunc = manager.ImportInfos.FirstOrDefault(info =>
                info is FuncLangValue func &&
                func.Id?.IdName == funcId.IdName &&
                func.Ids?.Count == funcValue.Ids?.Count &&
                func.Ids?.Zip(funcValue.Ids!, (a, b) =>
                    NormalizeAliasAnnotation(a.AssumptionType) == NormalizeAliasAnnotation(b.AssumptionType)).All(x => x) == true &&
                NormalizeAliasAnnotation(func.Id?.AssumptionType) == NormalizeAliasAnnotation(funcId.AssumptionType));

            // 只有当存在完全相同的函数，并且正在导入栈为空时（即在主文件中重复定义），才报错
            // 如果导入栈不为空，说明是在导入的模块中定义函数，允许不同模块的同名函数共存
            if (existingFunc is not null && manager.ImportStack.Count == 0)
            {
                // 同一声明节点被重复执行（例如对同一棵 AST 热重跑）：注册结果已经存在，
                // 跳过重注册即可，不算重复定义。
                if (existingFunc is FuncLangValue existingFuncValue
                    && ReferenceEquals(existingFuncValue.BlockStatement, funcValue.BlockStatement))
                {
                    return new VoidLangValue();
                }

                throw new DuplicateNameError(node, funcId.IdName, "函数");
            }
        }

        // 内置测试装饰器只登记元数据，不进入延迟装饰器链；其余装饰器保持既有延迟应用行为。
        // 不能改写按语法节点缓存的原始函数值：同一棵 AST 还要交给虚拟机/IL 编译，装饰器列表必须保留。
        var builtinTestDecorators = TestDecoratorRegistry.SplitBuiltinDecorators(
            funcValue.Decorators, out var remainingDecorators);
        if (builtinTestDecorators.Count > 0)
            funcValue = funcValue.WithDecorators(remainingDecorators);

        // 不立即应用装饰器，而是保留装饰器信息
        // 装饰器将在函数第一次被调用时应用（延迟应用）
        // 这样可以确保装饰器可以访问全局变量
        var finalFunc = funcValue;

        // 如果函数还没有捕获作用域，并且当前在模块导入上下文中（ImportStack不为空），
        // 则捕获当前作用域，以便函数能访问模块中导入的符号
        if (finalFunc.GetCapturedScope() is null && manager.ImportStack.Count > 0)
        {
            // 创建带有捕获作用域的函数副本
            finalFunc = new FuncLangValue(
                finalFunc.Id,
                finalFunc.Ids ?? [],
                finalFunc.BlockStatement,
                finalFunc.GenericParameters,
                finalFunc.Position,
                finalFunc.Id is null) // IsLambda
            {
                CapturedScope = manager.Clone(),
                DocComment = finalFunc.DocComment,
                Decorators = finalFunc.Decorators,
                TypeArgumentMapping = finalFunc.TypeArgumentMapping,
                Contract = finalFunc.Contract,
                OwnerContract = finalFunc.OwnerContract,
                ContractSyntax = finalFunc.ContractSyntax
            };
        }

        // 嵌套具名函数与 lambda 一样需要捕获定义时的外层作用域：
        // 逃逸后经委托调用仍能读写外层局部变量；外层帧存活时直接在其上执行，写回对外层可见。
        if (manager.IsFunc && finalFunc.Id is not null && finalFunc.GetCapturedScope() is null
            && !finalFunc.ContainsYieldStatement(finalFunc.BlockStatement))
        {
            var canUseHomeFrame = manager.ScopeTokens.Count == manager.Scopes.Count;
            finalFunc = new FuncLangValue(
                finalFunc.Id,
                finalFunc.Ids ?? [],
                finalFunc.BlockStatement,
                finalFunc.GenericParameters,
                finalFunc.Position,
                finalFunc.Id is null)
            {
                CapturedScope = manager.Clone(),
                CapturedHomeManager = canUseHomeFrame ? manager : null,
                CapturedHomeTokens = canUseHomeFrame ? [.. manager.ScopeTokens] : null,
                CapturedHomeThreadId = Environment.CurrentManagedThreadId,
                CapturedFrame = canUseHomeFrame && manager.Scopes.Count > 1 ? manager.CaptureFrame() : null,
                DocComment = finalFunc.DocComment,
                Decorators = finalFunc.Decorators,
                TypeArgumentMapping = finalFunc.TypeArgumentMapping,
                Contract = finalFunc.Contract,
                OwnerContract = finalFunc.OwnerContract,
                ContractSyntax = finalFunc.ContractSyntax
            };
        }

        // 注册函数
        // 在函数内部定义的嵌套函数：添加到当前作用域（函数返回时自动清理）
        // 在顶层定义的函数：添加到 ImportInfosList（全局可见）
        if (manager.IsFunc && finalFunc.Id is not null)
        {
            manager.SetLocal(finalFunc.Id, finalFunc);
        }
        else
        {
            // 顶层具名函数记录定义环境：调用时只从全局帧派生作用域，
            // 不把调用者的局部变量带进函数体（与 IL/VM 的词法绑定一致）。
            if (finalFunc.Id is not null && finalFunc.GetCapturedScope() is null && finalFunc.DeclaringManager is null)
            {
                finalFunc = new FuncLangValue(
                    finalFunc.Id,
                    finalFunc.Ids ?? [],
                    finalFunc.BlockStatement,
                    finalFunc.GenericParameters,
                    finalFunc.Position,
                    finalFunc.IsLambda)
                {
                    DeclaringManager = manager,
                    DocComment = finalFunc.DocComment,
                    Decorators = finalFunc.Decorators,
                    TypeArgumentMapping = finalFunc.TypeArgumentMapping,
                    CachedDefaultValues = finalFunc.CachedDefaultValues,
                    Contract = finalFunc.Contract,
                    OwnerContract = finalFunc.OwnerContract,
                    ContractSyntax = finalFunc.ContractSyntax
                };
            }

            manager.AddClassAndFunc(finalFunc);
        }

        if (builtinTestDecorators.Count > 0 && funcId is not null)
            TestDecoratorRegistry.RegisterInterpreter(builtinTestDecorators, funcId.IdName, finalFunc, manager);

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 AsyncFuncInit 节点
    /// </summary>
    public LangValueType VisitAsyncFuncInit(AsyncFuncInit node)
    {

        // 检查函数重复声明
        var asyncFuncValue = node.GetAsyncFuncValue();
        var asyncFuncId = asyncFuncValue.Id;
        if (asyncFuncId is not null)
        {
            var existingFunc = manager.ImportInfos.FirstOrDefault(info =>
                info is AsyncFuncLangValue func &&
                func.Id?.IdName == asyncFuncId.IdName &&
                func.Ids?.Count == asyncFuncValue.Ids?.Count);

            if (existingFunc is not null)
            {
                // 与同步函数一致：同一声明节点被重复执行时按幂等处理。
                if (existingFunc is AsyncFuncLangValue existingAsyncFunc
                    && ReferenceEquals(existingAsyncFunc.BlockStatement, asyncFuncValue.BlockStatement))
                {
                    return new VoidLangValue();
                }

                throw new DuplicateNameError(
                    node,
                    asyncFuncId.IdName,
                    "异步函数"
                );
            }
        }

        // 内置测试装饰器只登记元数据；其余装饰器仍按既有异步装饰器链应用。
        // 使用副本剥离内置装饰器，保留语法节点缓存值上的完整装饰器列表供其他后端读取。
        var builtinTestDecorators = TestDecoratorRegistry.SplitBuiltinDecorators(
            asyncFuncValue.Decorators, out var remainingDecorators);
        if (builtinTestDecorators.Count > 0)
            asyncFuncValue = asyncFuncValue.WithDecorators(remainingDecorators);

        // 应用装饰器（如果有）
        var originalAsyncFunc = asyncFuncValue;
        var finalFunc = AsyncFunctionDecoratorApplier.ApplyDecorators(originalAsyncFunc, manager);

        // 装饰器返回的异步 Lambda 没有函数名，需要重新绑定原函数名并保留其闭包作用域
        if (originalAsyncFunc.Id is not null && finalFunc.Id?.IdName != originalAsyncFunc.Id.IdName)
        {
            finalFunc = new AsyncFuncLangValue(
                originalAsyncFunc.Id,
                finalFunc.Ids,
                finalFunc.BlockStatement,
                finalFunc.Position)
            {
                CapturedScope = finalFunc.CapturedScope,
                Decorators = originalAsyncFunc.Decorators,
                DocComment = originalAsyncFunc.DocComment
            };
        }

        // 添加到导入信息列表
        manager.AddClassAndFunc(finalFunc);

        if (builtinTestDecorators.Count > 0 && asyncFuncId is not null)
            TestDecoratorRegistry.RegisterInterpreter(builtinTestDecorators, asyncFuncId.IdName, finalFunc, manager);

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 访问 ClassInit 节点
    /// </summary>
    public LangValueType VisitClassInit(ClassInit node)
    {
        var template = ResolveClassTemplateForInterpreter(node);
        template.DefiningManager ??= manager;

        // 在声明处捕获直接父类模板：隔离模块导入后宿主作用域不一定能看到
        // 模块内部导入的父类，后续继承链与 super 仍应解析到声明处的父类。
        if (!string.IsNullOrEmpty(template.ParentClassName) && template.DirectParentTemplate is null &&
            manager.ResolveTypeTemplate(template.ParentClassName) is { } resolvedParent)
        {
            template.DirectParentTemplate = resolvedParent;
        }

        // 注册类型到类型注解系统（使用已完成冒号分类的模板）
        template.RegisterTypeToTypeSystem();

        // 首先注册所有嵌套类
        RegisterNestedClassesFromTemplate(template);

        // 检查类是否已存在
        var existingClass = manager.GetAny(new LangId(template.ClassName));

        if (existingClass is not null)
        {
            throw new DuplicateNameError(node, template.ClassName, "类");
        }

        RegisterBusinessErrorClass(template);

        // 立即将类添加到ImportInfos中，以便在类定义内部访问
        manager.AddClassAndFunc(template);

        // 注册类型到全局反射注册表（用于反射功能）
        TypeTemplate.RegisterType(template.ClassName, template);

        return new VoidLangValue();
    }

    private TypeTemplate ResolveClassTemplateForInterpreter(ClassInit node)
    {
        if (!ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            return node.GetTypeTemplate();
        }

        var classified = ClassInheritanceClassifier.Classify(
            node.Syntax,
            ResolveInheritableSymbolForInterpreter);

        return ClassSyntaxRuntimeFactory.CreateResolved(
            node.Syntax,
            classified,
            ResolveClassTemplateForInterpreter);
    }

    private ResolvedInheritableSymbol ResolveInheritableSymbolForInterpreter(string name)
    {
        if (name == "LangObject")
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        if (ClassInheritanceClassifier.IsBuiltinNonInheritableName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (manager.ResolveTypeTemplate(name) is { } existingTemplate)
        {
            var kind = existingTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : existingTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                existingTemplate.ClassName,
                existingTemplate.IsGeneric,
                existingTemplate.GenericParameters?.Count ?? 0);
        }

        if (manager.TryGetPendingClassSyntax(name, out var pendingSyntax) && pendingSyntax is not null)
        {
            var kind = pendingSyntax.IsInterface
                ? InheritableSymbolKind.Interface
                : pendingSyntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                pendingSyntax.ClassName,
                pendingSyntax.GenericParameters is { Count: > 0 },
                pendingSyntax.GenericParameters?.Count ?? 0);
        }

        if (manager.GetValue(new LangId(name)) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (LangErrorTypes.IsSubclassable(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        return new ResolvedInheritableSymbol(InheritableSymbolKind.Unknown, name);
    }

    private void RegisterBusinessErrorClass(TypeTemplate template)
    {
        if (template.IsMixin || template.IsInterface)
            return;

        var parentName = template.ParentClassName;
        if (string.IsNullOrWhiteSpace(parentName))
            return;

        if (manager.ResolveTypeTemplate(parentName) is { } parentTemplate)
        {
            if (!BusinessErrorRuntime.TryGetInfo(parentTemplate, out _))
                return;
        }
        else if (!LangErrorTypes.IsSubclassable(parentName) ||
                 manager.GetValue(new LangId(parentName)) is not null)
        {
            return;
        }

        var members = new List<(string Name, SourcePosition Position)>();
        foreach (var (memberId, _) in template.Variates)
            members.Add((memberId.IdName, memberId.Position.Line > 0 ? memberId.Position : template.Position));
        foreach (var (memberId, _) in template.StaticVariates)
            members.Add((memberId.IdName, memberId.Position.Line > 0 ? memberId.Position : template.Position));
        BusinessErrorRuntime.ValidateReservedMembers(template.ClassName, members);

        var hasExplicitInit = false;
        var initPosition = template.Position;
        foreach (var (memberId, memberExpr) in template.Variates)
        {
            if (memberId.IdName == "init")
            {
                hasExplicitInit = true;
                initPosition = memberId.Position.Line > 0 ? memberId.Position : template.Position;
                _ = memberExpr;
                break;
            }
        }

        BusinessErrorRuntime.Register(
            template.ClassName,
            template,
            parentName,
            hasExplicitInit,
            initPosition,
            name => manager.ResolveTypeTemplate(name) is { } parent &&
                BusinessErrorRuntime.TryGetInfo(parent, out var info)
                ? info
                : null,
            name => manager.ResolveTypeTemplate(name) is not null || manager.GetValue(new LangId(name)) is not null);
    }

    private void RegisterNestedClassesFromTemplate(TypeTemplate template)
    {
        foreach (var (_, memberExpr) in template.Variates)
        {
            if (memberExpr is TypeTemplate nestedTemplate)
            {
                nestedTemplate.DefiningManager ??= manager;
                nestedTemplate.RegisterTypeToTypeSystem();
                RegisterNestedClassesFromTemplate(nestedTemplate);
                manager.AddClassAndFunc(nestedTemplate);
            }
        }

        foreach (var (_, memberExpr) in template.StaticVariates)
        {
            if (memberExpr is TypeTemplate nestedTemplate)
            {
                nestedTemplate.DefiningManager ??= manager;
                nestedTemplate.RegisterTypeToTypeSystem();
                RegisterNestedClassesFromTemplate(nestedTemplate);
                manager.AddClassAndFunc(nestedTemplate);
            }
        }
    }

    /// <summary>
    /// 访问 SwitchStatement 节点
    /// </summary>
    public LangValueType VisitSwitchStatement(SwitchStatement node)
    {

        var switchValue = node.SwitchExpression.Accept(this);

        foreach (var oldCase in node.SwitchCaseList)
        {
            var caseValue = oldCase.Expression.Accept(this);
            bool isMatch;

            // 处理范围匹配：如果 caseValue 是数组，检查 switchValue 是否在数组中
            if (caseValue is ArrayLangValue arrayValue)
            {
                isMatch = arrayValue.GetItems().Any(item => switchValue.Equal(item));
            }
            // 普通相等匹配
            else
            {
                isMatch = switchValue.Equal(caseValue);
            }

            if (isMatch)
            {
                oldCase.BlockStatement.Accept(this);

                // 如果case块中执行了return语句，直接返回
                if (manager.IsReturn)
                {
                    return new VoidLangValue();
                }

                // 如果case块中执行了break，保留break标志（让它能够跳出外层循环）
                if (manager.ControlFlowManager.BreakFlag)
                {
                    return new VoidLangValue();
                }

                // 如果case块中执行了continue，保留continue标志（让外层循环处理）
                if (manager.ControlFlowManager.ContinueFlag)
                {
                }

                return new VoidLangValue();
            }
        }

        node.DefaultBlockStatement?.Accept(this);

        // default块中的break和continue保持原样，不需要特殊处理
        // break和continue标志会被保留，让外层循环处理
    
    
        return new VoidLangValue();
    }

} 
