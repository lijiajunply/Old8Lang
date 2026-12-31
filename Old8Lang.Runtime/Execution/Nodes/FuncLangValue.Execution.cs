using System.Reflection;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.Runtime.Contracts;
// ReSharper disable CheckNamespace
using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// FuncLangValue - 执行方法
/// </summary>
public partial class FuncLangValue
{

    /// <summary>
    /// 创建一个带有捕获作用域的函数副本
    /// 用于模块导入时，确保函数可以访问模块作用域中的变量
    /// </summary>
    /// <param name="manager">要捕获的作用域</param>
    /// <returns>带有捕获作用域的函数副本</returns>

    public FuncLangValue CreateWithCapturedScope(VariateManager manager)
    {
        // 如果是原生方法，直接返回自身（原生方法不需要捕获作用域）
        if (Method is not null)
        {
            return this;
        }

        // 创建带有捕获作用域的函数副本
        return new FuncLangValue(Id, Ids ?? [], BlockStatement, GenericParameters, Position, IsLambda)
        {
            CapturedScope = manager.Clone(),
            Contract = Contract,
            OwnerContract = OwnerContract,
            ContractSyntax = ContractSyntax
        };
    }

    /// <summary>
    /// 判断闭包创建时所在的外层帧是否仍然存活。
    /// </summary>
    /// <remarks>
    /// 通过作用域令牌的身份比较来判断：作用域字典在退出后会被清空并放回缓存池复用，
    /// 令牌对象则一次性分配、从不复用，因此不会把复用的帧误认成原来那个帧。
    /// </remarks>
    internal bool ClosureFrameStillAlive(VariateManager home)
    {
        // 外层管理器不是线程安全的：只有同一线程上的调用才能写回外层帧
        if (CapturedHomeThreadId != Environment.CurrentManagedThreadId)
        {
            return false;
        }

        var tokens = CapturedHomeTokens;
        // 作用域与令牌必须仍一一对应，否则无法用令牌可靠判断帧的存活
        if (tokens is null ||
            home.ScopeTokens.Count != home.Scopes.Count ||
            home.ScopeTokens.Count < tokens.Length)
        {
            return false;
        }

        for (var i = 0; i < tokens.Length; i++)
        {
            if (!ReferenceEquals(home.ScopeTokens[i], tokens[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 执行生成器函数，返回下一个值
    /// </summary>
    /// <param name="variateManagerFunc">变量管理器</param>
    /// <param name="ids">参数列表</param>
    /// <param name="obj">对象实例</param>
    /// <returns>生成器的下一个值</returns>

    public LangValueType RunGenerator(VariateManager variateManagerFunc, List<LangExpression> ids, object? obj = null)
    {
        // 创建一个新的变量管理器来执行生成器
        var generatorManager = new VariateManager
        {
            LangInfo = variateManagerFunc.LangInfo,
            Path = variateManagerFunc.Path,
            Interpreter = variateManagerFunc.Interpreter,
            StandardLibraries = variateManagerFunc.StandardLibraries,
            IsFunc = true
        };

        // 处理参数
        if (Ids is not null && Ids.Count != 0)
        {
            var paramValues = ProcessAndValidateParameters(ids, variateManagerFunc);

            // 设置参数值到生成器的变量管理器
            for (var i = 0; i < Ids.Count; i++)
            {
                if (IsDiscardLambdaParameter(i)) continue;
                generatorManager.SetParameter(Ids[i], paramValues[i]);
            }
        }

        // 运行函数体
        BlockStatement.Accept(RuntimeVisitors.CreateInterpreter(generatorManager));

        return generatorManager.Result;
    }


    /// <summary>
    /// 执行函数调用，支持命名参数
    /// </summary>
    /// <param name="variateManagerFunc">调用时的变量管理器</param>
    /// <param name="positionalArgs">位置参数表达式列表</param>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置信息</param>
    /// <param name="obj">对象实例（方法调用时使用）</param>
    /// <returns>函数执行结果</returns>

    public virtual LangValueType Run(VariateManager variateManagerFunc, List<LangExpression> positionalArgs,
        List<NamedArgument>? namedArgs, SourcePosition callPosition, object? obj = null)
    {
        // 如果没有命名参数，直接进入统一执行核心并保留调用点位置。
        // IL 委托包装器（IlDelegateFuncLangValue）同时重写五参 Run，拦截其委托调用。
        if (namedArgs is null || namedArgs.Count == 0)
        {
            return RunCore(variateManagerFunc, positionalArgs, obj, callPosition);
        }

        // 如果是原生 .NET 方法，需要特殊处理
        if (Method is not null)
        {
            var reorderedArgs = ReorderNativeMethodArguments(positionalArgs, namedArgs, callPosition, obj);
            return RunCore(variateManagerFunc, reorderedArgs, obj, callPosition);
        }

        // Old8Lang 函数：将命名参数转换为位置参数
        var reorderedOld8Args = ReorderArgumentsWithNamedParameters(positionalArgs, namedArgs, callPosition);

        // 使用重新排序后的参数调用原有方法
        return RunCore(variateManagerFunc, reorderedOld8Args, obj, callPosition);
    }

    /// <summary>
    /// 将位置参数和命名参数重新排序为完整的位置参数列表
    /// </summary>
    /// <param name="positionalArgs">位置参数列表</param>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置</param>
    /// <returns>重新排序后的参数列表</returns>

    internal List<LangExpression> ReorderArgumentsWithNamedParameters(
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPosition)
    {
        if (Ids is null || Ids.Count == 0)
        {
            if (namedArgs.Count > 0)
            {
                throw new ArgumentError(callPosition,
                    $"函数 '{Id?.IdName ?? "匿名函数"}' 不接受任何参数，但提供了命名参数");
            }

            return positionalArgs;
        }

        // 1. 验证命名参数的合法性
        ValidateNamedArguments(namedArgs, callPosition);

        // 2. 创建参数槽位数组
        var paramSlots = new LangExpression?[Ids.Count];
        var parameterFilled = new bool[Ids.Count];

        // 3. 填充位置参数
        for (int i = 0; i < positionalArgs.Count; i++)
        {
            if (i >= Ids.Count)
            {
                throw new ArgumentError(callPosition,
                    $"函数 '{Id?.IdName}' 期望最多 {Ids.Count} 个参数，但位置参数提供了 {positionalArgs.Count} 个");
            }

            paramSlots[i] = positionalArgs[i];
            parameterFilled[i] = true;
        }

        // 4. 填充命名参数
        foreach (var namedArg in namedArgs)
        {
            // 查找参数索引
            int paramIndex = -1;
            for (int i = 0; i < Ids.Count; i++)
            {
                if (Ids[i].IdName == namedArg.Name)
                {
                    paramIndex = i;
                    break;
                }
            }

            if (paramIndex == -1)
            {
                throw new ArgumentError(namedArg.Position,
                    $"函数 '{Id?.IdName}' 没有名为 '{namedArg.Name}' 的参数");
            }

            // 检查是否已经通过位置参数提供
            if (parameterFilled[paramIndex])
            {
                throw new ArgumentError(namedArg.Position,
                    $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定");
            }

            paramSlots[paramIndex] = namedArg.Value;
            parameterFilled[paramIndex] = true;
        }

        // 5. 填充默认参数值或验证必需参数
        for (int i = 0; i < Ids.Count; i++)
        {
            if (!parameterFilled[i])
            {
                // 检查是否有默认值
                if (Ids[i].DefaultValue is not null)
                {
                    // 使用默认值
                    paramSlots[i] = Ids[i].DefaultValue;
                }
                else if (Ids[i].IsParams)
                {
                    // params 参数，创建空数组
                    paramSlots[i] = new ArrayLangValue(new List<LangExpression>(), elementType: null, Ids[i].Position);
                }
                else
                {
                    throw new ArgumentError(callPosition,
                        $"函数 '{Id?.IdName}' 的必需参数 '{Ids[i].IdName}' (第{i + 1}个参数) 未提供值");
                }
            }
        }

        // 6. 转换为列表并返回
        // 所有槽位都应该已经被填充，不应该有 null
        var result = new List<LangExpression>(paramSlots.Length);
        for (int i = 0; i < paramSlots.Length; i++)
        {
            if (paramSlots[i] is null)
            {
                throw new ArgumentError(callPosition,
                    $"内部错误：函数 '{Id?.IdName}' 的参数槽位 {i} 未被填充");
            }

            result.Add(paramSlots[i]!);
        }

        return result;
    }

    /// <summary>
    /// 验证命名参数的合法性
    /// </summary>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置</param>

    internal void ValidateNamedArguments(List<NamedArgument> namedArgs, SourcePosition callPosition)
    {
        // 检查命名参数是否重复
        var seenNames = new HashSet<string>();
        foreach (var namedArg in namedArgs.Where(namedArg => !seenNames.Add(namedArg.Name)))
        {
            throw new ArgumentError(namedArg.Position,
                $"命名参数 '{namedArg.Name}' 重复指定");
        }

        // 检查是否尝试对 params 参数使用命名参数
        if (Ids is not null)
        {
            foreach (var paramsName in from t in Ids
                     where t.IsParams
                     select t.IdName
                     into paramsName
                     where namedArgs.Any(na => na.Name == paramsName)
                     select paramsName)
            {
                throw new ArgumentError(callPosition,
                    $"不支持对 params 参数 '{paramsName}' 使用命名参数");
            }
        }
    }

    /// <summary>
    /// 为原生 .NET 方法重新排序参数（支持命名参数）
    /// </summary>
    /// <param name="positionalArgs">位置参数列表</param>
    /// <param name="namedArgs">命名参数列表</param>
    /// <param name="callPosition">调用位置</param>
    /// <param name="obj">对象实例（方法调用时使用）</param>
    /// <returns>重新排序后的参数列表</returns>
    internal List<LangExpression> ReorderNativeMethodArguments(
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPosition,
        object? obj)
    {
        if (Method is null)
        {
            throw new InvalidOperationError(callPosition, "方法引用为空");
        }

        // 获取方法的所有参数
        var methodParams = Method.GetParameters();
        var paramStartIndex = obj is not null ? 1 : 0; // 如果有 this 参数，跳过第一个参数
        var effectiveParams = methodParams.Skip(paramStartIndex).ToArray();

        // 1. 验证命名参数的合法性
        var seenNames = new HashSet<string>();
        foreach (var namedArg in namedArgs)
        {
            if (!seenNames.Add(namedArg.Name))
            {
                throw new ArgumentError(namedArg.Position,
                    $"命名参数 '{namedArg.Name}' 重复指定");
            }
        }

        // 2. 创建参数槽位数组
        var paramSlots = new LangExpression?[effectiveParams.Length];
        var parameterFilled = new bool[effectiveParams.Length];

        // 3. 填充位置参数
        for (int i = 0; i < positionalArgs.Count; i++)
        {
            if (i >= effectiveParams.Length)
            {
                throw new ArgumentError(callPosition,
                    $"方法 '{Method.Name}' 期望最多 {effectiveParams.Length} 个参数，但位置参数提供了 {positionalArgs.Count} 个");
            }

            paramSlots[i] = positionalArgs[i];
            parameterFilled[i] = true;
        }

        // 4. 填充命名参数
        foreach (var namedArg in namedArgs)
        {
            // 查找参数索引
            int paramIndex = -1;
            for (int i = 0; i < effectiveParams.Length; i++)
            {
                if (effectiveParams[i].Name == namedArg.Name)
                {
                    paramIndex = i;
                    break;
                }
            }

            if (paramIndex == -1)
            {
                throw new ArgumentError(namedArg.Position,
                    $"方法 '{Method.Name}' 没有名为 '{namedArg.Name}' 的参数");
            }

            // 检查是否已经通过位置参数提供
            if (parameterFilled[paramIndex])
            {
                throw new ArgumentError(namedArg.Position,
                    $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定");
            }

            paramSlots[paramIndex] = namedArg.Value;
            parameterFilled[paramIndex] = true;
        }

        // 5. 填充默认参数值或验证必需参数
        for (int i = 0; i < effectiveParams.Length; i++)
        {
            if (!parameterFilled[i])
            {
                // 检查是否有默认值
                if (effectiveParams[i].HasDefaultValue)
                {
                    // 对于有默认值的参数，我们不需要在这里填充
                    // 因为 Run 方法会处理默认值
                    // 但我们需要标记这个槽位为已填充（使用 null 占位）
                    paramSlots[i] = null;
                }
                else
                {
                    throw new ArgumentError(callPosition,
                        $"方法 '{Method.Name}' 的必需参数 '{effectiveParams[i].Name}' (第{i + 1}个参数) 未提供值");
                }
            }
        }

        // 6. 转换为列表并返回（过滤掉 null 占位符）
        var result = new List<LangExpression>();
        for (int i = 0; i < paramSlots.Length; i++)
        {
            if (paramSlots[i] is not null)
            {
                result.Add(paramSlots[i]!);
            }
        }

        return result;
    }


    public virtual LangValueType Run(VariateManager variateManagerFunc, List<LangExpression> ids, object? obj = null)
    {
        return RunCore(variateManagerFunc, ids, obj, default);
    }

    /// <summary>
    /// 函数执行的统一实现：<paramref name="callPosition"/> 用于原生方法（模块桥接）
    /// 在调用点报参数错误，缺省时回落到函数自身声明的 <see cref="LangValueType.Position"/>。
    /// </summary>
    private LangValueType RunCore(VariateManager variateManagerFunc, List<LangExpression> ids, object? obj,
        SourcePosition callPosition)
    {
        using var functionScope = LangErrorRuntime.BeginFunctionScope();

        // 延迟应用装饰器：在函数第一次被调用时应用装饰器
        if (Decorators is { Count: > 0 } && !_decoratorsApplied)
        {
            _decoratorsApplied = true;
            _decoratedFunc = ApplyDecoratorsLazy(variateManagerFunc);
        }

        // 如果有应用装饰器后的函数，使用它来执行
        if (_decoratedFunc is not null)
        {
            return _decoratedFunc.Run(variateManagerFunc, ids, null, callPosition, obj);
        }

        if (Method is not null)
        {
            // 原生方法（模块桥接等）自身的 Position 通常是 default(0:0)，
            // 错误必须优先使用调用点位置，否则诊断永远指向 0:0。
            var errorPosition = callPosition.Line > 0 ? callPosition : Position;
            // 获取方法的所有参数
            var methodParams = Method.GetParameters();
            var expectedParams = methodParams.Length;
            if (obj is not null) expectedParams--; // 如果有this参数，减去1
            var actualParams = ids.Count;

            // 检查参数数量是否匹配，考虑可选参数
            if (actualParams > expectedParams)
            {
                throw new ArgumentError(errorPosition,
                    $"方法 '{Method.Name}' 期望最多 {expectedParams} 个参数，但实际提供了 {actualParams} 个参数");
            }

            // 检查是否所有缺失的参数都是可选参数
            if (actualParams < expectedParams)
            {
                // 计算缺失参数的起始索引（考虑 this 参数）
                var startIndex = obj is not null ? actualParams + 1 : actualParams;

                // 检查从 actualParams 开始的所有参数是否都有默认值
                for (int i = startIndex; i < methodParams.Length; i++)
                {
                    if (!methodParams[i].HasDefaultValue)
                    {
                        throw new ArgumentError(errorPosition,
                            $"方法 '{Method.Name}' 的参数 '{methodParams[i].Name}' 缺少实参且没有默认值");
                    }
                }
            }

            var values = ids.Select(expr => expr.Accept(RuntimeVisitors.CreateInterpreter(variateManagerFunc))).ToList();
            var convertedValues = values
                // 函数与类实例没有对应的 CLR 值，原样交给宿主；类实例的 GetValue 只会得到空 object。
                .Select(static value => value is FuncLangValue or AsyncFuncLangValue or AnyLangValue ? value : value.GetValue())
                .ToArray();

            // 根据目标参数类型转换参数
            var adjustedParams = new object?[convertedValues.Length];
            var paramStartIndex = obj is not null ? 1 : 0; // 如果有 this 参数，跳过第一个参数

            for (int i = 0; i < convertedValues.Length; i++)
            {
                var methodParamIndex = i + paramStartIndex;
                var targetType = methodParams[methodParamIndex].ParameterType;
                var value = convertedValues[i];

                // 将语言集合转换为目标数组，同时保留可以表示的 null 元素。
                if (targetType.IsArray && value is List<object?> list)
                {
                    var elementType = targetType.GetElementType()!;
                    var underlyingType = Nullable.GetUnderlyingType(elementType);
                    var array = Array.CreateInstance(elementType, list.Count);
                    for (int j = 0; j < list.Count; j++)
                    {
                        var element = list[j];
                        if (element is null && elementType.IsValueType && underlyingType is null)
                            throw new InvalidCastException($"无法将 null 转换为数组元素类型 '{elementType}'。");

                        var converted = element is null || elementType.IsInstanceOfType(element)
                            ? element
                            : ConvertArgument(element, underlyingType ?? elementType, errorPosition);
                        array.SetValue(converted, j);
                    }

                    adjustedParams[i] = array;
                }
                // 如果值为 null 且目标是可空类型，直接赋 null
                else if (value is null && targetType.IsGenericType &&
                         targetType.GetGenericTypeDefinition() == typeof(Nullable<>))
                {
                    adjustedParams[i] = null;
                }
                // 如果值不为 null 且类型不匹配，尝试类型转换
                else if (value is not null && !targetType.IsInstanceOfType(value))
                {
                    try
                    {
                        // 处理可空类型
                        var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;
                        adjustedParams[i] = ConvertArgument(value, underlyingType, errorPosition);
                    }
                    catch (InvalidCastException)
                    {
                        // 如果转换失败，保持原值，让反射调用时报错
                        adjustedParams[i] = value;
                    }
                }
                else
                {
                    adjustedParams[i] = value;
                }
            }

            // 如果有可选参数缺失，需要填充默认值
            object?[] finalParams;
            if (actualParams < expectedParams)
            {
                finalParams = new object?[expectedParams];
                Array.Copy(adjustedParams, finalParams, actualParams);

                // 填充默认值
                var startIndex = obj is not null ? actualParams + 1 : actualParams;
                for (int i = startIndex; i < methodParams.Length; i++)
                {
                    var targetIndex = obj is not null ? i - 1 : i;
                    finalParams[targetIndex] = methodParams[i].DefaultValue;
                }
            }
            else
            {
                finalParams = adjustedParams;
            }

            object? invoke;
            try
            {
                // 入栈：记录函数调用并暴露当前作用域，供原生模块方法捕获回调所在作用域
                // 反射调用原生方法属桥接帧，不进语言可见调用栈
                Old8Exception.PushCallStack(Method?.Name ?? "Unknown", errorPosition, isInternal: true);
                using var nativeCallScope = VariateManager.PushNativeCallManager(variateManagerFunc);

                // 使用委托缓存优化反射调用性能
                invoke = Method is not null ? MethodInvokerCache.Invoke(Method, obj, finalParams) : null;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                // 反射调用包装的原生异常：转换为带动错误码的语言异常，
                // 否则语言层 catch 到的只是 .NET 异常对象（且三个模式表现不一致）。
                throw HostExceptionBridge.Translate(ex.InnerException, errorPosition);
            }
            catch (Exception ex) when (ex is not Old8Exception and not LangThrownException)
            {
                // 委托缓存直接调用原生方法，宿主异常不会被包装成 TargetInvocationException。
                // 语言 throw 的 LangThrownException 必须原样透传，其余统一转成语言错误。
                throw HostExceptionBridge.Translate(ex, errorPosition);
            }
            catch (ArgumentException ex)
            {
                // 模块方法用 ArgumentException 报告实参不合法（例如语言集合无法转为宿主集合）。
                // 包装为语言参数错误，使 try/catch 在三种模式下都能捕获，而不是抛宿主异常。
                throw new ArgumentError(errorPosition,
                    $"调用原生方法 '{Method?.Name}' 失败：{ex.Message}");
            }
            catch (InvalidCastException ex)
            {
                // 实参无法转换为原生方法声明的形参类型（如非列表实参绑定 params 数组）。
                // 同样包装为语言参数错误，避免宿主异常穿透语言层。
                throw new ArgumentError(errorPosition,
                    $"调用原生方法 '{Method?.Name}' 失败：实参类型不匹配（{ex.Message}）");
            }
            finally
            {
                // 出栈：函数调用结束
                Old8Exception.PopCallStack();
            }

            // 有返回值的方法返回 null 是语言 null；只有 void 方法才没有值。
            if (invoke is null)
                return Method is null || Method.ReturnType == typeof(void)
                    ? VoidLangValue.Instance
                    : NullLangValue.Instance;

            var manager = new VariateManager { StandardLibraries = variateManagerFunc.StandardLibraries };
            var convertedValue = HostTaskBridge.ConvertResult(invoke, errorPosition);
            manager.Init(new Dictionary<string, LangValueType> { { "base", convertedValue } });
            manager.IsClass = false;
            manager.Result = convertedValue;
            _func?.Run(manager, ids);
            return manager.Result;
        }

        // 检查参数数量是否匹配，但允许省略带默认参数的实参
        if (Ids is not null)
        {
            var expectedParams = Ids.Count;
            var actualParams = ids.Count;

            // 检查是否有 params 参数
            var hasParamsParameter = Ids.Any(id => id.IsParams);

            // 如果有 params 参数，允许传入任意数量的参数（大于等于普通参数的数量）
            // 如果没有 params 参数，只检查最大参数数量，允许实际参数少于期望参数（如果有默认参数）
            if (!hasParamsParameter && actualParams > expectedParams)
            {
                throw new ArgumentError(Position,
                    $"函数 '{Id?.IdName}' 期望最多 {expectedParams} 个参数，但实际提供了 {actualParams} 个参数");
            }
        }

        // 检查是否是生成器函数
        if (IsGenerator)
        {
            // 对于生成器函数，我们需要特殊处理
            // 生成器函数在调用时，应该返回一个GeneratorLangValue对象
            // 这个对象包含了生成器函数的引用和调用时的参数值

            // 使用统一的参数处理方法
            var paramValues = ProcessAndValidateParameters(ids, variateManagerFunc);

            // 注意：新架构不再使用 LocalState，而是通过 ParameterValues 传递参数
            // GeneratorLangValue.Run 方法会在创建状态机时处理参数设置

            // 对于生成器函数，返回GeneratorLangValue对象，而不是直接执行
            var generator = new GeneratorLangValue(this, Position);

            // 将参数值设置到生成器的 ParameterValues 中
            if (Ids is { Count: > 0 })
            {
                for (var i = 0; i < Ids.Count; i++)
                {
                    if (IsDiscardLambdaParameter(i)) continue;
                    var paramId = Ids[i];
                    var paramValue = paramValues[i];
                    generator.SetParameter(paramId.IdName, paramValue);
                }
            }

            return generator;
        }

        // 调用方法体
        // 递归深度检查
        variateManagerFunc.RecursionDepth++;

        // 提前声明executionManager以便在finally中使用
        VariateManager? executionManager = null;

        // 实例方法体内裸名读写的静态字段：注入的是当前值快照，退出时把改动写回声明该字段的类模板。
        List<(TypeTemplate Owner, string Name, LangValueType Injected)>? injectedStaticFields = null;

        // 函数出口在异常路径同样要恢复调用者的返回值槽与控制标志（T20）：
        // 函数体内 finally 的 return 不得停留在调用者的完成状态上。
        Action? restoreCallerState = null;

        try
        {
            // 入栈：记录函数调用
            Old8Exception.PushCallStack(Id?.IdName ?? "anonymous", Position);

            // 如果有捕获的作用域（闭包），使用捕获的作用域而不是调用时的作用域
            // 这样函数体就能访问定义时的外部变量
            if (CapturedScope is not null)
            {
                // 若闭包定义时的外层帧还活着，就直接在外层帧上执行，
                // 使闭包内对局部变量的赋值写回外层（具名嵌套函数一直如此）；
                // 外层帧已退出时退回快照，保证闭包在函数返回后仍可使用。
                if (CapturedHomeManager is not null && ClosureFrameStillAlive(CapturedHomeManager))
                {
                    executionManager = CapturedHomeManager;
                }
                else if (CapturedFrame is not null)
                {
                    // 外层帧已退出 / 跨线程：与同帧惰性推导式共享同一组绑定字典
                    executionManager = CapturedFrame.CreateView();
                }
                else
                {
                    executionManager = CapturedScope;
                }

                // 增加递归深度
                executionManager.RecursionDepth = variateManagerFunc.RecursionDepth;
            }
            else if (DeclaringManager is not null)
            {
                // 顶层具名函数按词法作用域执行：从定义处的全局环境派生新帧，
                // 调用者的局部帧不进入函数体（与 IL/VM 的编译期绑定一致）。
                executionManager = DeclaringManager.NewGlobalScopeManager();
                executionManager.IsClass = false;
                executionManager.ParameterShadowedFields = null;
                executionManager.FieldBindingScopeDepth = -1;
                executionManager.RecursionDepth = variateManagerFunc.RecursionDepth;
            }
            else
            {
                // 没有捕获作用域，使用调用时的作用域
                executionManager = variateManagerFunc;
            }

            executionManager.AddChildren();

            // 闭包在存活的调用者帧上执行时，不要污染调用者的返回值槽
            var originalResult = executionManager.Result;

            // 保存当前的函数返回类型，避免嵌套调用时被覆盖
            var originalReturnType = executionManager.CurrentFunctionReturnType;
            var originalTypeArgumentMapping = executionManager.CurrentFunctionTypeArgumentMapping;
            var originalScopeBaseDepth = executionManager.CurrentFunctionScopeBaseDepth;

            // 保存当前的IsReturn标志，防止函数调用影响生成器上下文
            var originalIsReturn = executionManager.IsReturn;

            // 保存调用者的函数上下文标志：函数体内置 true 以便嵌套具名函数登记为局部，
            // 但调用返回后必须还原，否则顶层随后的函数声明会被当成局部登记，
            // 只有 ImportInfos 可见它们的按名调用（如 IL 装饰器转发）就会失败。
            var originalIsFunc = executionManager.IsFunc;

            // 保存并清除生成器上下文，防止函数内部错误地操作生成器状态
            // 函数应该以标准模式执行，即使它是在生成器中被调用的
            var originalGeneratorContext = executionManager.GeneratorContext;
            executionManager.GeneratorContext = null;

            var callerStateManager = executionManager;
            restoreCallerState = () =>
            {
                callerStateManager.Result = originalResult;
                callerStateManager.IsReturn = originalIsReturn;
                callerStateManager.IsFunc = originalIsFunc;
                callerStateManager.GeneratorContext = originalGeneratorContext;
                callerStateManager.CurrentFunctionReturnType = originalReturnType;
                callerStateManager.CurrentFunctionTypeArgumentMapping = originalTypeArgumentMapping;
                callerStateManager.CurrentFunctionScopeBaseDepth = originalScopeBaseDepth;
            };

            executionManager.IsFunc = true; // 设置为函数上下文
            executionManager.CurrentFunctionReturnType = Id?.AssumptionType; // 设置当前函数的返回类型注解（Id.AssumptionType包含了返回类型）
            executionManager.CurrentFunctionScopeBaseDepth = executionManager.Scopes.Count - 1;

            // 设置当前函数的泛型类型参数映射
            // 若已有外层泛型上下文（如泛型类方法内调用泛型函数或嵌套泛型函数），则合并映射并让内层覆盖同名类型参数
            if (TypeArgumentMapping is not null)
            {
                if (originalTypeArgumentMapping is null)
                {
                    executionManager.CurrentFunctionTypeArgumentMapping = TypeArgumentMapping;
                }
                else
                {
                    var mergedMapping = new Dictionary<string, TypeSystem.ITypeInfo>(originalTypeArgumentMapping);
                    foreach (var kv in TypeArgumentMapping)
                    {
                        mergedMapping[kv.Key] = kv.Value;
                    }

                    executionManager.CurrentFunctionTypeArgumentMapping = mergedMapping;
                }
            }

            // 将静态成员添加到方法的变量管理器中。
            // 方法体里的裸名静态字段按「方法声明类 → 父类」词法链注入：父类方法读到父类声明，
            // 子类方法能读到继承来的静态字段（Todo「静态字段裸名不沿父类链继承」）。注入值取类级存储的当前值，
            // 方法返回时把被改动的字段写回声明类，避免每次调用都回到初值。
            // 静态方法的声明类优先于接收者/调用者类：子类静态方法里裸名调用继承来的父类静态方法时，
            // 父类方法体必须看到父类自己的静态字段，而不是子类同名声明（批次 47）。
            var thisValue = executionManager.GetValue(new LangId("this"));
            var staticOwnerTemplate = StaticDeclaringClassName is { Length: > 0 } declaringClassName
                ? executionManager.ResolveTypeTemplate(declaringClassName)
                : null;
            var instanceTemplate = staticOwnerTemplate is null && thisValue is AnyLangValue thisInstance
                ? executionManager.ResolveTypeTemplate(
                    executionManager.CurrentExecutingClassName ?? thisInstance.ClassId.IdName)
                : null;
            var classTemplate = staticOwnerTemplate ?? instanceTemplate;

            if (classTemplate is not null)
            {
                // 形参同名时按语言惯例遮蔽静态字段（IL/VM 均如此），此时不注入也不写回。
                HashSet<string>? parameterNames = null;
                if (Ids is not null)
                {
                    parameterNames = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var parameterId in Ids)
                    {
                        parameterNames.Add(parameterId.IdName);
                    }
                }

                injectedStaticFields = [];
                foreach (var (owner, name, value, isField) in
                         classTemplate.EnumerateStaticMembersAlongChain(executionManager))
                {
                    if (parameterNames is not null && parameterNames.Contains(name))
                    {
                        continue;
                    }

                    executionManager.Set(new LangId(name), value);
                    if (isField)
                    {
                        injectedStaticFields.Add((owner, name, value));
                    }
                }
            }
            else if (thisValue is AnyLangValue)
            {
                // 类模板不可见时保持旧行为：把作用域里所有类型模板的静态成员注入当前帧。
                foreach (var importInfo in executionManager.ImportInfos)
                {
                    if (importInfo is TypeTemplate typeTemplate)
                    {
                        foreach (var staticMember in typeTemplate.StaticVariates)
                        {
                            executionManager.Set(staticMember.Key,
                                staticMember.Value.Accept(RuntimeVisitors.CreateInterpreter(executionManager)));
                        }
                    }
                }
            }

            var boundParamValues = new List<LangValueType>();
            if (Ids is not null && Ids.Count != 0)
            {
                // 首次调用时初始化默认参数值缓存
                if (CachedDefaultValues is null && Ids.Any(id => id.DefaultValue is not null))
                {
                    InitializeDefaultValueCache(executionManager);
                }

                // 使用统一的参数处理方法
                var paramValues = ProcessAndValidateParameters(ids, variateManagerFunc, executionManager);
                boundParamValues = paramValues;

                // 然后将所有参数值（包括默认参数）设置到函数的变量管理器中
                // 使用SetParameter确保参数在当前作用域中创建新变量，保持递归调用中的独立性
                for (var i = 0; i < Ids.Count; i++)
                {
                    if (IsDiscardLambdaParameter(i)) continue;
                    executionManager.SetParameter(Ids[i], paramValues[i]);
                }
            }

            var signaturePosition = callPosition.Line > 0 ? callPosition : Position;
            FunctionTypeCompatibility.Shape declaredFunctionShape = default;
            var hasDeclaredFunctionShape = !string.IsNullOrWhiteSpace(DeclaredFunctionType) &&
                FunctionTypeCompatibility.TryParseShape(DeclaredFunctionType, out declaredFunctionShape);
            if (hasDeclaredFunctionShape)
            {
                if (boundParamValues.Count != declaredFunctionShape.Parameters.Count)
                {
                    throw new TypeError(signaturePosition, DeclaredFunctionType!,
                        $"function/{boundParamValues.Count}",
                        $"回调 '{Id?.IdName ?? "anonymous"}' 参数数量不匹配");
                }

                for (var index = 0; index < declaredFunctionShape.Parameters.Count; index++)
                {
                    TypeAliasRuntime.ValidateConcreteValue(declaredFunctionShape.Parameters[index],
                        boundParamValues[index], signaturePosition,
                        $"回调 '{Id?.IdName ?? "anonymous"}' 第 {index + 1} 个参数");
                }
            }

            // 规约入口检查：先校验动态实参为严格标量并保存入口快照，再按入口不变量 → requires 顺序检查。
            EnsureContractsBound();
            var activeContract = Contract;
            // 入口顶层具名函数没有稳定的调用位置（VM/IL 同口径为未知）；类方法仍保留调用点。
            var effectiveCallPosition = DeclaringManager is null && callPosition.Line > 0
                ? callPosition
                : (SourcePosition?)null;
            Dictionary<int, ContractScalar>? contractSnapshots = null;
            Dictionary<string, ContractScalar>? oldFieldSnapshots = null;
            Func<string, ContractScalar?>? contractFieldLookup = null;
            if (activeContract is not null || OwnerContract is not null)
            {
                if (activeContract is not null)
                {
                    ContractRuntime.ValidateInterpreterArguments(activeContract, boundParamValues, effectiveCallPosition);
                    contractSnapshots = ContractRuntime.CaptureInterpreterSnapshots(activeContract, boundParamValues);
                }

                if ((activeContract?.HasImplicitThis ?? false) || OwnerContract is not null)
                {
                    var contractThisValue = executionManager.GetValue(new LangId("this")) as AnyLangValue;
                    contractFieldLookup = fieldName =>
                    {
                        LangValueType? value = null;
                        if (contractThisValue is not null)
                        {
                            // 仅当名字最近绑定确实是字段克隆帧、且没有被形参/局部变量遮蔽，
                            // 也没有通过 this.field 改写时，字段帧才是当前值；否则实例数据是权威来源。
                            var boundToFieldScope = executionManager.FieldBindingScopeDepth >= 0 &&
                                executionManager.GetBindingScopeDepth(fieldName) ==
                                executionManager.FieldBindingScopeDepth &&
                                executionManager.ParameterShadowedFields?.Contains(fieldName) != true &&
                                !contractThisValue.FieldsModifiedBySetField.Contains(fieldName);
                            if (boundToFieldScope)
                            {
                                value = executionManager.GetValue(new LangId(fieldName));
                            }

                            if (value is null &&
                                contractThisValue.InstanceData.TryGetValue(fieldName, out var instanceValue))
                            {
                                value = instanceValue;
                            }
                        }
                        else
                        {
                            value = executionManager.GetValue(new LangId(fieldName));
                        }

                        return ContractRuntime.TryReadField(value);
                    };
                }

                ContractRuntime.CheckInterpreterEntry(
                    activeContract,
                    OwnerContract,
                    Id?.IdName == "init",
                    contractSnapshots,
                    contractFieldLookup,
                    effectiveCallPosition);

                if (activeContract is { OldFieldKinds.Count: > 0 } && contractFieldLookup is not null)
                {
                    oldFieldSnapshots = ContractRuntime.CaptureOldFieldSnapshots(
                        activeContract, contractFieldLookup, activeContract.DeclarationPosition);
                }
            }

            // 保持函数上下文标志，确保变量遮蔽正常工作
            // executionManager.IsFunc = true; // 已经设置为true，不要重置

            // 运行方法体之前清空上一次调用残留的返回值：
            // Result 是变量管理器上的字段，若不重置，函数体未执行 return（走到末尾或条件分支跳过 return）时
            // 会把上一次调用的返回值当成自己的返回值返回
            executionManager.Result = VoidLangValue.Instance;

            // 运行方法体
            BlockStatement.Accept(RuntimeVisitors.CreateInterpreter(executionManager));

            // 保存返回值
            var result = executionManager.Result;

                // 规约出口检查：正常完成、defer 与 finally 收束后，先 ensures 再出口不变量。
            executionManager.ExecuteDefers();
            var exitOwnerContract = OwnerContract;
            if (activeContract is not null || exitOwnerContract is not null)
            {
                ContractScalar? resultScalar = null;
                if (activeContract is { HasResultValue: true })
                {
                    resultScalar = ContractRuntime.RequireInterpreterScalar(
                        result, activeContract.ReturnKind, activeContract.DeclarationPosition,
                        $"函数 '{activeContract.QualifiedName}' 的返回值 result");
                }

                ContractRuntime.CheckInterpreterExit(
                    activeContract,
                    exitOwnerContract,
                    contractSnapshots,
                    resultScalar,
                    contractFieldLookup,
                    effectiveCallPosition,
                    oldFieldSnapshots);
            }

            if (hasDeclaredFunctionShape)
            {
                TypeAliasRuntime.ValidateConcreteValue(declaredFunctionShape.ReturnType, result,
                    signaturePosition, $"回调 '{Id?.IdName ?? "anonymous"}' 返回值");
            }

            // 恢复调用者的返回值槽：闭包可能在外层帧上执行，返回值已存进 result，
            // 不能让它覆盖外层函数稍后自己的 return 结果
            executionManager.Result = originalResult;

            // 重置return标志为原始值，确保函数调用不会影响外部上下文
            // 特别重要：在生成器上下文中，函数的return不应该导致生成器退出
            executionManager.IsReturn = originalIsReturn;

            // 恢复生成器上下文
            executionManager.GeneratorContext = originalGeneratorContext;

            // 恢复原始的函数返回类型，避免嵌套调用时的类型污染
            executionManager.CurrentFunctionReturnType = originalReturnType;
            executionManager.CurrentFunctionTypeArgumentMapping = originalTypeArgumentMapping;
            executionManager.CurrentFunctionScopeBaseDepth = originalScopeBaseDepth;

            return result;
        }
        finally
        {
            // 在移除子作用域之前执行所有defer语句（此时变量仍然可见）
            // 必须在finally块中执行，以确保即使函数抛出异常，defer也能执行
            if (executionManager is not null)
            {
                executionManager.ExecuteDefers();

                // 裸名静态字段的改动写回类型级存储：与注入快照不同的才写，避免覆盖
                // 嵌套静态调用已经通过 SetStaticMember 写入的新值。
                if (injectedStaticFields is not null)
                {
                    foreach (var (template, name, injectedValue) in injectedStaticFields)
                    {
                        var currentValue = executionManager.GetValue(new LangId(name));
                        if (currentValue is null || ReferenceEquals(currentValue, injectedValue))
                        {
                            continue;
                        }

                        template.SetStaticMember(name, currentValue, executionManager);
                    }
                }

                // 移除子作用域，但是要注意，在init方法中使用this关键字设置的值已经被保存到实例中了
                // 所以这里移除子作用域不会影响实例的状态
                executionManager.RemoveChildren();

                // 正常路径此前已恢复过；异常路径也必须恢复，否则异常展开时
                // finally 的 return 会把 IsReturn/Result 泄漏给调用者。
                restoreCallerState?.Invoke();
            }

            // 确保递归深度总是被递减
            variateManagerFunc.RecursionDepth--;
            // 出栈：函数调用结束
            Old8Exception.PopCallStack();
        }
    }

    /// <summary>
    /// 延迟应用装饰器
    /// 在函数第一次被调用时应用装饰器
    /// </summary>
    /// <param name="manager">变量管理器</param>
    /// <returns>应用装饰器后的函数</returns>
    internal FuncLangValue ApplyDecoratorsLazy(VariateManager manager)
    {
        if (Decorators is null || Decorators.Count == 0)
        {
            return this;
        }

        var currentFunc = this;

        // 从下到上应用装饰器（最接近函数的装饰器最先应用）
        for (int i = Decorators.Count - 1; i >= 0; i--)
        {
            var decorator = Decorators[i];
            currentFunc = ApplySingleDecoratorLazy(decorator, currentFunc, manager);
        }

        return currentFunc;
    }

    /// <summary>
    /// 延迟应用单个装饰器
    /// </summary>
    internal FuncLangValue ApplySingleDecoratorLazy(FunctionDecorator decorator, FuncLangValue targetFunc,
        VariateManager manager)
        => ApplySingleDecoratorCore(decorator, targetFunc, manager, preserveReturnTypeAnnotation: false);

    /// <summary>
    /// 解释与编译路径共用的装饰器应用实现。
    /// </summary>
    /// <param name="decorator">参数。</param>
    /// <param name="manager">参数。</param>
    /// <param name="targetFunc">参数。</param>
    /// <param name="preserveReturnTypeAnnotation">返回包装函数时是否保留原函数 Id 的返回类型注解。</param>
    internal static FuncLangValue ApplySingleDecoratorCore(FunctionDecorator decorator, FuncLangValue targetFunc,
        VariateManager manager, bool preserveReturnTypeAnnotation)
    {
        // 将目标函数临时注册到全局作用域，以便装饰器可以引用它
        var tempFuncName = $"__temp_func_{Guid.NewGuid():N}";
        var tempFunc = new FuncLangValue(
            new LangId(tempFuncName, position: decorator.Position),
            targetFunc.Ids ?? [],
            targetFunc.BlockStatement,
            targetFunc.GenericParameters,
            targetFunc.Position,
            isLambda: false
        )
        {
            CapturedScope = targetFunc.CapturedScope
        };
        manager.AddClassAndFunc(tempFunc);

        LangValueType result;

        // 检查装饰器是否有参数
        if (decorator.Arguments is not null && decorator.Arguments.Count > 0)
        {
            // 带参数的装饰器：先调用装饰器函数获取包装器，然后用包装器包装目标函数
            var decoratorCallExpr = new FunctionCallExpression(
                new LangId(decorator.Name, position: decorator.Position),
                decorator.Arguments,
                decorator.Position
            );
            var wrapperFunc = decoratorCallExpr.Accept(RuntimeVisitors.CreateInterpreter(manager));

            if (wrapperFunc is not FuncLangValue wrapper)
            {
                throw new TypeError(decorator.Position, $"装饰器 '{decorator.Name}' 必须返回一个函数");
            }

            // 第二步：调用包装器，传入目标函数
            result = wrapper.Run(manager, [new LangId(tempFuncName, position: decorator.Position)]);
        }
        else
        {
            // 无参数的装饰器：直接调用装饰器函数，传入目标函数
            var decoratorId = new LangId(decorator.Name, position: decorator.Position);
            var decoratorFunc = manager.GetValue(decoratorId);

            if (decoratorFunc is null)
            {
                throw new NameError(decorator.Position, decorator.Name);
            }

            if (decoratorFunc is not FuncLangValue)
            {
                throw new TypeError(decorator.Position, $"装饰器 '{decorator.Name}' 必须是一个函数");
            }

            var callExpr = new FunctionCallExpression(
                decoratorId,
                [new LangId(tempFuncName, position: decorator.Position)],
                decorator.Position
            );
            result = callExpr.Accept(RuntimeVisitors.CreateInterpreter(manager));
        }

        // 装饰器应该返回一个新的函数
        if (result is not FuncLangValue wrappedFunc)
        {
            throw new TypeError(decorator.Position, $"装饰器 '{decorator.Name}' 必须返回一个函数");
        }

        // 保留原函数的名称；延迟路径不保留返回类型注解，因为装饰器可能改变函数的返回类型
        if (targetFunc.Id is not null)
        {
            var decoratedId = preserveReturnTypeAnnotation
                ? targetFunc.Id
                : new LangId(targetFunc.Id.IdName, position: targetFunc.Id.Position);

            return new FuncLangValue(
                decoratedId,
                wrappedFunc.Ids ?? [],
                wrappedFunc.BlockStatement,
                wrappedFunc.GenericParameters,
                wrappedFunc.Position,
                isLambda: false
            )
            {
                CapturedScope = wrappedFunc.CapturedScope
            };
        }

        return wrappedFunc;
    }

    /// <summary>
    /// 把实参转换成原生方法形参类型；转换失败按语言层 CAST_ERROR 报错。
    /// </summary>
    /// <remarks>
    /// <see cref="Convert.ChangeType(object?, Type)"/> 对无法解析的字符串抛 <see cref="FormatException"/>，
    /// 原先会直接逃出模块桥接，只有 IL 顶层兜底才会补上错误码。这里在桥接边界统一翻译，
    /// 让解释器 / IL / 虚拟机拿到相同的错误码与消息体。
    /// </remarks>
    private static object ConvertArgument(object value, Type targetType, SourcePosition position)
    {
        if (value is DateTimeOffset && targetType == typeof(DateTime))
            throw new ArgumentError(position,
                "语言 DateTime 值带有偏移，不能隐式转换为无偏移的 CLR DateTime；请使用带偏移的 Time 适配入口或先在语言层转换为字符串");
        try
        {
            return Convert.ChangeType(value, targetType);
        }
        catch (FormatException ex)
        {
            // 只有实参转换失败才算 CAST_ERROR；原生方法内部的 FormatException
            // 仍由 HostExceptionBridge 按 ARGUMENT_ERROR 处理。
            throw new CastError(position, ex.Message);
        }
    }
}
