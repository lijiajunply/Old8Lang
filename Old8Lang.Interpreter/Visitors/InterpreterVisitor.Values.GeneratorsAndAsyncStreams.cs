using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from InterpreterVisitor.Values.</summary>
public partial class InterpreterVisitor
{

    /// <summary>
    /// 访问 GeneratorLangValue 节点
    /// </summary>
    public LangValueType VisitGeneratorLangValue(GeneratorLangValue node)
    {
        // 迁移自 GeneratorLangValue.Run()
        if (node.StateMachine is null)
        {
            var generatorManager = manager.CloneForGenerator();

            foreach (var (paramName, paramValue) in node.ParameterValues)
            {
                if (node.Func.IsDiscardLambdaParameterName(paramName)) continue;
                var id = new LangId(paramName);
                // 形参必须绑定到生成器专用帧，不能用 Set 写回外层同名变量
                generatorManager.SetParameter(id, paramValue);
            }

            try
            {
                node.StateMachine = GeneratorStateMachineBuilder.BuildFromFunc(node.Func, generatorManager);
            }
            catch (InvalidOperationException)
            {
                node.State = GeneratorLangValue.GeneratorState.Completed;
                return new VoidLangValue();
            }
        }

        using var activation = ActivationGuard.Enter(node.Position, limit: 48);
        if (node.StateMachine.MoveNext())
        {
            node.State = GeneratorLangValue.GeneratorState.Suspended;
            node.NextValue = node.StateMachine.CurrentValue;
            return node.NextValue ?? new VoidLangValue();
        }

        node.State = GeneratorLangValue.GeneratorState.Completed;
        return new VoidLangValue();
    }

    /// <summary>
    /// 访问 AsyncGeneratorLangValue 节点
    /// </summary>
    public LangValueType VisitAsyncGeneratorLangValue(AsyncGeneratorLangValue node)
    {
        // 迁移自 AsyncGeneratorLangValue.Run()：阻塞等待异步生成器下一步
        var taskResult = node.RunAsync(manager);
        return taskResult.Await();
    }

    /// <summary>
    /// 访问 AsyncStreamLangValue 节点
    /// </summary>
    public LangValueType VisitAsyncStreamLangValue(AsyncStreamLangValue node)
    {
        // 迁移自 AsyncStreamLangValue.Run()
        return node._generator.Accept(this);
    }

    /// <summary>
    /// 访问 AsyncSequenceLangValue 节点
    /// </summary>
    /// <remarks>
    /// 异步数据流在解释模式下是可消费的值，由 <c>async for</c> 的运行时扩展负责枚举。
    /// </remarks>
    public LangValueType VisitAsyncSequenceLangValue(AsyncSequenceLangValue node)
    {
        return node;
    }

    // ==================== CancellationToken 相关节点 ====================

    /// <summary>
    /// 访问 CancellationTokenLangValue 节点
    /// </summary>
    public LangValueType VisitCancellationTokenLangValue(CancellationTokenLangValue node)
    {
        // 迁移自 CancellationTokenLangValue.Run()
        // CancellationToken 值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 CancellationTokenSourceLangValue 节点
    /// </summary>
    public LangValueType VisitCancellationTokenSourceLangValue(CancellationTokenSourceLangValue node)
    {
        // 迁移自 CancellationTokenSourceLangValue.Run()
        // CancellationTokenSource 值节点在解释器模式下直接返回自身
        return node;
    }

    // ==================== Task 相关节点 ====================

    /// <summary>
    /// 访问 TaskLangValue 节点
    /// </summary>
    public LangValueType VisitTaskLangValue(TaskLangValue node)
    {
        // 迁移自 TaskLangValue.Run()
        // Task 值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 TaskClassLangValue 节点
    /// </summary>
    public LangValueType VisitTaskClassLangValue(TaskClassLangValue node)
    {
        // 迁移自 TaskClassLangValue.Run()
        // Task 类值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 TaskCompletionSourceLangValue 节点
    /// </summary>
    public LangValueType VisitTaskCompletionSourceLangValue(TaskCompletionSourceLangValue node)
    {
        // 迁移自 TaskCompletionSourceLangValue.Run()
        // TaskCompletionSource 值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 TaskFactoryClassLangValue 节点
    /// </summary>
    public LangValueType VisitTaskFactoryClassLangValue(TaskFactoryClassLangValue node)
    {
        // 迁移自 TaskFactoryClassLangValue.Run()
        // TaskFactory 类值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 TaskFactoryStaticMethodWrapper 节点
    /// </summary>
    public LangValueType VisitTaskFactoryStaticMethodWrapper(TaskFactoryStaticMethodWrapper node)
    {
        // 迁移自 TaskFactoryStaticMethodWrapper.Run()
        // TaskFactory 静态方法包装器节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 TaskSchedulerClassLangValue 节点
    /// </summary>
    public LangValueType VisitDateTimeLangValue(DateTimeLangValue node) => node;
    public LangValueType VisitTimeSpanLangValue(TimeSpanLangValue node) => node;
    public LangValueType VisitDateTimeClassLangValue(DateTimeClassLangValue node) => node;
    public LangValueType VisitTimeSpanClassLangValue(TimeSpanClassLangValue node) => node;

    public LangValueType VisitTaskSchedulerClassLangValue(TaskSchedulerClassLangValue node)
    {
        // 迁移自 TaskSchedulerClassLangValue.Run()
        // TaskScheduler 类值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 TaskSchedulerLangValue 节点
    /// </summary>
    public LangValueType VisitTaskSchedulerLangValue(TaskSchedulerLangValue node)
    {
        // 迁移自 TaskSchedulerLangValue.Run()
        // TaskScheduler 值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 TaskStaticMethodWrapper 节点
    /// </summary>
    public LangValueType VisitTaskStaticMethodWrapper(TaskStaticMethodWrapper node)
    {
        // 迁移自 TaskStaticMethodWrapper.Run()
        // Task 静态方法包装器节点在解释器模式下直接返回自身
        return node;
    }

    // ==================== Thread 相关节点 ====================

    /// <summary>
    /// 访问 ThreadLangValue 节点
    /// </summary>
    public LangValueType VisitThreadLangValue(ThreadLangValue node)
    {
        // 迁移自 ThreadLangValue.Run()
        // Thread 值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 ThreadClassLangValue 节点
    /// </summary>
    public LangValueType VisitThreadClassLangValue(ThreadClassLangValue node)
    {
        // 迁移自 ThreadClassLangValue.Run()
        // Thread 类值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 ThreadStaticMethodWrapper 节点
    /// </summary>
    public LangValueType VisitThreadStaticMethodWrapper(ThreadStaticMethodWrapper node)
    {
        // 迁移自 ThreadStaticMethodWrapper.Run()
        // Thread 静态方法包装器节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 EnumLangValue 节点
    /// </summary>
    public LangValueType VisitEnumLangValue(EnumLangValue node)
    {
        // 迁移自 EnumLangValue.Run()
        // 枚举值节点在解释器模式下直接返回自身
        return node;
    }

    // ==================== 特殊节点 ====================

    /// <summary>
    /// 访问 GenericInstanceExpression 节点
    /// </summary>
    public LangValueType VisitGenericInstanceExpression(GenericInstanceExpression node)
    {
        if (node.IsFunctionCall && node.BaseExpression is LangId { IdName: "Set" })
        {
            var typeArgument = node.TypeArguments.Count > 0 ? node.TypeArguments[0] : null;
            var arguments = new List<LangValueType>();
            foreach (var argument in node.CallArguments ?? [])
                arguments.Add(argument.Accept(this));
            return Old8Lang.GlobalFunctions.Implementations.SetFunction.CreateFromArguments(
                arguments, typeArgument, node.Position);
        }

        // 获取基础类型或函数
        var baseValue = node.BaseExpression.Accept(this);

        // 显式泛型调用：标识符绑定只返回同名声明的首个函数（通常是先声明的非泛型重载），
        // 因此需要回到完整重载表，按泛型参数个数重新挑选泛型版本。
        if (node.BaseExpression is LangId genericBaseId
            && baseValue is FuncLangValue boundFunc
            && (!boundFunc.IsGeneric || boundFunc.GenericParameters!.Count < node.TypeArguments.Count)
            && ResolveExplicitGenericFunction(genericBaseId, node.TypeArguments.Count, node.CallArguments?.Count)
                is { } resolvedGenericFunc)
        {
            baseValue = resolvedGenericFunc;
        }

        return EvaluateGenericInstance(node, baseValue);
    }

    /// <summary>按已解析的泛型类型/函数基础值完成显式泛型实例化或调用。</summary>
    internal LangValueType EvaluateGenericInstance(GenericInstanceExpression node, LangValueType baseValue)
    {
        // 从解释器获取类型注解管理器
        if (manager.Interpreter is null)
        {
            throw new InvalidOperationError(node, "无法获取 TypeAnnotationManager：解释器未初始化");
        }

        var typeAnnotationManager = manager.Interpreter.TypeAnnotationManager;

        var resolvedTypeArgs = new Dictionary<string, ITypeInfo>();

        // 处理泛型类
        if (baseValue is TypeTemplate typeTemplate)
        {
            if (typeTemplate.GenericParameters is null || typeTemplate.GenericParameters.Count == 0)
            {
                throw new InvalidOperationError(node, $"类型 {typeTemplate.ClassName} 不是泛型类");
            }

            // 显式实参、推断证据之后，缺失的尾部参数采用声明默认类型
            var effectiveTypeArguments = GenericDefaultResolver.Fill(
                typeTemplate.GenericParameters, node.TypeArguments, node.Position);

            // 解析类型参数
            for (int i = 0; i < effectiveTypeArguments.Count; i++)
            {
                var paramName = typeTemplate.GenericParameters[i].Name;
                var typeArgName = effectiveTypeArguments[i];

                ITypeInfo? typeInfo;
                if (manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } currentMapping &&
                    currentMapping.TryGetValue(typeArgName, out var directMapped))
                {
                    typeInfo = directMapped;
                }
                else
                {
                    var resolvedArgName = manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } mapping
                        ? FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(typeArgName, mapping)
                        : typeArgName;
                    // 使用 ParseTypeAnnotation 来正确处理可空类型和其他复杂类型
                    var parsedType = typeAnnotationManager.ParseTypeAnnotation(TypeAliasRuntime.ExpandAnnotation(resolvedArgName));
                    typeInfo = node.ConvertParsedTypeToTypeInfo(parsedType, typeAnnotationManager, manager);
                }

                if (typeInfo is null)
                {
                    // 类体内静态成员访问（Counter<T>.count）：T 是类自身的类型参数，
                    // 静态存储按类原名共享，不实例化即可解析。
                    if (!node.IsFunctionCall &&
                        typeTemplate.GenericParameters.Any(parameter => parameter.Name == typeArgName))
                    {
                        return typeTemplate;
                    }

                    throw new InvalidOperationError(node, $"未知的类型: {typeArgName}");
                }

                // 类型信息只保留容器基名且会展开别名；联合实参身份与约束别名须保留声明写法。
                if (TypeAliasRuntime.MayRequireValidation(typeArgName) ||
                    typeTemplate.IsUnion && typeArgName.EndsWith('>') && typeInfo.Name != typeArgName)
                {
                    typeInfo = new PrimitiveTypeInfo(
                        TypeTextSplitter.NormalizeSeparators(TypeAliasRuntime.ExpandSignature(typeArgName)));
                }

                resolvedTypeArgs[paramName] = typeInfo;
            }

            // 实例化泛型类
            var instantiatedTemplate = typeTemplate.InstantiateGeneric(resolvedTypeArgs, typeAnnotationManager, manager);

            // 如果后面跟着调用参数，创建实例
            if (node.IsFunctionCall)
            {
                var instance = instantiatedTemplate.CreateInstance(manager);
                instance.Init(manager.Interpreter);

                // 调用用户定义的 init 构造函数
                instance.CallInit(node.CallArguments!, node.NamedArgs, manager);

                return ApplyObjectInitializers(node.Initializers, instance);
            }

            // 否则返回实例化的类模板
            return instantiatedTemplate;
        }

        // 处理泛型函数
        if (baseValue is FuncLangValue funcValue)
        {
            if (funcValue.GenericParameters is null || funcValue.GenericParameters.Count == 0)
            {
                throw new InvalidOperationError(node, $"函数 {funcValue.Id?.IdName} 不是泛型函数");
            }

            var effectiveTypeArguments = GenericDefaultResolver.Fill(
                funcValue.GenericParameters, node.TypeArguments, node.Position);

            // 解析类型参数
            for (int i = 0; i < effectiveTypeArguments.Count; i++)
            {
                var paramName = funcValue.GenericParameters[i].Name;
                var typeArgName = effectiveTypeArguments[i];

                ITypeInfo? typeInfo;
                if (manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } currentMapping &&
                    currentMapping.TryGetValue(typeArgName, out var directMapped))
                {
                    typeInfo = directMapped;
                }
                else
                {
                    var resolvedArgName = manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } mapping
                        ? FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(typeArgName, mapping)
                        : typeArgName;
                    // 使用 ParseTypeAnnotation 来正确处理可空类型和其他复杂类型
                    var parsedType = typeAnnotationManager.ParseTypeAnnotation(TypeAliasRuntime.ExpandAnnotation(resolvedArgName));
                    typeInfo = node.ConvertParsedTypeToTypeInfo(parsedType, typeAnnotationManager, manager);
                }

                if (typeInfo is not null && TypeAliasRuntime.MayRequireValidation(typeArgName))
                    typeInfo = new PrimitiveTypeInfo(TypeAliasRuntime.ExpandSignature(typeArgName));
                resolvedTypeArgs[paramName] =
                    typeInfo ?? throw new InvalidOperationError(node, $"未知的类型: {typeArgName}");
            }

            // 实例化泛型函数
            var instantiatedFunc = funcValue.InstantiateGeneric(resolvedTypeArgs, typeAnnotationManager, manager);

            // 调用实例化后的函数
            if (node.IsFunctionCall)
            {
                var callArguments = CallSpreadRuntime.HasSpread(node.CallArguments!)
                    ? ExpandSpreadArguments(node.CallArguments!)
                    : node.CallArguments!;
                return instantiatedFunc.Run(manager, callArguments, node.NamedArgs, node.Position);
            }

            // 返回实例化的函数（作为一等公民）
            return instantiatedFunc;
        }

        throw new InvalidOperationError(node, $"表达式 {node.BaseExpression} 不是泛型类型或泛型函数");
    
    
    }

    /// <summary>
    /// 在全部同名声明中解析显式泛型调用的目标函数。
    /// 解释器的标识符绑定只返回同名声明的首个函数（见 <see cref="VariateManager.GetAny"/>），
    /// 显式泛型调用必须按泛型参数个数回到整张重载表匹配，否则先声明的非泛型重载会盖住泛型版本。
    /// 名字解析遵循原有遮蔽规则：内层作用域一旦绑定该名字，就只在该层找泛型重载；
    /// 顶层函数平铺在导入信息里，按声明顺序扫描；同泛型参数个数的多个候选里优先形参个数与实参一致的声明。
    /// </summary>
    private FuncLangValue? ResolveExplicitGenericFunction(LangId id, int typeArgumentCount, int? callArgumentCount)
    {
        // 嵌套函数存放在作用域栈里，内层优先（与 GetValue 的查找方向一致）
        for (var scopeIndex = manager.Scopes.Count - 1; scopeIndex >= 0; scopeIndex--)
        {
            if (!manager.Scopes[scopeIndex].TryGetValue(id.IdName, out var localValue)) continue;

            // 内层已绑定该名字：找到匹配的泛型版本就返回，否则保持遮蔽语义不再向外层找
            return localValue is FuncLangValue { IsGeneric: true } localFunc
                   && localFunc.GenericParameters!.Count == typeArgumentCount
                ? localFunc
                : null;
        }

        // 顶层函数平铺在导入信息里，同名重载不会被合并
        var candidates = manager.ImportInfos
            .OfType<FuncLangValue>()
            .Where(func => func.IsGeneric
                           && func.Id?.IdName == id.IdName
                           && func.GenericParameters!.Count == typeArgumentCount)
            .ToList();

        if (candidates.Count <= 1) return candidates.FirstOrDefault();

        if (callArgumentCount is { } argCount)
        {
            var sameParameterCount = candidates.Where(c => (c.Ids?.Count ?? 0) == argCount).ToList();
            if (sameParameterCount.Count > 0) return sameParameterCount[0];
        }

        return candidates[0];
    }

    /// <summary>
    /// 访问 LinqExpression 节点
    /// </summary>
    public LangValueType VisitLinqExpression(LinqExpression node)
    {

        var executor = new LinqQueryExecutor(manager);
        return executor.ExecuteQuery(node);
    
    
    }

    /// <summary>
    /// 访问 AssertClassLangValue 节点
    /// </summary>
    public LangValueType VisitAssertClassLangValue(AssertClassLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 AssertStaticMethodWrapper 节点
    /// </summary>
    public LangValueType VisitAssertStaticMethodWrapper(AssertStaticMethodWrapper node)
    {
        return node;
    }

    /// <summary>
    /// 访问 LockedVariableLangValue 节点
    /// </summary>
    public LangValueType VisitLockedVariableLangValue(LockedVariableLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 MockLibClassLangValue 节点
    /// </summary>
    public LangValueType VisitMockLibClassLangValue(MockLibClassLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 MockLibStaticMethodWrapper 节点
    /// </summary>
    public LangValueType VisitMockLibStaticMethodWrapper(MockLibStaticMethodWrapper node)
    {
        return node;
    }

    /// <summary>
    /// 访问 MockObjectLangValue 节点
    /// </summary>
    public LangValueType VisitMockObjectLangValue(MockObjectLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 TestRunnerClassLangValue 节点
    /// </summary>
    public LangValueType VisitTestRunnerClassLangValue(TestRunnerClassLangValue node)
    {
        return node;
    }
}
