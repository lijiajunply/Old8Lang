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

/// <summary>
/// InterpreterVisitor - Value 节点的 Visit 方法实现
/// </summary>
public partial class InterpreterVisitor
{
    /// <summary>
    /// 访问 IntLangValue 节点
    /// </summary>
    public LangValueType VisitIntLangValue(IntLangValue node)
    {
        // 值类型节点在解释器模式下直接返回自身
        return node;
    }

    /// <summary>
    /// 访问 DoubleLangValue 节点
    /// </summary>
    public LangValueType VisitDoubleLangValue(DoubleLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 StringLangValue 节点
    /// </summary>
    public LangValueType VisitStringLangValue(StringLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 BoolLangValue 节点
    /// </summary>
    public LangValueType VisitBoolLangValue(BoolLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 CharLangValue 节点
    /// </summary>
    public LangValueType VisitCharLangValue(CharLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 NullLangValue 节点
    /// </summary>
    public LangValueType VisitNullLangValue(NullLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 VoidLangValue 节点
    /// </summary>
    public LangValueType VisitVoidLangValue(VoidLangValue node)
    {
        return node;
    }

    /// <summary>
    /// 访问 ArrayLangValue 节点
    /// </summary>
    public LangValueType VisitArrayLangValue(ArrayLangValue node)
    {
        // 含展开元素时长度在运行期才确定，按展开后的元素重建数组。
        if (node.Values.Any(element => element is SpreadElementExpression))
        {
            var items = new List<LangValueType>();
            foreach (var element in node.Values)
            {
                if (element is SpreadElementExpression spread)
                    SpreadRuntime.AppendValueList(items, spread.Expression.Accept(this));
                else
                    items.Add(element.Accept(this));
            }

            return new ArrayLangValue(items, node.ElementType, node.Position);
        }

        // 完整迁移自 ArrayLangValue.Run()
        // 执行数组中的表达式并返回自身
        for (var i = 0; i < node.Values.Count; i++)
            node.RunResult[i] = node.Values[i].Accept(this);
        return node;
    }

    /// <summary>
    /// 访问 ListLangValue 节点
    /// </summary>
    public LangValueType VisitListLangValue(ListLangValue node)
    {
        // 含展开元素时按展开后的元素重建列表（左到右单次求值，浅拷贝）。
        if (node.Value.Any(expr => expr is SpreadElementExpression))
        {
            var items = new List<LangValueType>();
            foreach (var expr in node.Value)
            {
                if (expr is SpreadElementExpression spread)
                    SpreadRuntime.AppendValueList(items, spread.Expression.Accept(this));
                else
                    items.Add(expr.Accept(this));
            }

            return new ListLangValue(items, node.ElementType, node.Position);
        }

        // 完整迁移自 ListLangValue.Run()
        // 只有当Values为空且Value中有表达式时才需要执行，且没有被手动清空过
        if (node.Values.Count == 0 && node.Value.Count > 0 && !IsListCleared(node))
        {
            foreach (var expr in node.Value)
                node.Values.Add(expr.Accept(this));
        }

        return node;
    }

    /// <summary>
    /// 展开元素只能由数组/列表字面量消费，不应被单独求值。
    /// </summary>
    public LangValueType VisitSpreadElementExpression(SpreadElementExpression node) =>
        throw new InvalidOperationError(node, "展开元素 '...' 只能出现在数组或列表字面量中");

    /// <summary>
    /// 检查列表是否被清空（通过反射访问私有字段）
    /// </summary>
    private static bool IsListCleared(ListLangValue list)
    {
        var field = typeof(ListLangValue).GetField("HasBeenCleared",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return field is not null && (bool)field.GetValue(list)!;
    }

    /// <summary>
    /// 访问 DictionaryLangValue 节点
    /// </summary>
    /// <remarks>
    /// 字典字面量中的重复键按「最后写入胜出」处理，与 IL / VM 的 <c>dict[key] = value</c> 一致：
    /// 字典里只保留一个条目，取值为最后出现的那个。旧实现直接追加，
    /// 导致 Count 把重复键算两次，而按键取值命中的却是第一个值。
    /// 保留首次出现的位置，与 .NET Dictionary 设置已有键时保持插入顺序的行为一致。
    /// </remarks>
    public LangValueType VisitDictionaryLangValue(DictionaryLangValue node)
    {
        // 完整迁移自 DictionaryLangValue.Run()
        // 清空之前的值，避免重复添加
        var pending = node.Tuples.ToList();
        node.Tuples.Clear();
        node.Value.Clear();

        foreach (var tuple in pending)
        {
            tuple.Accept(this);
            var key = tuple.Get(0);
            var value = tuple.Get(1);

            var existing = node.Value.FindIndex(entry => entry.Key.Equal(key));
            if (existing >= 0)
            {
                node.Value[existing] = (key, value);
                node.Tuples[existing] = tuple;
                continue;
            }

            node.Value.Add((key, value));
            node.Tuples.Add(tuple);
        }

        return node;
    }

    /// <summary>
    /// 访问 TupleLangValue 节点
    /// </summary>
    public LangValueType VisitTupleLangValue(TupleLangValue node)
    {
        // 完整迁移自 TupleLangValue.Run()
        // 清空之前的值
        node.ItemValues.Clear();
        
        // 运行所有元素
        foreach (var element in node.Elements)
        {
            var result = element.Accept(this);
            node.ItemValues.Add(result);
        }

        return node;
    }

    /// <summary>
    /// 访问 RangeLangValue 节点
    /// </summary>
    public LangValueType VisitRangeLangValue(RangeLangValue node)
    {
        var start = (node.Start?.Accept(this) as ILiteralSyntax)?.LiteralValue;
        var end = (node.End?.Accept(this) as ILiteralSyntax)?.LiteralValue;
        var step = node.Step is null ? 1 : (node.Step.Accept(this) as IntLangValue)?.Value;
        var range = RangeLangValue.CreateRange(start, end, step, node.IncludeStart, node.IncludeEnd, node.Position);

        return range is char[] characters
            ? new ArrayLangValue(characters.Select(value => (LangValueType)new CharLangValue(value)).ToList())
            : new ArrayLangValue(((int[])range).Select(value => (LangValueType)new IntLangValue(value)).ToList());
    }

    /// <summary>
    /// 访问 SliceLangValue 节点
    /// </summary>
    public LangValueType VisitSliceLangValue(SliceLangValue node)
    {
        // 完整迁移自 SliceLangValue.Run()
        // 切片表达式
        var value = node.Id.Accept(this);
        var start1 = node.Start?.Accept(this);
        var end1 = node.End?.Accept(this);
        var step1 = node.Step?.Accept(this);

        if (value is not ILangList list)
            throw new InvalidOperationError(node, $"类型 '{value.GetType().Name}' 不支持切片操作");

        var length = list.GetLength();
        var stepValue = step1?.GetValue<int>() ?? 1;

        // 如果步长为0，抛出错误
        if (stepValue == 0)
            throw new InvalidOperationError(node, "切片步长不能为0");

        // 处理负数步长
        int startValue, endValue;
        if (stepValue > 0)
        {
            // 正向切片
            startValue = start1?.GetValue<int>() ?? 0;
            endValue = end1?.GetValue<int>() ?? length;
        }
        else
        {
            // 反向切片
            startValue = start1?.GetValue<int>() ?? length - 1;
            endValue = end1?.GetValue<int>() ?? -1;
        }

        return list.Slice(startValue, endValue, stepValue);
    }

    /// <summary>
    /// 访问 Instance 节点
    /// </summary>
    private List<LangExpression> ExpandSpreadArguments(List<LangExpression> arguments)
    {
        if (!CallSpreadRuntime.HasSpread(arguments)) return arguments;
        var expanded = new List<LangExpression>();
        foreach (var argument in arguments)
        {
            if (argument is SpreadElementExpression spread)
            {
                var value = spread.Expression.Accept(this);
                expanded.AddRange(CallSpreadRuntime.ExtractValues(value, spread.Position));
            }
            else
            {
                expanded.Add(argument.Accept(this));
            }
        }
        return expanded;
    }

    public LangValueType VisitInstance(Instance node)
    {
        if (CallSpreadRuntime.HasSpread(node.Ids))
        {
            var expanded = ExpandSpreadArguments(node.Ids);
            var copy = new Instance(node.Id, expanded, node.NamedArgs, node.Position)
            {
                Initializers = node.Initializers
            };
            return VisitInstance(copy);
        }
        // 未解析的标识符回退到内置错误构造；已解析的变量/函数/类保持原优先级，
        // 已解析但实参错误不会再次回退到这里。
        if (LangErrorTypes.IsConstructible(node.Id.IdName) && IsUnresolvedName(node.Id.IdName))
            return ConstructBuiltinError(node.Id.IdName, node.Ids, node.NamedArgs, node.Position);

        // 类方法体内的裸调用按隐式 this 解析，且优先于同名全局函数（与 IL/VM 一致，
        // Todo 1598）。此前依赖 ImportInfos 的登记顺序，同名顶层函数先声明时会抢先命中。
        // 方法体内的局部绑定优先，同名顶层函数不抢占实例方法（与 IL/VM 的
        // 「局部绑定 → 实例方法 → 全局函数」一致）。顶层函数与局部 lambda 都以
        // FuncLangValue 存在作用域里，靠「是否登记在全局导入表」区分。
        var locallyShadowed = false;
        if (manager.IsDefined(node.Id.IdName))
        {
            try
            {
                var shadowValue = manager.GetValue(new LangId(node.Id.IdName));
                locallyShadowed = shadowValue switch
                {
                    // 匿名 lambda 或捕获了外层环境的闭包属于局部绑定；
                    // 顶层具名函数不是局部绑定，让同名实例方法优先
                    FuncLangValue shadowFunc => shadowFunc.IsLambdaExpression ||
                                                shadowFunc.CapturedScope is not null,
                    null => false,
                    _ => true
                };
            }
            catch (Old8Exception)
            {
                // 已删除的绑定仍遮蔽同名方法
                locallyShadowed = true;
            }
        }

        if (node.NamedArgs.Count == 0 &&
            !locallyShadowed &&
            manager.IsDefined("this") &&
            manager.GetValue(new LangId("this")) is AnyLangValue implicitThis &&
            implicitThis.Metadata.MethodTable.LookupMethod(node.Id.IdName) is { } implicitMethods &&
            implicitMethods.FirstOrDefault(method =>
                !method.IsStatic && method.ParameterCount == node.Ids.Count) is { } implicitMethod)
        {
            // 在调用方执行作用域内直接运行方法体（与「方法实现登记为局部绑定」的旧路径一致）。
            // 不能走 ExecuteMethod：它会另建执行作用域，返回后同步字段时被调用方的旧局部值覆盖，
            // 造成 mixin/字段直写类方法里裸调用后字段回退。
            var implementation = implicitMethod.Implementation;
            if (implementation is { IsGeneric: true, TypeArgumentMapping: null })
            {
                if (manager.Interpreter is null)
                {
                    throw new InvalidOperationError(node, "无法执行泛型类型推断：解释器未初始化");
                }

                var typeAnnotationManager = manager.Interpreter.TypeAnnotationManager;
                var inference = new GenericTypeInference(typeAnnotationManager);
                var inferredTypes = inference.InferFunctionTypeArguments(implementation, node.Ids, manager, node.Position);
                if (inferredTypes is null)
                {
                    throw new InvalidOperationError(node,
                        $"无法推断泛型函数 '{implementation.Id?.IdName}' 的类型参数，请使用显式类型参数调用：{implementation.Id?.IdName}<类型>(...)");
                }

                var instantiatedFunc = implementation.InstantiateGeneric(inferredTypes, typeAnnotationManager, manager);
                return instantiatedFunc.Run(manager, node.Ids, node.NamedArgs, node.Position);
            }

            return implementation.Run(manager, node.Ids, node.NamedArgs, node.Position);
        }

        // 首先尝试通过全局函数注册器执行
        if (node.TryExecuteGlobalFunction(manager, out var globalFuncResult))
        {
            return globalFuncResult!;
        }

        LangValueType result;

        // 计算总参数数量（位置参数 + 命名参数）
        var totalArgCount = node.Ids.Count + (node.NamedArgs?.Count ?? 0);

        // 获取所有可能的匹配函数（函数名和参数数量匹配）
        var matchingFunctions = manager.ImportInfos
            .Where(x => (x is FuncLangValue func && func.Id?.IdName == node.Id.IdName && func.Ids?.Count == totalArgCount)
                        || (x is AsyncFuncLangValue asyncFunc && asyncFunc.Id?.IdName == node.Id.IdName &&
                            asyncFunc.Ids?.Count == totalArgCount))
            .ToList();

        if (matchingFunctions.Count > 0)
        {
            // 查找最匹配的函数
            object? bestMatch = null;

            // 如果有多个重载，选择第一个（参数数量已经匹配）
            // 命名参数的类型检查将在FuncLangValue.Run中进行
            if (matchingFunctions.Count == 1)
            {
                bestMatch = matchingFunctions[0];
            }
            else if (matchingFunctions.Count > 1 && node.Ids.Count > 0)
            {
                // 有多个重载且有位置参数时，进行类型匹配
                // 计算位置参数的实际值和类型
                var paramValues = node.Ids.Select(t => t.Accept(this)).ToList();

                foreach (var func in matchingFunctions)
                {
                    if (func is FuncLangValue { Ids: not null } funcValue)
                    {
                        bool isMatch = true;
                        bool isExactMatch = true;

                        // 只检查位置参数的类型是否匹配
                        for (int i = 0; i < node.Ids.Count && i < funcValue.Ids.Count; i++)
                        {
                            var paramType = funcValue.Ids[i].AssumptionType;
                            var argValue = paramValues[i];

                            // 如果参数没有类型注解，视为匹配
                            if (string.IsNullOrEmpty(paramType))
                            {
                                isExactMatch = false;
                                continue;
                            }

                            // 检查参数类型是否匹配
                            string argTypeName = argValue.GetType().Name;
                            if (argTypeName.StartsWith(paramType, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            // 类型不匹配
                            isMatch = false;
                            break;
                        }

                        if (isMatch)
                        {
                            if (isExactMatch)
                            {
                                // 找到精确匹配，直接使用
                                bestMatch = funcValue;
                                break;
                            }
                            else if (bestMatch is null)
                            {
                                // 记录第一个匹配的函数
                                bestMatch = funcValue;
                            }
                        }
                    }
                    else if (func is AsyncFuncLangValue asyncFuncValue)
                    {
                        // 异步函数暂时只检查数量
                        bestMatch = asyncFuncValue;
                        break;
                    }
                }

                // 如果没有找到匹配的，使用第一个
                if (bestMatch is null && matchingFunctions.Count > 0)
                {
                    bestMatch = matchingFunctions[0];
                }
            }
            else
            {
                // 只有命名参数或者只有一个匹配的函数，直接使用第一个
                bestMatch = matchingFunctions[0];
            }

            // 如果找到匹配的函数，调用它
            if (bestMatch is not null)
            {
                if (bestMatch is AsyncFuncLangValue asyncFunc)
                {
                    // 已捕获闭包的异步函数值（如异步 Lambda / 装饰器返回闭包）保留其原始 CapturedScope
                    var closedFunc = asyncFunc.CapturedScope is not null && !asyncFunc.IsAsyncGenerator
                        ? asyncFunc
                        : asyncFunc.Accept(this);

                    // 如果是异步生成器，需要设置参数
                    if (closedFunc is AsyncGeneratorLangValue asyncGen)
                    {
                        // 计算参数值
                        var paramValuesCopy = node.Ids.Select(t => t.Accept(this)).ToList();

                        // 处理默认参数，补全缺失的参数值
                        if (asyncFunc.Ids is { Count: > 0 })
                        {
                            for (var i = paramValuesCopy.Count; i < asyncFunc.Ids.Count; i++)
                            {
                                var id = asyncFunc.Ids[i];
                                if (id.DefaultValue is not null)
                                {
                                    var defaultValue = id.DefaultValue.Accept(this);
                                    paramValuesCopy.Add(defaultValue);
                                }
                            }
                        }

                        // 将参数值设置到异步生成器
                        if (asyncFunc.Ids is { Count: > 0 })
                        {
                            for (var i = 0; i < asyncFunc.Ids.Count; i++)
                            {
                                var paramId = asyncFunc.Ids[i];
                                var paramValue = paramValuesCopy[i];
                                asyncGen.SetParameter(paramId.IdName, paramValue);
                            }
                        }

                        result = asyncGen;
                    }
                    else if (closedFunc is AsyncFuncLangValue closedAsyncFunc)
                    {
                        // 如果是异步函数，调用 RunAsync()
                        result = ShouldTraceUserCalls()
                            ? InvokeUserFunction(node.Id.IdName, node.Position,
                                () => closedAsyncFunc.RunAsync(manager, node.Ids))
                            : closedAsyncFunc.RunAsync(manager, node.Ids);
                    }
                    else
                    {
                        // 不应该到达这里
                        result = closedFunc;
                    }
                }
                else if (bestMatch is FuncLangValue funcValue)
                {
                    // 如果是泛型函数且未实例化，尝试自动推断类型参数
                    if (funcValue is { IsGeneric: true, TypeArgumentMapping: null })
                    {
                        if (manager.Interpreter is null)
                        {
                            throw new InvalidOperationError(node, "无法执行泛型类型推断：解释器未初始化");
                        }

                        var typeAnnotationManager = manager.Interpreter.TypeAnnotationManager;
                        var inference = new GenericTypeInference(typeAnnotationManager);
                        var inferredTypes = inference.InferFunctionTypeArguments(funcValue, node.Ids, manager, node.Position);

                        if (inferredTypes is not null)
                        {
                            // 使用推断出的类型实例化泛型函数
                            var instantiatedFunc = funcValue.InstantiateGeneric(inferredTypes, typeAnnotationManager, manager);
                            result = ShouldTraceUserCalls()
                                ? InvokeUserFunction(node.Id.IdName, node.Position,
                                    () => instantiatedFunc.Run(manager, node.Ids, node.NamedArgs, node.Position))
                                : instantiatedFunc.Run(manager, node.Ids, node.NamedArgs, node.Position);
                        }
                        else
                        {
                            // 无法推断类型，抛出错误
                            throw new InvalidOperationError(node,
                                $"无法推断泛型函数 '{funcValue.Id?.IdName}' 的类型参数，请使用显式类型参数调用：{funcValue.Id?.IdName}<类型>(...)");
                        }
                    }
                    else
                    {
                        // 找到匹配的重载函数，直接调用
                        result = ShouldTraceUserCalls()
                            ? InvokeUserFunction(node.Id.IdName, node.Position,
                                () => funcValue.Run(manager, node.Ids, node.NamedArgs, node.Position))
                            : funcValue.Run(manager, node.Ids, node.NamedArgs, node.Position);
                    }
                }
                else
                {
                    // 其他类型的 ImportInfo，使用单参数 Run
                    result = ((ImportInfo)bestMatch).Accept(new InterpreterVisitor(manager));
                }
            }
            else
            {
                // 没有找到匹配的函数，使用原来的方式查找
                var idResult = node.Id.Accept(this);
                if (idResult is Expression.ModuleObjects.LazySymbolProxy lazyProxy)
                {
                    idResult = lazyProxy.ResolveSymbol();
                }
                result = idResult;

                // 后续处理...
                if (idResult is TypeTemplate typeTemplate)
                {
                    // 创建类的实例（使用 V2 架构）
                    var instance = typeTemplate.CreateInstanceWithInference(node.Ids, manager);

                    // 初始化实例，设置Interpreter
                    instance.Init(manager.Interpreter);
                    AttachBusinessErrorState(instance, typeTemplate);

                    // 调用 init 构造函数
                    instance.CallInit(node.Ids, node.NamedArgs, manager);

                    result = instance;
                }
                // 如果idResult是FuncLangValue，则调用它
                else if (idResult is FuncLangValue funcValue)
                {
                    // 如果是泛型函数且未实例化，尝试自动推断类型参数
                    if (funcValue is { IsGeneric: true, TypeArgumentMapping: null })
                    {
                        if (manager.Interpreter is null)
                        {
                            throw new InvalidOperationError(node, "无法执行泛型类型推断：解释器未初始化");
                        }

                        var typeAnnotationManager = manager.Interpreter.TypeAnnotationManager;
                        var inference = new GenericTypeInference(typeAnnotationManager);
                        var inferredTypes = inference.InferFunctionTypeArguments(funcValue, node.Ids, manager, node.Position);

                        if (inferredTypes is not null)
                        {
                            // 使用推断出的类型实例化泛型函数
                            var instantiatedFunc = funcValue.InstantiateGeneric(inferredTypes, typeAnnotationManager, manager);
                            result = instantiatedFunc.Run(manager, node.Ids, node.NamedArgs, node.Position);
                        }
                        else
                        {
                            // 无法推断类型，抛出错误
                            throw new InvalidOperationError(node,
                                $"无法推断泛型函数 '{funcValue.Id?.IdName}' 的类型参数，请使用显式类型参数调用：{funcValue.Id?.IdName}<类型>(...)");
                        }
                    }
                    else
                    {
                        // 直接调用函数，参数表达式会在函数体内执行
                        result = funcValue.Run(manager, node.Ids, node.NamedArgs, node.Position);
                    }
                }
                // 如果idResult是AsyncFuncLangValue，则调用它
                else if (idResult is AsyncFuncLangValue asyncFuncValue)
                {
                    var closedAsyncFunc = asyncFuncValue.CapturedScope is not null && !asyncFuncValue.IsAsyncGenerator
                        ? asyncFuncValue
                        : (AsyncFuncLangValue)asyncFuncValue.Accept(this);
                    result = closedAsyncFunc.RunAsync(manager, node.Ids);
                }
                // 如果idResult是TaskStaticMethodWrapper，则调用它
                else if (idResult is TaskStaticMethodWrapper taskMethodWrapper)
                {
                    // 执行静态方法
                    var args = node.Ids.Select(id => id.Accept(this)).ToList();
                    result = taskMethodWrapper.Invoke(args, node.Position);
                }
                // 如果idResult是ThreadStaticMethodWrapper，则调用它
                else if (idResult is ThreadStaticMethodWrapper threadMethodWrapper)
                {
                    // 执行静态方法
                    var args = node.Ids.Select(id => id.Accept(this)).ToList();
                    result = threadMethodWrapper.Invoke(args, node.Position);
                }
                // 如果idResult是GeneratorLangValue，则作为可调用对象推进下一步
                else if (idResult is GeneratorLangValue generatorValue)
                {
                    result = generatorValue.Run(manager, node.Ids);
                }
                else if (idResult is not NativeAnyLangValue)
                {
                    throw new InvalidOperationError(node, $"对象 '{node.Id.IdName}' (类型: {idResult.TypeToString()}) 不可调用");
                }
            }
        }
        else
        {
            // 如果没有找到重载函数，使用原来的方式查找
            var idResult = node.Id.Accept(this);
            if (idResult is Expression.ModuleObjects.LazySymbolProxy lazyProxy)
            {
                idResult = lazyProxy.ResolveSymbol();
            }
            result = idResult;

            // 如果idResult是TypeTemplate，则创建其实例
            if (idResult is TypeTemplate typeTemplate)
            {
                // 创建类的实例（使用 V2 架构）
                var instance = typeTemplate.CreateInstanceWithInference(node.Ids, manager);

                // 初始化实例，设置Interpreter
                instance.Init(manager.Interpreter);
                AttachBusinessErrorState(instance, typeTemplate);

                // 调用 init 构造函数
                instance.CallInit(node.Ids, node.NamedArgs, manager);

                result = instance;
            }
            // 如果idResult是FuncLangValue，则调用它
            else if (idResult is FuncLangValue funcValue)
            {
                // 如果是泛型函数且未实例化,尝试自动推断类型参数
                if (funcValue is { IsGeneric: true, TypeArgumentMapping: null })
                {
                    if (manager.Interpreter is null)
                    {
                        throw new InvalidOperationError(node, "无法执行泛型类型推断：解释器未初始化");
                    }

                    var typeAnnotationManager = manager.Interpreter.TypeAnnotationManager;
                    var inference = new GenericTypeInference(typeAnnotationManager);
                    var inferredTypes = inference.InferFunctionTypeArguments(funcValue, node.Ids, manager, node.Position);

                    if (inferredTypes is not null)
                    {
                        // 使用推断出的类型实例化泛型函数
                        var instantiatedFunc = funcValue.InstantiateGeneric(inferredTypes, typeAnnotationManager, manager);
                        result = instantiatedFunc.Run(manager, node.Ids, node.NamedArgs, node.Position);
                    }
                    else
                    {
                        // 无法推断类型，抛出错误
                        throw new InvalidOperationError(node,
                            $"无法推断泛型函数 '{funcValue.Id?.IdName}' 的类型参数，请使用显式类型参数调用：{funcValue.Id?.IdName}<类型>(...)");
                    }
                }
                else
                {
                    // 直接调用函数，参数表达式会在函数体内执行
                    result = funcValue.Run(manager, node.Ids, node.NamedArgs, node.Position);
                }
            }
            // 如果idResult是NativeDelegateFuncLangValue，则调用它
            else if (idResult is NativeDelegateFuncLangValue nativeDelegate)
            {
                result = nativeDelegate.Run(manager, node.Ids);
            }
            // 如果idResult是AsyncFuncLangValue，则调用它
            else if (idResult is AsyncFuncLangValue asyncFuncValue)
            {
                var closedAsyncFunc = asyncFuncValue.CapturedScope is not null && !asyncFuncValue.IsAsyncGenerator
                    ? asyncFuncValue
                    : (AsyncFuncLangValue)asyncFuncValue.Accept(this);
                result = closedAsyncFunc.RunAsync(manager, node.Ids);
            }
            // 如果idResult是TaskStaticMethodWrapper，则调用它
            else if (idResult is TaskStaticMethodWrapper taskMethodWrapper)
            {
                // 执行静态方法
                var args = node.Ids.Select(id => id.Accept(this)).ToList();
                result = taskMethodWrapper.Invoke(args, node.Position);
            }
            // 如果idResult是ThreadStaticMethodWrapper，则调用它
            else if (idResult is ThreadStaticMethodWrapper threadMethodWrapper)
            {
                // 执行静态方法
                var args = node.Ids.Select(id => id.Accept(this)).ToList();
                result = threadMethodWrapper.Invoke(args, node.Position);
            }
            // 如果idResult是GeneratorLangValue，则作为可调用对象推进下一步
            else if (idResult is GeneratorLangValue generatorValue)
            {
                result = generatorValue.Run(manager, node.Ids);
            }
            else if (idResult is not NativeAnyLangValue)
            {
                throw new InvalidOperationError(node, $"对象 '{node.Id.IdName}' (类型: {idResult.TypeToString()}) 不可调用");
            }
        }

        // 注意：TypeTemplate.CreateInstanceV2 路径已经处理了构造函数调用
        // 移除了这里的重复 init 调用逻辑，避免构造函数被调用两次

        // 只有「尚未绑定实例的类型持有者」才需要在这里按实参构造。
        // 原生方法把 .NET 对象作为返回值包成 NativeAnyLangValue 时已带 InstanceObj，
        // 再构造一次会用返回对象的运行时类型（如 Microsoft.ML.Data.TextLoader+BoundLoader）
        // 去匹配构造函数，导致 ARGUMENT_ERROR。
        if (result is NativeAnyLangValue { InstanceObj: null } nativeAnyValue)
        {
            List<LangValueType> a = [];
            a.AddRange(node.Ids.Select(id => id.Accept(this)));
            nativeAnyValue.New([.. Apis.ListToObjects(a)]);
            result = nativeAnyValue;
        }

        return result;
    
    
    }

    /// <summary>
    /// 访问 TypeLangValue 节点
    /// </summary>
    /// <remarks>
    /// 只有 <c>new TypeLangValue(expression)</c> 这种「待求值类型表达式」才需要回算；
    /// 由 <c>GetType("X")</c> / <c>TypeOf(v)</c> / IL、VM 或反射直接构造的**值形态**
    /// TypeLangValue（只有 <c>Value</c>）本身已经是结果。IL 的模块/静态类桥接会把实参
    /// 先求值成运行期值再重建 Invocation 交给解释器执行，若这里仍按表达式回算，就会
    /// 把已求值的类型值再算一遍并报「类型表达式求值失败」（批次 43）。
    /// </remarks>
    public LangValueType VisitTypeLangValue(TypeLangValue node)
    {
        // 迁移自 TypeLangValue.Run()
        if (node._expression is null)
        {
            return node;
        }

        var result = node._expression.Accept(this);
        if (result is null) throw new InvalidOperationError(node, "类型表达式求值失败");
        node.Value = result.TypeToString();
        return node;
    }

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
                CapturedHomeTokens = canUseHomeFrame ? manager.ScopeTokens.ToArray() : null,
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

        // 获取基础类型或函数
        var baseValue = node.BaseExpression.Accept(this);

        // 显式泛型调用：标识符绑定只返回同名声明的首个函数（通常是先声明的非泛型重载），
        // 因此需要回到完整重载表，按泛型参数个数重新挑选泛型版本。
        if (node.BaseExpression is LangId genericBaseId
            && baseValue is FuncLangValue boundFunc
            && (!boundFunc.IsGeneric || boundFunc.GenericParameters!.Count != node.TypeArguments.Count)
            && ResolveExplicitGenericFunction(genericBaseId, node.TypeArguments.Count, node.CallArguments?.Count)
                is { } resolvedGenericFunc)
        {
            baseValue = resolvedGenericFunc;
        }

        return EvaluateGenericInstance(node, baseValue);
    }

    /// <summary>按已解析的泛型类型/函数基础值完成显式泛型实例化或调用。</summary>
    private LangValueType EvaluateGenericInstance(GenericInstanceExpression node, LangValueType baseValue)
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

            // 验证类型参数数量
            if (node.TypeArguments.Count != typeTemplate.GenericParameters.Count)
            {
                throw new InvalidOperationError(node,
                    $"类型参数数量不匹配：期望 {typeTemplate.GenericParameters.Count} 个，实际 {node.TypeArguments.Count} 个");
            }

            // 解析类型参数
            for (int i = 0; i < node.TypeArguments.Count; i++)
            {
                var paramName = typeTemplate.GenericParameters[i].Name;
                var typeArgName = node.TypeArguments[i];

                ITypeInfo? typeInfo;
                if (manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } currentMapping &&
                    currentMapping.TryGetValue(typeArgName, out var directMapped))
                {
                    typeInfo = directMapped;
                }
                else
                {
                    var resolvedArgName = manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } mapping
                        ? FuncLangValue.ReplaceGenericTypeParameters(typeArgName, mapping)
                        : typeArgName;
                    // 使用 ParseTypeAnnotation 来正确处理可空类型和其他复杂类型
                    var parsedType = typeAnnotationManager.ParseTypeAnnotation(resolvedArgName);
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

            // 验证类型参数数量
            if (node.TypeArguments.Count != funcValue.GenericParameters.Count)
            {
                throw new InvalidOperationError(node,
                    $"类型参数数量不匹配：期望 {funcValue.GenericParameters.Count} 个，实际 {node.TypeArguments.Count} 个");
            }

            // 解析类型参数
            for (int i = 0; i < node.TypeArguments.Count; i++)
            {
                var paramName = funcValue.GenericParameters[i].Name;
                var typeArgName = node.TypeArguments[i];

                ITypeInfo? typeInfo;
                if (manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } currentMapping &&
                    currentMapping.TryGetValue(typeArgName, out var directMapped))
                {
                    typeInfo = directMapped;
                }
                else
                {
                    var resolvedArgName = manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } mapping
                        ? FuncLangValue.ReplaceGenericTypeParameters(typeArgName, mapping)
                        : typeArgName;
                    // 使用 ParseTypeAnnotation 来正确处理可空类型和其他复杂类型
                    var parsedType = typeAnnotationManager.ParseTypeAnnotation(resolvedArgName);
                    typeInfo = node.ConvertParsedTypeToTypeInfo(parsedType, typeAnnotationManager, manager);
                }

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

    /// <summary>
    /// 访问 TestRunnerStaticMethodWrapper 节点
    /// </summary>
    public LangValueType VisitTestRunnerStaticMethodWrapper(TestRunnerStaticMethodWrapper node)
    {
        return node;
    }

    public LangValueType VisitAsyncFuncLangValue(AsyncFuncLangValue node)
    {
        // 迁移自 AsyncFuncLangValue.Run()
        if (node.IsAsyncGenerator)
        {
            var generatorClosure = new AsyncFuncLangValue(node.Id, node.Ids, node.BlockStatement, node.Position)
            {
                CapturedScope = manager.Clone()
            };

            return new AsyncGeneratorLangValue(generatorClosure, node.Position);
        }

        var closureFunc = new AsyncFuncLangValue(node.Id, node.Ids, node.BlockStatement, node.Position)
        {
            CapturedScope = manager.Clone()
        };
        return closureFunc;
    }

    /// <summary>
    /// 访问 NativeAnyLangValue 节点（无需 DLL 时返回自身，否则加载类型信息）
    /// </summary>
    public LangValueType VisitNativeAnyLangValue(NativeAnyLangValue node)
    {
        if (node.InstanceObj is not null && node.ClassType is not null)
        {
            manager.Clone();
            return node;
        }

        if (node._path is null || node._dllName is null)
        {
            throw new InvalidOperationError(node, "无法加载类型：缺少 DLL 路径或名称");
        }

        var assembly = Old8Lang.Execution.NativeAssemblyLoader.Load(node._path);
        node.ClassType = assembly.GetType(node.ClassName);
        if (node.ClassType is null && node._dllName is not null)
        {
            node.ClassType = assembly.GetType($"{node._dllName}.{node.ClassName}");
        }

        if (node.ClassType is null)
        {
            throw new InvalidOperationError(node, $"无法加载类型：在程序集中找不到类型 '{node.ClassName}' 或 '{node._dllName}.{node.ClassName}'");
        }

        var constructors = node.ClassType.GetConstructors();
        if (constructors is { Length: > 0 })
            node.Constructor = constructors[0];
        manager.Clone();
        return node;
    }

    public LangValueType VisitVMThreadLangValue(VMThreadLangValue node)
    {
        // VMThreadLangValue 是 VM 线程句柄，解释模式下按值返回自身
        return node;
    }
}


public partial class InterpreterVisitor
{
    private static void AttachBusinessErrorState(AnyLangValue instance, TypeTemplate template)
    {
        if (BusinessErrorRuntime.TryGetInfo(template, out var info))
            BusinessErrorRuntime.Attach(instance, info);
    }
}
