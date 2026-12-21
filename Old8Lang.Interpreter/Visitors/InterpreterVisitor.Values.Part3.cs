using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from InterpreterVisitor.Values.</summary>
public partial class InterpreterVisitor
{

    /// <summary>
    /// 访问 StringTemplateValue 节点
    /// </summary>
    public LangValueType VisitStringTemplateValue(StringTemplateValue node)
    {
        var parts = new List<string>(node.ExpressionList.Count);
        for (var i = 0; i < node.ExpressionList.Count; i++)
        {
            var value = node.ExpressionList[i].Accept(this);
            var spec = i < node.FormatSpecs.Count ? node.FormatSpecs[i] : null;
            if (spec is { HasFormatting: true })
            {
                parts.Add(Old8Lang.Runtime.CommonTextRuntime.FormatObject(
                    value, spec.Format, spec.Alignment, spec.Position));
            }
            else
            {
                parts.Add(value.ToDisplayString());
            }
        }

        var result = string.Concat(parts);
        return node.IsRaw ? StringLangValue.CreateRaw(result) : StringLangValue.Create(result);
    }

    /// <summary>
    /// 访问 ListComprehension 节点
    /// </summary>
    public LangValueType VisitListComprehension(ListComprehension node)
    {

        var resultList = new List<LangValueType>();

        // 执行最外层的可迭代对象
        var iterableValue = node.Iterable.Accept(this);

        // 获取可迭代对象的元素
        IEnumerable<LangValueType> items;

        if (iterableValue is ILangList list)
        {
            items = list.GetItems();
        }
        else if (iterableValue is ArrayLangValue array)
        {
            items = array.GetItems();
        }
        else if (iterableValue is ListLangValue listValue)
        {
            items = listValue.GetItems();
        }
        else if (iterableValue is RangeLangValue range)
        {
            // 处理范围类型，执行range表达式获取实际的数组
            var rangeResult = range.Accept(this);
            if (rangeResult is ArrayLangValue rangeArray)
            {
                items = rangeArray.GetItems();
            }
            else
            {
                throw new TypeError(
                    node.Iterable,
                    "范围表达式必须返回数组类型");
            }
        }
        else if (iterableValue is StringLangValue str)
        {
            // 处理字符串，生成字符列表
            items = str.Value
                .Select(c => new CharLangValue(c) as LangValueType);
        }
        else
        {
            throw new TypeError(
                node.Iterable,
                $"类型不匹配: 列表推导式的可迭代对象必须是数组、列表、范围或字符串，但得到 {iterableValue.GetType().Name}");
        }

        // 遍历可迭代对象的每个元素
        foreach (var item in items)
        {
            // 创建一个全新的变量管理器，复制当前的变量状态
            var newManager = manager.NewManger();

            // 设置当前变量的值
            newManager.Set(node.Variable, item);

            // 如果有嵌套的for循环，递归处理
            if (node.NestedLoops is { Count: > 0 })
            {
                // 处理嵌套的for循环，收集结果
                var nestedResults = node.ProcessNestedLoops(newManager, node.NestedLoops);
                resultList.AddRange(nestedResults);
            }
            else
            {
                // 没有嵌套循环，直接处理当前元素
                if (node.CheckCondition(newManager))
                {
                    // 条件满足，计算表达式值并添加到结果列表
                    var exprValue = node.Expression.Accept(this);
                    resultList.Add(exprValue);
                }
            }
        }

        // 返回生成的列表
        // 创建一个新的ListLangValue，使用对象列表构造函数
        return new ListLangValue(resultList.Select(v => v.GetValue()).ToList(), position: node.Position);
    
    
    }

    /// <summary>
    /// 访问 LazyComprehension 节点：创建惰性序列，外层来源立即求值一次。
    /// </summary>
    public LangValueType VisitLazyComprehension(LazyComprehension node)
    {
        var outerSource = node.Iterable.Accept(this);
        // 按绑定捕获定义帧：活帧内读取变量当前值（含同帧闭包写回），
        // 作用域出栈时冻结最终值，序列逃逸出函数后仍可消费
        var capture = LazyComprehensionCapture.Capture(manager);
        var loops = node.Flatten();
        var levels = new LazyComprehensionLevel[loops.Count];

        for (var i = 0; i < loops.Count; i++)
        {
            var index = i;
            var loop = loops[index];
            levels[index] = new LazyComprehensionLevel
            {
                SourceProvider = index == 0
                    ? null
                    : active => EvaluateLazyBound(capture.Resolve(), loop.Iterable, loops, active, index),
                Condition = loop.Condition is null
                    ? null
                    : active => EvaluateLazyCondition(capture.Resolve(), loop.Condition, loops, active, index + 1)
            };
        }

        var plan = new LazyComprehensionPlan
        {
            OuterSource = outerSource,
            Levels = levels,
            Projection = active => EvaluateLazyBound(capture.Resolve(), node.Expression, loops, active, loops.Count),
            SourceEnumerator = source => EnumerateLazyInterpreterSource(capture.Resolve(), source),
            Position = node.Position
        };

        return LazySequenceRuntime.CreateComprehension(plan);
    }

    /// <summary>
    /// 访问 LazySequenceLangValue 节点：运行时值直接返回自身。
    /// </summary>
    public LangValueType VisitLazySequenceLangValue(LazySequenceLangValue node) => node;

    private LangValueType EvaluateLazyBound(
        VariateManager scope,
        LangExpression expression,
        List<LazyComprehension> loops,
        LangValueType[] active,
        int bindCount)
    {
        var child = scope.NewManger();
        // 循环绑定写入独立子作用域：不向上查找、不覆盖外部同名变量
        child.AddChildren();
        for (var i = 0; i < bindCount; i++)
        {
            child.SetLocal(loops[i].Variable, active[i]);
        }

        return expression.Accept(RuntimeVisitors.CreateInterpreter(child));
    }

    private bool EvaluateLazyCondition(
        VariateManager scope,
        LangExpression condition,
        List<LazyComprehension> loops,
        LangValueType[] active,
        int bindCount)
    {
        var value = EvaluateLazyBound(scope, condition, loops, active, bindCount);
        if (value is BoolLangValue boolValue) return boolValue.Value;

        throw new TypeError(condition,
            $"类型不匹配: 期望布尔表达式，但得到 {value.GetType().Name}");
    }

    private IEnumerable<LangValueType>? EnumerateLazyInterpreterSource(VariateManager scope, LangValueType source)
    {
        if (source is GeneratorLangValue generator)
        {
            return LazySequenceRuntime.GuardSingleShot(
                generator,
                () => EnumerateGeneratorForLazySequence(generator),
                generator.Position);
        }

        if (source is RangeLangValue range)
        {
            var rangeResult = range.Accept(RuntimeVisitors.CreateInterpreter(scope.NewManger()));
            return rangeResult is ArrayLangValue rangeArray
                ? rangeArray.GetItems()
                : throw new TypeError(range, "范围表达式必须返回数组类型");
        }

        return null;
    }

    private IEnumerable<LangValueType> EnumerateGeneratorForLazySequence(GeneratorLangValue generator)
    {
        try
        {
            while (generator.State != GeneratorLangValue.GeneratorState.Completed)
            {
                var value = generator.Accept(this);
                if (generator.State == GeneratorLangValue.GeneratorState.Completed)
                {
                    yield break;
                }

                yield return value;
            }
        }
        finally
        {
            // 消费者提前 break/异常退出时由 foreach 释放本枚举器：
            // 中止上游生成器并执行其语言 finally（已完成时 Dispose 为空操作，不会重复执行）。
            generator.Dispose();
        }
    }

    /// <summary>
    /// 访问 NestedIndexAccess 节点
    /// </summary>
    public LangValueType VisitNestedIndexAccess(NestedIndexAccess node)
    {
        var baseValue = node.BaseExpression.Accept(this);
        if (node.IsSafe && baseValue is null or NullLangValue)
            return NullLangValue.Instance;

        return GetCollectionItem(baseValue, node.NestedIndex.Accept(this), node);
    }


    /// <summary>
    /// 访问 NestedSliceAccess 节点
    /// </summary>
    public LangValueType VisitNestedSliceAccess(NestedSliceAccess node)
    {

        // 首先运行基础表达式，获取结果
        var baseResult = node.BaseExpression.Accept(this);

        // 将切片参数转换为值
        var startValue = node.SliceStart.Accept(this);
        var endValue = node.SliceEnd?.Accept(new InterpreterVisitor(manager));
        var stepValue = node.SliceStep?.Accept(new InterpreterVisitor(manager));

        var start = startValue.GetValue<int>();
        var end = endValue?.GetValue<int>() ?? int.MaxValue;
        var step = stepValue?.GetValue<int>() ?? 1;

        // 根据基础结果的类型执行切片操作
        if (baseResult is ILangList list)
        {
            return list.Slice(start, end, step);
        }

        throw new InvalidOperationError(node, $"不支持的嵌套切片访问类型: {baseResult.GetType().Name}");
    
    
    }

    /// <summary>
    /// 访问 MethodOverloadList 节点
    /// </summary>
    public LangValueType VisitMethodOverloadList(MethodOverloadList node)
    {

        return node;
    
    
    }

    /// <summary>
    /// 访问 SuperProxy 节点
    /// </summary>
    public LangValueType VisitSuperProxy(SuperProxy node)
    {

        // 获取当前实例（node）
        var currentInstance = manager.GetCurrentInstance();

        if (currentInstance is null)
        {
            throw new InvalidOperationError(node.Position, "super只能在类实例方法中使用");
        }

        // 返回一个特殊的SuperProxy对象，用于延迟解析父类成员访问
        return new SuperProxy(currentInstance, manager, node.Position);
    
    
    }

    /// <summary>
    /// 访问 AnyLangValue 节点
    /// </summary>
    public LangValueType VisitAnyLangValue(AnyLangValue node)
    {
        // 迁移自 AnyLangValue.Run()
        // 值类型节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 ErrorLangValue 节点
    /// </summary>
    public LangValueType VisitErrorLangValue(ErrorLangValue node)
    {
        // 迁移自 ErrorLangValue.Run()
        // 错误值节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 LangListItem 节点
    /// </summary>
    public LangValueType VisitLangListItem(LangListItem node)
    {
        var collection = manager.GetValue(node.ListId);
        if (node.IsSafe && collection is null or NullLangValue)
            return NullLangValue.Instance;

        return GetCollectionItem(collection, node.Key.Accept(this), node);
    }

    private LangValueType GetCollectionItem(LangValueType? collection, LangValueType key, LangExpression node)
    {
        if (collection is AnyLangValue anyValue)
        {
            var methods = anyValue.Metadata.MethodTable.LookupMethod("_getitem");
            if (methods is { Count: > 0 })
            {
                return anyValue.Dot(new Instance(new LangId("_getitem"), [key], [], node.Position), manager);
            }

            // JSON 对象同时保留成员访问和字符串键访问；普通类继续要求 _getitem。
            if (anyValue.ClassId.IdName == "__JsonObject__")
            {
                if (key is not StringLangValue name)
                {
                    throw new TypeError(node, "string", key.GetType().Name);
                }
                return anyValue.InstanceData.TryGetValue(name.Value, out var value)
                    ? value
                    : throw new KeyError(node, name.Value);
            }
        }

        if (collection is DictionaryLangValue dictionary)
        {
            return dictionary.Get(key);
        }
        if (key is not IntLangValue index)
        {
            throw new TypeError(node, "IntValue", key.GetType().Name);
        }
        return collection switch
        {
            ListLangValue list => list.Get(index),
            ArrayLangValue array => array.Get(index),
            StringLangValue str => str.Get(index),
            TupleLangValue tuple => tuple.Get(index),
            null or NullLangValue => throw new NullReferenceError(node, $"索引访问的目标为 null（索引 {index.Value}）"),
            _ => throw new InvalidOperationError(node, $"不支持的集合类型: {collection.GetType().Name}")
        };
    }

    // ==================== 异步和生成器相关节点 ====================

    /// <summary>
    /// 访问 FuncLangValue 节点
    /// </summary>
    public LangValueType VisitFuncLangValue(FuncLangValue node)
    {

        // 如果这个函数没有方法引用（即是 Old8Lang 函数而非原生方法）
        if (node.Method is null && node.Ids is not null)
        {
            // 泛型函数返回后类型参数映射会被还原，闭包必须在此刻把映射固化进自身，
            // 否则调用时只能拿字面量 T 去比较（T176）。
            var (frozenId, frozenIds, frozenMapping) = FreezeGenericTypeArguments(node);
            frozenIds ??= node.Ids;

            // 对于生成器函数，我们需要特殊处理
            if (node.ContainsYieldStatement(node.BlockStatement))
            {
                // 检查是否有参数需要处理
                if (node.Ids.Count > 0)
                {
                    // 对于生成器函数，我们需要创建一个闭包，捕获当前作用域
                    var generatorClosure =
                        new FuncLangValue(frozenId, frozenIds, node.BlockStatement, node.GenericParameters, node.Position, node.IsLambda)
                        {
                            // 生成器需要独立的作用域副本，使用深拷贝
                            CapturedScope = manager.Clone(),
                            TypeArgumentMapping = frozenMapping,
                            Contract = node.Contract,
                            OwnerContract = node.OwnerContract,
                            ContractSyntax = node.ContractSyntax
                        };

                    return new GeneratorLangValue(generatorClosure, node.Position);
                }

                // 没有参数的生成器函数
                var noParamClosure = new FuncLangValue(frozenId, frozenIds, node.BlockStatement, node.GenericParameters, node.Position, node.IsLambda)
                {
                    // 生成器需要独立的作用域副本，使用深拷贝
                    CapturedScope = manager.Clone(),
                    TypeArgumentMapping = frozenMapping,
                    Contract = node.Contract,
                    OwnerContract = node.OwnerContract,
                    ContractSyntax = node.ContractSyntax
                };

                return new GeneratorLangValue(noParamClosure, node.Position);
            }

            // 外层管理器的作用域令牌必须与作用域一一对应，才能安全地判断帧是否存活；
            // 生成器 / 异步恢复出来的管理器可能不维护令牌，此时只用快照。
            var canUseHomeFrame = manager.ScopeTokens.Count == manager.Scopes.Count;

            var closureFunc = new FuncLangValue(frozenId, frozenIds, node.BlockStatement, node.GenericParameters, node.Position, node.IsLambda)
            {
                // 使用深拷贝创建独立的作用域副本
                // 这样即使外层函数返回，lambda 仍然可以访问捕获的变量
                CapturedScope = manager.Clone(),
                TypeArgumentMapping = frozenMapping,
                // 类静态方法即使被当作值注入裸名绑定，也保持声明类身份：
                // 方法体仍按声明类注入静态成员（批次 47）。
                StaticDeclaringClassName = node.StaticDeclaringClassName,
                // 同时记住外层管理器：外层帧还活着时直接在外层帧上执行，
                // 闭包内对局部变量的赋值才能写回外层（见 ClosureFrameStillAlive）
                CapturedHomeManager = canUseHomeFrame ? manager : null,
                CapturedHomeTokens = canUseHomeFrame ? [.. manager.ScopeTokens] : null,
                CapturedHomeThreadId = Environment.CurrentManagedThreadId,
                // 局部帧：与同帧惰性推导式共享绑定字典；外层帧退出后闭包写回对序列可见
                CapturedFrame = canUseHomeFrame && manager.Scopes.Count > 1 ? manager.CaptureFrame() : null,
                Contract = node.Contract,
                OwnerContract = node.OwnerContract,
                ContractSyntax = node.ContractSyntax
            };

            return closureFunc;
        }

        // 原生方法或其他情况直接返回自身
        return node;
    
    
    }

    /// <summary>
    /// 把泛型函数体当前的类型参数映射固化进闭包：参数与返回类型注解中的 T 等类型参数
    /// 在闭包创建时就被替换为实际类型，并保留一份映射供闭包体内再创建 lambda 使用。
    /// </summary>
    /// <remarks>
    /// 泛型函数执行结束会还原 <see cref="VariateManager.CurrentFunctionTypeArgumentMapping"/>，
    /// 若闭包只持有注解原文（如 <c>x:T</c>），返回后调用时就只能拿字面量 <c>T</c> 去比较类型（T176）。
    /// 映射只在闭包创建时可获得，因此在这里做一次替换，等价于 IL/VM 的编译期特化。
    /// </remarks>
    private (LangId? Id, List<LangId>? Ids, Dictionary<string, ITypeInfo>? Mapping) FreezeGenericTypeArguments(
        FuncLangValue node)
    {
        var mapping = manager.CurrentFunctionTypeArgumentMapping;
        if (node.IsGeneric || node.TypeArgumentMapping is not null || mapping is not { Count: > 0 })
        {
            return (node.Id, node.Ids, node.TypeArgumentMapping);
        }

        List<LangId>? ids = null;
        if (node.Ids is not null)
        {
            ids = new List<LangId>(node.Ids.Count);
            foreach (var param in node.Ids)
            {
                ids.Add(string.IsNullOrEmpty(param.AssumptionType)
                    ? param
                    : new LangId(param.IdName,
                        FuncLangValue.ReplaceGenericTypeParameters(param.AssumptionType, mapping),
                        param.DefaultValue, param.IsParams, param.Position));
            }
        }

        var id = node.Id;
        if (id is not null && !string.IsNullOrEmpty(id.AssumptionType))
        {
            id = new LangId(id.IdName,
                FuncLangValue.ReplaceGenericTypeParameters(id.AssumptionType, mapping),
                id.DefaultValue, id.IsParams, id.Position);
        }

        return (id, ids, new Dictionary<string, ITypeInfo>(mapping));
    }
}
