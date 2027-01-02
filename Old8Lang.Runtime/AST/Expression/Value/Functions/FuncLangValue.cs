using System.Reflection;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;
using Old8Lang.TypeSystem;

// ReSharper disable CheckNamespace
namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 函数 ，作为一种变量存在
/// </summary>
public partial class FuncLangValue : ImportInfo
{
    public readonly LangId? Id;
    public readonly BlockStatement BlockStatement = new([]);

    public readonly List<LangId>? Ids;

    public readonly MethodInfo? Method;

    internal readonly FuncLangValue? _func;

    // 闭包环境：捕获的作用域，用于支持闭包变量访问
    internal VariateManager? CapturedScope { get; init; }

    /// <summary>
    /// 闭包被创建时所在的外层变量管理器（仅在 lambda 求值时记录）。
    /// </summary>
    /// <remarks>
    /// 如果外层帧在闭包调用时仍然存活，就直接在外层管理器上执行函数体，
    /// 这样闭包内对局部变量的赋值会写回外层（与具名嵌套函数一致）；
    /// 外层帧已退出时才退回到 <see cref="CapturedScope"/> 这份快照。
    /// </remarks>
    internal VariateManager? CapturedHomeManager { get; init; }

    /// <summary>
    /// 闭包创建时外层管理器的作用域令牌（用于判断外层帧是否仍然存活）。
    /// </summary>
    internal object[]? CapturedHomeTokens { get; init; }

    /// <summary>
    /// 闭包创建时所在的托管线程 ID。
    /// </summary>
    /// <remarks>
    /// 外层管理器不是线程安全的：如果闭包在另一个线程（如 spawn）上调用，
    /// 必须退回自己捕获的独立作用域快照，不能直接写回外层帧。
    /// </remarks>
    internal int CapturedHomeThreadId { get; init; }

    /// <summary>
    /// 共享捕获环境句柄：外层帧退出（或跨线程调用）时，闭包写回与同帧惰性推导式读取
    /// 使用同一组作用域字典，保证“函数返回后共享闭包写回”与惰性消费保持一致。
    /// </summary>
    internal FrameCaptureHandle? CapturedFrame { get; init; }

    /// <summary>
    /// 顶层具名函数的定义环境（仅解释器登记顶层函数时记录）。
    /// </summary>
    /// <remarks>
    /// 函数体按词法作用域执行：只从该环境的全局帧派生新作用域，调用者的局部帧不可见。
    /// 方法（以实例/静态分派调用）与闭包（<see cref="CapturedScope"/> 非空）不设置此属性。
    /// </remarks>
    internal VariateManager? DeclaringManager { get; init; }

    /// <summary>
    /// 获取捕获的作用域（用于装饰器等场景）
    /// </summary>
    internal VariateManager? GetCapturedScope() => CapturedScope;

    // 函数类型：区分普通方法和Lambda表达式
    internal bool IsLambda { get; init; }

    /// <summary>
    /// 函数形参中的 `_` 一律是弃元：不建立绑定、不可读取（具名函数与 Lambda 相同）。
    /// </summary>
    internal bool UsesDiscardLambdaParameters =>
        Ids is { Count: >= 1 } && Ids.Any(id => id.IdName == "_");

    /// <summary>
    /// 指定位置的参数是否为弃元参数。
    /// </summary>
    internal bool IsDiscardLambdaParameter(int index) =>
        UsesDiscardLambdaParameters && Ids![index].IdName == "_";

    /// <summary>
    /// 指定名称是否为弃元参数（生成器按名称绑定参数时使用）。
    /// </summary>
    internal FuncLangValue WithDeclaredFunctionType(string functionType)
    {
        if (string.IsNullOrWhiteSpace(functionType) ||
            string.Equals(DeclaredFunctionType, functionType.Trim(), StringComparison.Ordinal))
        {
            return this;
        }

        var cloned = new FuncLangValue(
            Id,
            Ids is null ? [] : [.. Ids],
            BlockStatement,
            GenericParameters,
            Position,
            IsLambda)
        {
            DeclaredFunctionType = functionType.Trim(),
            TypeArgumentMapping = TypeArgumentMapping,
            CapturedScope = CapturedScope,
            CapturedHomeManager = CapturedHomeManager,
            CapturedHomeTokens = CapturedHomeTokens,
            CapturedHomeThreadId = CapturedHomeThreadId,
            CapturedFrame = CapturedFrame,
            DeclaringManager = DeclaringManager,
            StaticDeclaringClassName = StaticDeclaringClassName,
            CachedDefaultValues = CachedDefaultValues,
            DocComment = DocComment,
            Decorators = Decorators,
            IsDeclarationOnly = IsDeclarationOnly,
            Contract = Contract,
            OwnerContract = OwnerContract,
            ContractSyntax = ContractSyntax
        };
        cloned._decoratedFunc = _decoratedFunc;
        cloned._decoratorsApplied = _decoratorsApplied;
        return cloned;
    }

    /// <summary>
    /// 创建只替换装饰器列表的函数副本，不修改按语法节点缓存的原始函数值。
    /// </summary>
    internal FuncLangValue WithDecorators(List<FunctionDecorator>? decorators)
    {
        return new FuncLangValue(
            Id,
            Ids is null ? [] : [.. Ids],
            BlockStatement,
            GenericParameters,
            Position,
            IsLambda)
        {
            DeclaredFunctionType = DeclaredFunctionType,
            TypeArgumentMapping = TypeArgumentMapping,
            CapturedScope = CapturedScope,
            CapturedHomeManager = CapturedHomeManager,
            CapturedHomeTokens = CapturedHomeTokens,
            CapturedHomeThreadId = CapturedHomeThreadId,
            CapturedFrame = CapturedFrame,
            DeclaringManager = DeclaringManager,
            StaticDeclaringClassName = StaticDeclaringClassName,
            CachedDefaultValues = CachedDefaultValues,
            DocComment = DocComment,
            Decorators = decorators,
            IsDeclarationOnly = IsDeclarationOnly,
            Contract = Contract,
            OwnerContract = OwnerContract,
            ContractSyntax = ContractSyntax
        };
    }

    /// <summary>
    /// 文档注释内容
    /// 存储通过 /// 语法编写的函数文档注释（结构化）
    /// </summary>
    public DocCommentInfo? DocComment { get; set; }

    /// <summary>
    /// 装饰器列表
    /// 存储应用于此函数的装饰器（从上到下的顺序）
    /// </summary>
    public List<FunctionDecorator>? Decorators { get; set; }

    /// <summary>
    /// 应用装饰器后的函数（延迟应用）
    /// 在函数第一次被调用时应用装饰器，并缓存结果
    /// </summary>
    internal FuncLangValue? _decoratedFunc;

    /// <summary>
    /// 装饰器是否已经应用
    /// </summary>
    internal bool _decoratorsApplied;

    /// <summary>
    /// 是否为接口中只有签名、没有实现体的方法声明（继承到实现类后不可调用）。
    /// </summary>
    public bool IsDeclarationOnly { get; init; }

    /// <summary>已绑定的函数规约（requires/ensures）；无规约时为 null。</summary>
    public BoundFunctionContract? Contract { get; set; }

    /// <summary>所属类的类型不变量契约（仅带不变量类的实例方法）。</summary>
    public BoundClassContract? OwnerContract { get; set; }

    /// <summary>声明来源语法节点，供延迟绑定与诊断位置使用。</summary>
    public FunctionSyntax? ContractSyntax { get; set; }

    /// <summary>
    /// 确保契约已绑定（用于直接编译 / 调用的兜底路径）。
    /// </summary>
    internal void EnsureContractsBound()
    {
        if (ContractSyntax is { } syntax && Contract is null && syntax.ContractClauses.Count > 0)
        {
            Contract = ContractBinder.GetOrBindFunction(syntax);
        }
    }

    /// <summary>
    /// 静态方法的声明类名（类体 <c>static func</c> 所在的类）。
    /// </summary>
    /// <remarks>
    /// 静态方法执行帧按「声明类 → 父类」注入静态成员，而不是按接收者/调用者类。
    /// 子类静态方法里裸名调用继承来的父类静态方法时，父类方法体因此能看到父类自己的
    /// 静态字段；<c>null</c> 表示非类静态方法。
    /// </remarks>
    public string? StaticDeclaringClassName { get; internal set; }

    public FuncLangValue(
        LangId? id,
        List<LangId> ids,
        BlockStatement blockStatement,
        List<GenericParameter>? genericParameters = null,
        SourcePosition position = default,
        bool isLambda = false) :
        base(position)
    {
        Id = id;
        Ids = ids;
        BlockStatement = blockStatement;
        GenericParameters = genericParameters;
        IsLambda = isLambda;
    }

    public FuncLangValue(string idName, MethodInfo methodInfo, FuncLangValue? func = null,
        SourcePosition position = default) : base(position)
    {
        Id = new LangId(idName);
        Method = methodInfo;
        _func = func;
        IsLambda = false; // 原生方法不是Lambda表达式
        GenericParameters = null; // 原生方法暂不支持泛型
    }

    public FuncLangValue InstantiateGeneric(
        Dictionary<string, ITypeInfo> typeArguments,
        TypeAnnotationManager typeAnnotationManager,
        VariateManager? manager = null)
    {
        if (!IsGeneric)
        {
            throw new InvalidOperationException($"函数 {Id?.IdName} 不是泛型函数");
        }

        // 验证类型参数数量
        if (typeArguments.Count != GenericParameters!.Count)
        {
            throw new ArgumentException(
                $"类型参数数量不匹配：期望 {GenericParameters.Count} 个，实际 {typeArguments.Count} 个");
        }

        // 使用新的约束验证器验证约束
        foreach (var genericParam in GenericParameters)
        {
            if (typeArguments.TryGetValue(genericParam.Name, out var actualType))
            {
                var validationResult = GenericConstraintValidator.Validate(
                    genericParam,
                    actualType,
                    typeArguments,
                    manager);

                if (!validationResult.IsValid)
                {
                    throw new TypeError(Position, validationResult.ErrorMessage ?? "类型参数不满足泛型约束");
                }
            }
        }

        // 创建替换后的参数列表
        var instantiatedIds = new List<LangId>();
        if (Ids != null)
        {
            foreach (var param in Ids)
            {
                var paramType = param.AssumptionType ?? "";
                // 替换泛型类型参数
                if (!string.IsNullOrEmpty(paramType))
                {
                    paramType = FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(paramType, typeArguments);
                }
                // 创建新的参数，使用替换后的类型
                var newParam = new LangId(param.IdName, paramType, param.DefaultValue, param.IsParams, param.Position);
                instantiatedIds.Add(newParam);
            }
        }

        // 替换返回类型
        var returnType = Id?.AssumptionType ?? "";
        if (!string.IsNullOrEmpty(returnType))
        {
            returnType = FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(returnType, typeArguments);
        }

        // 创建新的函数 ID，使用替换后的返回类型
        var newId = Id != null
            ? new LangId(Id.IdName, returnType, Id.DefaultValue, Id.IsParams, Id.Position)
            : null;

        // 创建实例化的FuncLangValue（复制所有字段）
        var instantiated = new FuncLangValue(
            id: newId,
            ids: instantiatedIds,
            blockStatement: BlockStatement,
            genericParameters: null, // 实例化后不再是泛型函数
            position: Position,
            isLambda: IsLambda
        )
        {
            // 设置类型参数映射
            TypeArgumentMapping = typeArguments,
            DeclaredFunctionType = DeclaredFunctionType,
            // 泛型静态方法实例化后仍属于声明类（批次 47）
            StaticDeclaringClassName = StaticDeclaringClassName,
            CapturedScope = CapturedScope,
            CapturedHomeManager = CapturedHomeManager,
            CapturedHomeTokens = CapturedHomeTokens,
            CapturedHomeThreadId = CapturedHomeThreadId,
            CapturedFrame = CapturedFrame,
            DeclaringManager = DeclaringManager,
            Contract = Contract,
            OwnerContract = OwnerContract,
            ContractSyntax = ContractSyntax
        };

        return instantiated;
    }


    internal bool IsGenerator => ContainsYieldStatement(BlockStatement);

    internal bool ContainsYieldStatement(OldStatement stmt)
    {
        if (stmt is YieldStatement)
            return true;

        // 特殊处理 TryStatement，因为它的 Count 返回 0
        if (stmt is TryStatement tryStmt)
        {
            // 使用公开属性访问块
            // 检查 try 块
            if (ContainsYieldStatement(tryStmt.TryBlock))
                return true;

            // 检查 catch 块
            foreach (var clause in tryStmt.CatchClauses)
            {
                if (ContainsYieldStatement(clause.Body))
                    return true;
            }

            // 检查成功分支（else）
            if (tryStmt.ElseBlock is not null && ContainsYieldStatement(tryStmt.ElseBlock))
                return true;

            // 检查 finally 块
            if (tryStmt.FinallyBlock is not null && ContainsYieldStatement(tryStmt.FinallyBlock))
                return true;

            return false;
        }

        // 检查块语句中的子语句
        for (int i = 0; i < stmt.Count; i++)
        {
            var child = stmt[i];
            if (child is not null && ContainsYieldStatement(child))
                return true;
        }

        return false;
    }

    public override string ToString()
    {
        if (Method is not null)
        {
            return $"{Method}";
        }

        var paramList = Ids is not null ? string.Join(", ", Ids) : string.Empty;
        return $"func {Id}({paramList}) \n {{ {BlockStatement} }}";
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        return ((IRuntimeVisitor<TResult>)visitor).VisitFuncLangValue(this);
    }

    /// <summary>
    /// 初始化默认参数值缓存
    /// </summary>

    internal void InitializeDefaultValueCache(VariateManager manager)
    {
        if (Ids is null || Ids.Count == 0) return;

        for (int i = 0; i < Ids.Count; i++)
        {
            var param = Ids[i];
            if (param.DefaultValue is not null && FuncReturnTypeInferenceHelper.IsConstantExpression(param.DefaultValue))
            {
                // 延迟初始化缓存字典
                CachedDefaultValues ??= new Dictionary<int, LangValueType>();

                // 预先求值并缓存
                var defaultValue = param.DefaultValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
                CachedDefaultValues[i] = defaultValue;
            }
        }
    }

    /// <summary>
    /// 验证函数调用时的参数类型匹配
    /// </summary>
    /// <param name="argumentExpressions">传入的参数表达式列表</param>
    /// <param name="argumentValues">计算后的参数值列表</param>
    /// <param name="executionManager">执行管理器，用于获取泛型类型参数映射</param>

    internal void ValidateParameterTypes(
        List<LangExpression> argumentExpressions,
        List<LangValueType> argumentValues,
        VariateManager? executionManager = null)
    {
        if (Ids is null) return;

        // 从执行管理器获取泛型类型映射（泛型类的方法）
        // 如果没有，则使用函数自身的泛型映射（泛型函数）
        var typeMapping = executionManager?.CurrentFunctionTypeArgumentMapping ?? TypeArgumentMapping;

        // 使用全局类型检查器进行验证
        TypeChecker.ValidateParameterTypes(
            [.. argumentExpressions],
            argumentValues,
            Ids,
            typeMapping);
    }

    /// <summary>
    /// 统一的参数处理方法：计算、验证、处理默认值和 params 参数，并返回最终参数值列表
    /// </summary>
    /// <param name="argumentExpressions">传入的参数表达式列表</param>
    /// <param name="variManager">外部变量管理器，用于计算参数值</param>
    /// <param name="executionManager">执行管理器，用于获取缓存的默认值</param>
    /// <returns>处理完成的参数值列表</returns>

    internal List<LangValueType> ProcessAndValidateParameters(
        List<LangExpression> argumentExpressions,
        VariateManager variManager,
        VariateManager? executionManager = null)
    {
        if (Ids is null) return [];

        // 1. 计算所有传入参数的值
        var paramValues = argumentExpressions.Select(expr => expr.Accept(RuntimeVisitors.CreateInterpreter(variManager))).ToList();

        // 检查是否有 params 参数
        var paramsIndex = -1;
        for (int i = 0; i < Ids.Count; i++)
        {
            if (Ids[i].IsParams)
            {
                paramsIndex = i;
                break;
            }
        }

        // 如果有 params 参数，需要特殊处理
        if (paramsIndex >= 0)
        {
            // params 参数之前的普通参数数量
            var regularParamCount = paramsIndex;

            // 只有在 params 之前的必填形参才计入最少实参数；带默认值的普通形参可以省略。
            var requiredRegularCount = 0;
            for (var i = 0; i < regularParamCount; i++)
            {
                if (Ids[i].DefaultValue is null)
                    requiredRegularCount = i + 1;
            }

            if (paramValues.Count < requiredRegularCount)
            {
                throw new ArgumentError(Position,
                    $"函数 '{Id?.IdName}' 至少需要 {requiredRegularCount} 个参数，但实际提供了 {paramValues.Count} 个参数");
            }

            // 2. 验证普通参数的类型匹配，并补全 params 之前省略的默认形参。
            var regularArgExpressions = new List<LangExpression>(regularParamCount);
            var regularParamValues = new List<LangValueType>(regularParamCount);
            for (var i = 0; i < regularParamCount; i++)
            {
                if (i < paramValues.Count)
                {
                    regularArgExpressions.Add(argumentExpressions[i]);
                    regularParamValues.Add(paramValues[i]);
                    continue;
                }

                var parameter = Ids[i];
                if (parameter.DefaultValue is null)
                {
                    throw new ArgumentError(Position,
                        $"函数 '{Id?.IdName}' 的参数 '{parameter.IdName}' 缺少实参且没有默认值");
                }

                LangValueType defaultValue;
                if (executionManager is not null &&
                    CachedDefaultValues?.TryGetValue(i, out var cachedValue) == true)
                {
                    defaultValue = cachedValue;
                }
                else
                {
                    defaultValue = parameter.DefaultValue.Accept(
                        RuntimeVisitors.CreateInterpreter(executionManager ?? variManager));
                }

                regularArgExpressions.Add(parameter.DefaultValue);
                regularParamValues.Add(defaultValue);
            }

            var providedCount = paramValues.Count;
            if (regularParamCount > 0)
                ValidateParameterTypes(regularArgExpressions, regularParamValues, executionManager);

            // 3. 处理 params 参数：将剩余的参数打包成数组
            var paramsStart = Math.Min(providedCount, regularParamCount);
            var paramsValues = paramValues.Skip(paramsStart).ToList();
            paramValues = [.. regularParamValues];

            // 创建 ArrayLangValue
            var paramsArrayValue = new ArrayLangValue(paramsValues);

            // 替换 paramValues：保留普通参数 + params 数组
            var finalParamValues = paramValues.Take(regularParamCount).ToList();
            finalParamValues.Add(paramsArrayValue);

            return finalParamValues;
        }

        // 没有 params 参数，使用原有逻辑
        // 2. 验证参数类型匹配（仅在有类型注解时进行检查）
        ValidateParameterTypes(argumentExpressions, paramValues, executionManager);

        // 3. 处理默认参数，补全缺失的参数值
        var defaultTypeMapping = executionManager?.CurrentFunctionTypeArgumentMapping ?? TypeArgumentMapping;
        for (var i = paramValues.Count; i < Ids.Count; i++)
        {
            var parameter = Ids[i];
            if (parameter.DefaultValue is not null)
            {
                // 优先使用缓存的默认值（如果提供了执行管理器）
                if (executionManager is not null && CachedDefaultValues?.TryGetValue(i, out var cachedValue) == true)
                {
                    paramValues.Add(cachedValue);
                }
                else
                {
                    // 非常量表达式，需要每次计算
                    var defaultValueManager = executionManager ?? variManager;
                    var defaultValue = parameter.DefaultValue.Accept(RuntimeVisitors.CreateInterpreter(defaultValueManager));
                    paramValues.Add(defaultValue);
                }
                var expectedDefaultType = TypeChecker.ResolveGenericTypeAnnotation(
                    parameter.AssumptionType, defaultTypeMapping);
                paramValues[i] = TypeChecker.ValidateAssignmentValue(expectedDefaultType, paramValues[i],
                    parameter.Position, $"参数 '{parameter.IdName}'", $"参数 '{parameter.IdName}' 类型不匹配");
            }
            else
            {
                // 没有默认参数且没有传入参数，抛出错误
                throw new ArgumentError(Position,
                    $"函数 '{Id?.IdName}' 的参数 '{parameter.IdName}' 缺少实参且没有默认值");
            }
        }

        return paramValues;
    }
}
