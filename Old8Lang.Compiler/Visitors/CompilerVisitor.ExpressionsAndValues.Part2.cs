using System.Collections;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    public object? VisitAnyLangValue(AnyLangValue node)
    {

        // IL 代码生成（IL 模式）
        var dictType = typeof(Dictionary<string, object>);
        var constructor = dictType.GetConstructor(Type.EmptyTypes)!;

        ilGenerator.Emit(OpCodes.Newobj, constructor);

        foreach (var (fieldName, fieldValue) in node.InstanceData)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldstr, fieldName);

            fieldValue.Accept(this);

            var valueType = fieldValue.Accept(new TypeInferenceVisitor(local));
            if (valueType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, valueType);
            }

            var addMethod = dictType.GetMethod("Add", [typeof(string), typeof(object)])!;
            ilGenerator.Emit(OpCodes.Callvirt, addMethod);
        }

        return null;
    
    }

    public object? VisitArrayLangValue(ArrayLangValue node)
    {
        if (node.Values.Any(element => element is SpreadElementExpression))
            return EmitSpreadCollection(node.Values, asArray: true);

        // 创建一个长度为 len 的对象数组
        var len = node.RunResult.Length;
        ilGenerator.Emit(OpCodes.Ldc_I4, len); // 加载数组长度
        ilGenerator.Emit(OpCodes.Newarr, typeof(object)); // 创建新数组

        for (var i = 0; i < len; i++)
        {
            ilGenerator.Emit(OpCodes.Dup); // 复制数组引用
            ilGenerator.Emit(OpCodes.Ldc_I4, i); // 加载索引

            Type t;
            if (len == node.Values.Count)
            {
                // 如果Values列表有元素，使用Values[i]
                node.Values[i].Accept(new CompilerVisitor(ilGenerator, local));
                t = node.Values[i].Accept(new TypeInferenceVisitor(local))!;
            }
            else
            {
                // 否则，使用RunResult[i]，但要确保它不为null
                var item = node.RunResult[i];
                if (item is null)
                {
                    // 如果item为null，加载一个null值
                    ilGenerator.Emit(OpCodes.Ldnull);
                    t = typeof(object);
                }
                else
                {
                    item.Accept(this);
                    t = item.Accept(new TypeInferenceVisitor(local))!;
                }
            }

            ilGenerator.Emit(OpCodes.Box, t); // 将值转换为object
            ilGenerator.Emit(OpCodes.Stelem_Ref); // 将值存入数组
        }

        return null;
    
    }

    /// <summary>
    /// 含展开元素的数组/列表字面量：先构建 List&lt;object&gt;，数组再转 object[]。
    /// </summary>
    private object? EmitSpreadCollection(IReadOnlyList<LangExpression> elements, bool asArray)
    {
        var listType = typeof(List<object>);
        var listConstructor = listType.GetConstructor(Type.EmptyTypes)!;
        var addMethod = listType.GetMethod("Add", [typeof(object)])!;
        var appendSpreadMethod = typeof(SpreadRuntime).GetMethod(
            nameof(SpreadRuntime.AppendObjectList),
            [typeof(List<object>), typeof(object)])!;

        ilGenerator.Emit(OpCodes.Newobj, listConstructor);
        var listLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, listLocal);

        foreach (var element in elements)
        {
            ilGenerator.Emit(OpCodes.Ldloc, listLocal);
            if (element is SpreadElementExpression spread)
            {
                spread.Expression.Accept(this);
                EmitBoxForObject(spread.Expression);
                ilGenerator.Emit(OpCodes.Call, appendSpreadMethod);
            }
            else
            {
                element.Accept(this);
                EmitBoxForObject(element);
                ilGenerator.Emit(OpCodes.Callvirt, addMethod);
            }
        }

        ilGenerator.Emit(OpCodes.Ldloc, listLocal);
        if (asArray)
            ilGenerator.Emit(OpCodes.Callvirt, listType.GetMethod("ToArray")!);
        return null;
    }

    /// <summary>表达式结果若为值类型，装箱成 object 以匹配 List&lt;object&gt;/展开辅助的形参。</summary>
    private void EmitBoxForObject(LangExpression expression)
    {
        var inferredType = expression.Accept(new TypeInferenceVisitor(local));
        if (inferredType is { IsValueType: true })
            ilGenerator.Emit(OpCodes.Box, inferredType);
    }

    public object? VisitSpreadElementExpression(SpreadElementExpression node) =>
        throw new InvalidOperationError(node, "展开元素 '...' 只能出现在数组或列表字面量中");

    public object? VisitAsyncGeneratorLangValue(AsyncGeneratorLangValue node)
    {

        // 异步生成器在 IL 模式下返回一个可以迭代的对象
        // 我们创建一个委托，当调用时会返回一个IAsyncEnumerable<object>
        
        // 1. 确定参数类型和返回类型
        var parameterTypes = node.AsyncFunc.Ids?.Select(item =>
        {
            var resolved = item.Accept(new TypeInferenceVisitor(local));
            return resolved is null ? typeof(object) : IlReturnTypeHelper.ResolveStorage(resolved, item.AssumptionType);
        }).ToArray() ?? Array.Empty<Type>();
        var returnType = typeof(IAsyncEnumerable<object>);

        // 2. 创建 DynamicMethod
        var dynamicMethod = new DynamicMethod(
            $"AsyncGenerator_{node.AsyncFunc.Id?.IdName ?? "Anonymous"}",
            returnType,
            parameterTypes!,
            true
        );

        // 3. 生成方法体
        var methodIl = dynamicMethod.GetILGenerator();

        // 创建新的LocalManager实例，专门用于生成器函数体的IL生成
        var funcLocal = new LocalManager()
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule
        };

        funcLocal.InheritLocalVarAnnotations(local);

        foreach (var (key, value) in local.DelegateVar)
        {
            funcLocal.DelegateVar[key] = value;
        }

        foreach (var (key, value) in local.ClassVar)
        {
            funcLocal.ClassVar[key] = value;
        }

        foreach (var (key, value) in local.GlobalStaticClasses)
        {
            funcLocal.GlobalStaticClasses[key] = value;
        }

        foreach (var (key, value) in local.FuncParameters)
        {
            funcLocal.FuncParameters[key] = value;
        }

        foreach (var (key, value) in local.GenericFunctions)
        {
            funcLocal.GenericFunctions[key] = value;
        }

        // 处理参数
        if (node.AsyncFunc.Ids != null)
        {
            for (var i = 0; i < node.AsyncFunc.Ids.Count; i++)
            {
                var id = node.AsyncFunc.Ids[i];
                var paramType = parameterTypes[i];
                var localVar = methodIl.DeclareLocal(paramType!);
                funcLocal.AddLocalVar(id.IdName, localVar);
                funcLocal.LocalVarTypes[id.IdName] = paramType!;

                methodIl.Emit(OpCodes.Ldarg, i);
                methodIl.Emit(OpCodes.Stloc, localVar);
            }
        }

        // 生成异步生成器的方法体
        node.GenerateGeneratorMethodBody(methodIl, funcLocal.EnsureDynamicModule());

        // 4. 创建委托并加载到栈上
        var delegateType = System.Linq.Expressions.Expression.GetDelegateType(
            parameterTypes!.Cast<Type>().Concat([returnType]).ToArray());

        ilGenerator.Emit(OpCodes.Ldnull); // target (null for static method)
        ilGenerator.Emit(OpCodes.Ldftn, dynamicMethod);
        ilGenerator.Emit(OpCodes.Newobj, delegateType.GetConstructors()[0]);

        return null;
    
    }

    public object? VisitAsyncStreamLangValue(AsyncStreamLangValue node)
    {

        // 异步流的 IL 代码生成（后续实现）
        ilGenerator.Emit(OpCodes.Ldnull);

        return null;
    
    }

    public object? VisitAsyncSequenceLangValue(AsyncSequenceLangValue node)
    {
        // 异步序列是运行时值：IL 侧由全局函数返回 NativeAsyncSequenceValue，不由 AST 直接生成
        ilGenerator.Emit(OpCodes.Ldnull);
        return null;
    }

    public object? VisitCancellationTokenLangValue(CancellationTokenLangValue node)
    {

        throw new NotImplementedError(
            node.Position,
            "IL 模式暂不支持 CancellationToken 类型"
        );

    
    }

    public object? VisitCancellationTokenSourceLangValue(CancellationTokenSourceLangValue node)
    {

        throw new NotImplementedError(
            node.Position,
            "IL 模式暂不支持 CancellationTokenSource 类型"
        );

    
    }

    public object? VisitDictionaryLangValue(DictionaryLangValue node)
    {

        var listConstructor = typeof(Dictionary<object, object>).GetConstructor(Type.EmptyTypes)!;
        ilGenerator.Emit(OpCodes.Newobj, listConstructor); // 创建 List<int> 实例

        var l = ilGenerator.DeclareLocal(typeof(Dictionary<object, object>));
        ilGenerator.Emit(OpCodes.Stloc, l);

        // 向 Dictionary<object, object> 中添加元素。
        // 用索引器赋值而不是 Add：字典字面量的重复键应「最后写入胜出」（与解释器 / VM 一致），
        // Add 会在重复键上抛 “An item with the same key has already been added”。
        var setItemMethod = typeof(Dictionary<object, object>).GetProperty("Item")!.GetSetMethod()!;
        foreach (var expr in node.Tuples)
        {
            ilGenerator.Emit(OpCodes.Ldloc, l);
            expr.Elements[0].Accept(new CompilerVisitor(ilGenerator, local));
            var keyType = expr.Elements[0].Accept(new TypeInferenceVisitor(local));
            // 只有值类型才需要装箱
            if (keyType!.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, keyType);
            }

            expr.Elements[1].Accept(new CompilerVisitor(ilGenerator, local));
            var valueType = expr.Elements[1].Accept(new TypeInferenceVisitor(local));
            // 只有值类型才需要装箱
            if (valueType!.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, valueType);
            }

            ilGenerator.Emit(OpCodes.Callvirt, setItemMethod); // 调用索引器 set_Item
        }

        ilGenerator.Emit(OpCodes.Ldloc, l);

        return null;
    
    }

    public object? VisitErrorLangValue(ErrorLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitGeneratorLangValue(GeneratorLangValue node)
    {

        // 生成器的IL代码生成（后续实现）

        return null;
    
    }




    /// <summary>按名字查找所有已注册重载的形参列表（用于命名实参的编译期校验）。</summary>
    private static List<List<LangId>> FindFunctionParameterCandidates(string name, LocalManager local)
    {
        var candidates = new List<List<LangId>>();
        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (key == name || key.StartsWith($"{name}$", StringComparison.Ordinal))
            {
                candidates.Add(parameters);
            }
        }

        return candidates;
    }

    /// <summary>
    /// 命名实参的编译期校验：与解释器（<c>FuncLangValue.ValidateNamedArguments</c> /
    /// <c>ReorderArgumentsWithNamedParameters</c>）保持相同的检查顺序与错误消息，
    /// 保证同一段源码在三种模式下报同样的 ARGUMENT_ERROR 文本。
    /// </summary>
    private static void ValidateNamedArguments(Instance node, List<LangId> parameters)
    {
        var functionName = node.Id.IdName;
        var namedArguments = node.NamedArgs!;

        // 1. 重复命名参数
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var namedArgument in namedArguments)
        {
            if (!seenNames.Add(namedArgument.Name))
            {
                throw new ArgumentError(node.Position,
                    $"命名参数 '{namedArgument.Name}' 重复指定");
            }
        }

        // 2. 命名参数指向 params 参数
        var paramsParameter = parameters.FirstOrDefault(parameter =>
            parameter.IsParams && namedArguments.Any(named => named.Name == parameter.IdName));
        if (paramsParameter is not null)
        {
            throw new ArgumentError(node.Position,
                $"不支持对 params 参数 '{paramsParameter.IdName}' 使用命名参数");
        }

        // 3. 位置参数过多
        if (node.Ids.Count > parameters.Count)
        {
            throw new ArgumentError(node.Position,
                $"函数 '{functionName}' 期望最多 {parameters.Count} 个参数，但位置参数提供了 {node.Ids.Count} 个");
        }

        // 4. 参数名不存在 / 与位置参数冲突
        foreach (var namedArgument in namedArguments)
        {
            var index = parameters.FindIndex(parameter => parameter.IdName == namedArgument.Name);
            if (index < 0)
            {
                throw new ArgumentError(node.Position,
                    $"函数 '{functionName}' 没有名为 '{namedArgument.Name}' 的参数");
            }

            if (index < node.Ids.Count)
            {
                throw new ArgumentError(node.Position,
                    $"参数 '{namedArgument.Name}' 已经通过位置参数提供，不能重复指定");
            }
        }

        // 5. 必需参数未提供（params 参数由解释器补空数组，不算必需）
        for (var index = node.Ids.Count; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            if (namedArguments.Any(named => named.Name == parameter.IdName))
            {
                continue;
            }

            if (parameter.DefaultValue is null && !parameter.IsParams)
            {
                throw new ArgumentError(node.Position,
                    $"函数 '{functionName}' 的必需参数 '{parameter.IdName}' (第{index + 1}个参数) 未提供值");
            }
        }
    }

    /// <summary>
    /// 已注册全局函数的命名实参：按参数名重排成位置参数后直接生成 IL。
    /// </summary>
    private static bool TryEmitNamedGlobalFunctionCall(
        Instance node,
        ILGenerator ilGenerator,
        LocalManager local,
        out Type? returnType)
    {
        returnType = null;
        GlobalFunctionInitializer.EnsureInitialized();
        var overloadGroup = GlobalFunctionRegistry.Instance.GetOverloadGroup(node.Id.IdName);
        if (overloadGroup is null || overloadGroup.Overloads.Count == 0)
        {
            return false;
        }

        // 多个重载时优先选择覆盖全部命名参数的重载，避免只看 Overloads[0] 漏匹配；
        // 若没有任何重载覆盖，仍交给 Overloads[0] 在重排时报参数名错误。
        var candidate = overloadGroup.Overloads.Count == 1
            ? overloadGroup.Overloads[0]
            : overloadGroup.Overloads.FirstOrDefault(overload =>
                  overload.ParameterNames is { Length: > 0 } &&
                  node.NamedArgs!.All(named =>
                      overload.ParameterNames.Contains(named.Name, StringComparer.Ordinal)))
              ?? overloadGroup.Overloads[0];
        var ordered = node.ReorderGlobalFunctionArguments(candidate, node.Ids, node.NamedArgs!, node.Position);
        var globalFunc = overloadGroup.Overloads.Count == 1
            ? candidate
            : GlobalFunctionRegistry.Instance.ResolveFunction(node.Id.IdName, ordered, local) ?? candidate;
        globalFunc.GenerateIl(ordered, ilGenerator, local, node.Position);
        returnType = globalFunc.GetReturnType(ordered, local);
        return true;
    }

    /// <summary>
    /// 把一次函数调用（位置 + 命名实参）重建为解释器 Instance 执行。
    /// </summary>
    private static void EmitInstanceCallViaInterpreter(Instance node, ILGenerator ilGenerator, LocalManager local)
    {
        ilGenerator.Emit(OpCodes.Ldstr, node.Id.IdName);

        ilGenerator.Emit(OpCodes.Ldc_I4, node.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < node.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = node.Ids[index];
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var namedArguments = node.NamedArgs ?? [];
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        for (var index = 0; index < namedArguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldstr, namedArguments[index].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, namedArguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < namedArguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = namedArguments[index].Value;
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(IlRuntimeFunctions).GetMethod(nameof(IlRuntimeFunctions.InvokeInstance))!);
    }

    /// <summary>
    /// 把 CLR 类型名转换成 Old8Lang 类型注解里使用的写法。
    /// </summary>
} 
