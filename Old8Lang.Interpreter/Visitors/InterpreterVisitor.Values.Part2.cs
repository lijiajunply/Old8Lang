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
}
