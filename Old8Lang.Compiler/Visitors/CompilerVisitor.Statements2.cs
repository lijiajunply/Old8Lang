using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using System.Reflection.Emit;
using Old8Lang.Compiler.Helpers;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// CompilerVisitor - 额外的 Statement 节点实现
/// </summary>
public partial class CompilerVisitor
{
    /// <summary>
    /// 访问 AsyncForInStatement 节点（编译器）
    /// </summary>
    public object? VisitAsyncForInStatement(AsyncForInStatement node)
    {
        // 求值可迭代对象，通过 IlAsyncLoopEnumerator 统一适配 IAsyncEnumerable<T> 与 IEnumerable
        node.Expression.Accept(this);
        var sourceType = node.Expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (sourceType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, sourceType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.Create))!);

        var asyncStateMachine = local.AsyncStateMachineGenerator;
        var loopStart = ilGenerator.DefineLabel();
        var loopEnd = ilGenerator.DefineLabel();
        var continueLabel = ilGenerator.DefineLabel();

        var oldBreakLabel = local.BreakLabel;
        var oldContinueLabel = local.ContinueLabel;
        local.BreakLabel = loopEnd;
        local.ContinueLabel = continueLabel;

        var currentLocal = ilGenerator.DeclareLocal(typeof(object));

        if (asyncStateMachine is not null)
        {
            var moveNextState = asyncStateMachine.GetAwaitNodeStateIndex(node);
            var enumVarName = $"<>async_enum_{moveNextState}";
            local.DefineVariable(ilGenerator, enumVarName, typeof(IlAsyncLoopEnumerator));
            local.StoreVariable(ilGenerator, enumVarName, node.Position);

            // 循环（含 MoveNext 挂起点）包进 try/finally：正常结束、break、return 与异常都由 finally 释放枚举器。
            // 挂起返回时状态字段非负，finally 守卫跳过释放，恢复后从区域派发继续循环。
            asyncStateMachine.MarkProtectedRegionPreEntry(ilGenerator, node);
            ilGenerator.BeginExceptionBlock();
            asyncStateMachine.EnterProtectedRegion(ilGenerator, node);

            ilGenerator.MarkLabel(loopStart);

            // task = enumerator.MoveNextTask()
            local.LoadVariable(ilGenerator, enumVarName, node.Position);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.MoveNextTask))!);

            // awaiter = task.GetAwaiter()
            var awaiterType = typeof(System.Runtime.CompilerServices.TaskAwaiter<bool>);
            var awaiterLocal = ilGenerator.DeclareLocal(awaiterType);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(Task<bool>).GetMethod("GetAwaiter")!);
            ilGenerator.Emit(OpCodes.Stloc, awaiterLocal);

            // if (!awaiter.IsCompleted) { yield; }
            var completedLabel = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Ldloca, awaiterLocal);
            ilGenerator.Emit(OpCodes.Call, awaiterType.GetProperty("IsCompleted")!.GetGetMethod()!);
            ilGenerator.Emit(OpCodes.Brtrue, completedLabel);

            asyncStateMachine.EmitAwaitYield(ilGenerator, moveNextState, awaiterLocal);
            asyncStateMachine.EmitAwaitResume(ilGenerator, moveNextState, awaiterLocal);

            ilGenerator.MarkLabel(completedLabel);
            ilGenerator.Emit(OpCodes.Ldloca, awaiterLocal);
            ilGenerator.Emit(OpCodes.Call, awaiterType.GetMethod("GetResult")!);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // current = enumerator.Current
            local.LoadVariable(ilGenerator, enumVarName, node.Position);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(IlAsyncLoopEnumerator).GetProperty(nameof(IlAsyncLoopEnumerator.Current))!.GetGetMethod()!);
            ilGenerator.Emit(OpCodes.Stloc, currentLocal);

            BindAsyncForInVariables(node, currentLocal);

            node.Body.Accept(this);

            ilGenerator.MarkLabel(continueLabel);
            ilGenerator.Emit(OpCodes.Br, loopStart);

            ilGenerator.MarkLabel(loopEnd);

            ilGenerator.BeginFinallyBlock();
            var suspendedDisposeSkipLabel = ilGenerator.DefineLabel();
            asyncStateMachine.EmitSuspendedFinallyGuard(ilGenerator, suspendedDisposeSkipLabel);
            local.LoadVariable(ilGenerator, enumVarName, node.Position);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.Dispose))!);
            ilGenerator.MarkLabel(suspendedDisposeSkipLabel);
            ilGenerator.EndExceptionBlock();
        }
        else
        {
            var enumLocal = ilGenerator.DeclareLocal(typeof(IlAsyncLoopEnumerator));
            ilGenerator.Emit(OpCodes.Stloc, enumLocal);

            // 函数体的 return 平时直接 ret；包 try/finally 后必须经 leave 才能触发 finally。
            // 顶层/异步回退编译已自带 ReturnLabel，直接复用；普通函数在此临时建立返回标签。
            var previousReturnLabel = local.ReturnLabel;
            Label? tempReturnLabel = null;
            Label? afterReturnLabel = null;
            if (previousReturnLabel is null && ContainsReturnStatement(node.Body))
            {
                tempReturnLabel = ilGenerator.DefineLabel();
                afterReturnLabel = ilGenerator.DefineLabel();
                local.ReturnLabel = tempReturnLabel.Value;
            }

            ilGenerator.BeginExceptionBlock();

            ilGenerator.MarkLabel(loopStart);

            ilGenerator.Emit(OpCodes.Ldloc, enumLocal);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.MoveNextBlocking))!);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            ilGenerator.Emit(OpCodes.Ldloc, enumLocal);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(IlAsyncLoopEnumerator).GetProperty(nameof(IlAsyncLoopEnumerator.Current))!.GetGetMethod()!);
            ilGenerator.Emit(OpCodes.Stloc, currentLocal);

            BindAsyncForInVariables(node, currentLocal);

            node.Body.Accept(this);

            ilGenerator.MarkLabel(continueLabel);
            ilGenerator.Emit(OpCodes.Br, loopStart);

            ilGenerator.MarkLabel(loopEnd);

            ilGenerator.BeginFinallyBlock();
            ilGenerator.Emit(OpCodes.Ldloc, enumLocal);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.Dispose))!);
            ilGenerator.EndExceptionBlock();

            if (tempReturnLabel is not null)
            {
                ilGenerator.Emit(OpCodes.Br, afterReturnLabel!.Value);
                ilGenerator.MarkLabel(tempReturnLabel.Value);
                if (local.ReturnValueLocal is not null)
                {
                    ilGenerator.Emit(OpCodes.Ldloc, local.ReturnValueLocal);
                }
                ilGenerator.Emit(OpCodes.Ret);
                ilGenerator.MarkLabel(afterReturnLabel!.Value);
                local.ReturnLabel = previousReturnLabel;
            }
        }

        local.BreakLabel = oldBreakLabel;
        local.ContinueLabel = oldContinueLabel;
        return null;
    }

    private void BindAsyncForInVariables(AsyncForInStatement node, LocalBuilder currentLocal)
    {
        if (node.Ids.Count == 1)
        {
            var varName = node.Ids[0].IdName;
            ilGenerator.Emit(OpCodes.Ldloc, currentLocal);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.ExtractSingleOrSelf))!);
            StoreAsyncForInVariable(varName, node.Position);
            return;
        }

        var extractFixedMethod = typeof(IlAsyncLoopEnumerator).GetMethod(nameof(IlAsyncLoopEnumerator.ExtractTupleFixed))!;
        ilGenerator.Emit(OpCodes.Ldloc, currentLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Ids.Count);
        ilGenerator.Emit(OpCodes.Call, extractFixedMethod);
        var stagedLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Stloc, stagedLocal);

        for (var i = 0; i < node.Ids.Count; i++)
        {
            var varName = node.Ids[i].IdName;
            if (varName == "_")
            {
                continue;
            }

            ilGenerator.Emit(OpCodes.Ldloc, stagedLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            StoreAsyncForInVariable(varName, node.Position);
        }
    }

    private void StoreAsyncForInVariable(string varName, SourcePosition position)
    {
        if (local.AsyncStateMachineGenerator is not null)
        {
            local.DefineVariable(ilGenerator, varName, typeof(object));
            if (local.LocalVarTypes.TryGetValue(varName, out var fieldType) && fieldType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, fieldType);
            }

            local.StoreVariable(ilGenerator, varName, position);
        }
        else
        {
            var varLocal = ilGenerator.DeclareLocal(typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, varLocal);
            local.AddLocalVar(varName, varLocal);
            local.EmitMarkDeletionFlagValid(ilGenerator, varName);
        }
    }

    /// <summary>
    /// 访问 AsyncFuncInit 节点（编译器）
    /// </summary>
    public object? VisitAsyncFuncInit(AsyncFuncInit node)
    {

        // 获取方法的名称
        var methodName = node.GetAsyncFuncValue().Id!.IdName;

        // 使用参数的类型注解来确定参数类型；无注解参数优先消费 TypeInferenceEngine 推断结果
        var asyncIdsForTypes = node.GetAsyncFuncValue().Ids!;
        local.InferredFunctionParamTypes.TryGetValue(methodName, out var inferredAsyncParams);
        var parameterTypes = new Type?[asyncIdsForTypes.Count];
        for (int i = 0; i < asyncIdsForTypes.Count; i++)
        {
            var item = asyncIdsForTypes[i];
            if (string.IsNullOrEmpty(item.AssumptionType) &&
                item.DefaultValue is null &&
                inferredAsyncParams is not null &&
                i < inferredAsyncParams.Length &&
                inferredAsyncParams[i] is not null)
            {
                parameterTypes[i] = inferredAsyncParams[i];
            }
            else
            {
                var resolved = item.Accept(new TypeInferenceVisitor(local));
                // 可空值类型形参用 object 承载 null 与已装箱的值。
                parameterTypes[i] = resolved is null
                    ? typeof(object)
                    : IlReturnTypeHelper.ResolveStorage(resolved, item.AssumptionType);
            }
        }

        // 创建一个新的LocalManager实例，专门用于函数体的IL生成
        // 但需要保留DelegateVar、ClassVar等全局信息，以便函数内部可以调用其他函数；
        // Globals 也必须传下去，异步函数才能和同步函数一样读写顶层变量的运行期槽位。
        var funcLocal = new LocalManager()
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            IsPersistedAssemblyMode = local.IsPersistedAssemblyMode,
            PersistedTypeBuilder = local.PersistedTypeBuilder,
            PersistedGlobalFields = local.PersistedGlobalFields,
            PersistedStaticMethods = local.PersistedStaticMethods,
            GenericSpecializations = local.GenericSpecializations,
            GenericClassSpecializations = local.GenericClassSpecializations,
            GenericClassConstructors = local.GenericClassConstructors,
            GenericClassInitializers = local.GenericClassInitializers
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
        foreach (var (key, value) in local.GenericClasses)
        {
            funcLocal.GenericClasses[key] = value;
        }

        // 先处理参数，将它们添加到funcLocal中，这样GetItemType才能正确推断返回类型
        var asyncIds = node.GetAsyncFuncValue().Ids!;
        for (var i = 0; i < asyncIds.Count; i++)
        {
            var id = asyncIds[i];
            if (id.IdName == "_") continue; // `_` 形参是弃元，不建立绑定
            var paramType = parameterTypes[i];
            // 存储参数类型，用于后续推断返回类型
            funcLocal.LocalVarTypes[id.IdName] = paramType!;
            var annotation = id.AssumptionType;
            if (!string.IsNullOrWhiteSpace(annotation))
            {
                var resolvedAnnotation = local.CurrentGenericTypeResolver?.ResolveAnnotation(annotation) ?? annotation;
                funcLocal.LocalVarAnnotations[id.IdName] = resolvedAnnotation;
                funcLocal.LogicalVarTypes[id.IdName] =
                    ResolveAnnotationTypeInfo(resolvedAnnotation, local) ??
                    ClrTypeLowering.FromClrType(paramType);
            }
            else
            {
                funcLocal.LogicalVarTypes[id.IdName] = ClrTypeLowering.FromClrType(paramType);
            }
        }

        // 判断是否为异步生成器（函数体内含 yield）：返回 IAsyncEnumerable<object>，否则返回 Task<object>
        var asyncFuncValue = node.GetAsyncFuncValue();
        var isAsyncGenerator = ContainsYieldStatement(asyncFuncValue.BlockStatement);
        var returnType = isAsyncGenerator ? typeof(IAsyncEnumerable<object>) : typeof(Task<object>);

        // 带装饰器的异步函数：由解释器预执行完成装饰器包装，IL 侧生成转发委托调用 InvokeAsyncByName。
        if (asyncFuncValue.Decorators is { Count: > 0 })
        {
            var forwarder = new DynamicMethod(
                methodName,
                typeof(Task<object>),
                parameterTypes!,
                true);
            var forwarderIl = forwarder.GetILGenerator();
            forwarderIl.Emit(OpCodes.Ldstr, methodName);
            forwarderIl.Emit(OpCodes.Ldc_I4, parameterTypes!.Length);
            forwarderIl.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < parameterTypes.Length; index++)
            {
                forwarderIl.Emit(OpCodes.Dup);
                forwarderIl.Emit(OpCodes.Ldc_I4, index);
                forwarderIl.Emit(OpCodes.Ldarg, index);
                if (parameterTypes[index]!.IsValueType)
                {
                    forwarderIl.Emit(OpCodes.Box, parameterTypes[index]!);
                }
                forwarderIl.Emit(OpCodes.Stelem_Ref);
            }

            forwarderIl.Emit(OpCodes.Call,
                typeof(IlRuntimeFunctions).GetMethod(nameof(IlRuntimeFunctions.InvokeAsyncByName))!);
            forwarderIl.Emit(OpCodes.Ret);

            var fParamTypeNames = string.Join("_", parameterTypes.Select(t => t!.Name));
            var forwarderKey = $"{methodName}${fParamTypeNames}";
            RegisterFunctionBinding(local, forwarderKey, forwarder);
            if (Old8Lang.Compiler.Compiler.EnableAsyncStateMachineAwait)
            {
                if (local.CompilationSession is CompilationSession forwarderSession)
                {
                    forwarderSession.RegisterAsyncDelegate(forwarderKey, forwarder);
                }
                else
                {
                    CompiledDelegateRegistry.Register(forwarderKey, forwarder);
                }
            }
            if (asyncFuncValue.Ids is not null)
            {
                RegisterFunctionParameters(local, forwarderKey, asyncFuncValue.Ids);
            }

            RegisterCompiledFunctionReflection(forwarder, methodName, asyncFuncValue);

            return null;
        }

        // 定义新的方法（持久化模式下定义在 PersistedTypeBuilder 上作为 public static 方法）
        var paramTypeNames = string.Join("_", parameterTypes!.Select(t => t!.Name));
        var delegateKey = $"{methodName}${paramTypeNames}";
        System.Reflection.MethodInfo compiledAsyncMethod;
        ILGenerator methodIl;
        if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
        {
            var methodBuilder = local.PersistedTypeBuilder.DefineMethod(
                methodName,
                System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static,
                returnType,
                parameterTypes!);
            compiledAsyncMethod = methodBuilder;
            methodIl = methodBuilder.GetILGenerator();
            local.PersistedStaticMethods[delegateKey] = methodBuilder;
        }
        else
        {
            var dynamicMethod = new DynamicMethod(
                methodName,
                returnType,
                parameterTypes!,
                true
            );
            IlDebugMap.Current?.RegisterMethod(dynamicMethod);
            compiledAsyncMethod = dynamicMethod;
            methodIl = dynamicMethod.GetILGenerator();
        }

        RegisterCompiledFunctionReflection(compiledAsyncMethod, methodName, asyncFuncValue);

        // 清空funcLocal，重新添加参数（这次使用真正的LocalBuilder）
        funcLocal.LocalVar.Clear();

        // 处理参数
        for (var i = 0; i < asyncFuncValue.Ids!.Count; i++)
        {
            var id = asyncFuncValue.Ids[i];
            if (id.IdName == "_") continue; // `_` 形参是弃元，不建立局部变量
            // 使用实际的参数类型声明局部变量
            var paramType = parameterTypes[i];
            var localVar = methodIl.DeclareLocal(paramType!);
            funcLocal.AddLocalVar(id.IdName, localVar);
            // 加载参数并存储到局部变量
            methodIl.Emit(OpCodes.Ldarg, i);
            methodIl.Emit(OpCodes.Stloc, localVar);
        }

        // 生成异步方法体（普通异步函数 vs 异步生成器）
        if (isAsyncGenerator)
        {
            asyncFuncValue.GenerateAsyncGeneratorMethodBody(methodIl, funcLocal);
        }
        else
        {
            asyncFuncValue.GenerateMethodBody(methodIl, funcLocal);
        }

        // 将方法添加到本地变量管理器
        // 使用函数名+参数类型作为键，支持更准确的函数重载
        RegisterFunctionBinding(local, delegateKey, compiledAsyncMethod);

        funcLocal.DelegateVar.TryAdd(delegateKey, compiledAsyncMethod);
        if (!local.IsPersistedAssemblyMode &&
            compiledAsyncMethod is DynamicMethod dm &&
            Old8Lang.Compiler.Compiler.EnableAsyncStateMachineAwait)
        {
            if (local.CompilationSession is CompilationSession asyncSession)
            {
                asyncSession.RegisterAsyncDelegate(delegateKey, dm);
            }
            else
            {
                CompiledDelegateRegistry.Register(delegateKey, dm);
            }
        }

        // 同时存储函数的参数列表信息
        RegisterFunctionParameters(local, delegateKey, asyncIds);
        funcLocal.FuncParameters.TryAdd(delegateKey, asyncIds);

        return null;
    
    }

    /// <summary>
    /// 访问 SwitchStatement 节点（编译器）
    /// </summary>
    public object? VisitSwitchStatement(SwitchStatement node)
    {

        var labelEnd = ilGenerator.DefineLabel();
        var defaultLabel = node.DefaultBlockStatement is not null ? ilGenerator.DefineLabel() : labelEnd;

        // 保存switch表达式的值到局部变量
        node.SwitchExpression.Accept(this);
        var switchValueType = node.SwitchExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        var switchValueLocal = ilGenerator.DeclareLocal(switchValueType);
        ilGenerator.Emit(OpCodes.Stloc, switchValueLocal);

        // 为每个case创建标签
        var caseLabels = node.SwitchCaseList.Select(_ => ilGenerator.DefineLabel()).ToList();

        // 尝试使用 Switch 指令优化（针对整数）
        bool optimized = false;
        if (switchValueType == typeof(int))
        {
            optimized = node.TryGenerateIntSwitch(ilGenerator, switchValueLocal, defaultLabel, caseLabels);
        }

        if (!optimized)
        {
            // 生成case匹配逻辑（if-else链）
            for (int i = 0; i < node.SwitchCaseList.Count; i++)
            {
                var oldCase = node.SwitchCaseList[i];
                var caseLabel = caseLabels[i];

                // 检查是否是范围匹配
                if (oldCase.Expression is RangeLiteralExpression or RangeLangValue)
                {
                    // 范围匹配：检查 switchValue 是否在范围数组中
                    // 加载case值（数组）
                    oldCase.Expression.Accept(this);

                    // 加载switch值
                    ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);

                    // 装箱 switch 值（因为 Array.IndexOf 需要 object 参数）
                    if (switchValueType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, switchValueType);
                    }

                    // 调用 Array.IndexOf 方法
                    var indexOfMethod = typeof(Array).GetMethod("IndexOf", [typeof(Array), typeof(object)])!;
                    ilGenerator.Emit(OpCodes.Call, indexOfMethod);

                    // 检查返回值是否 >= 0（表示找到了）
                    // IndexOf >= 0 等价于 IndexOf > -1
                    ilGenerator.Emit(OpCodes.Ldc_I4_M1);
                    ilGenerator.Emit(OpCodes.Cgt);

                    // 如果找到，跳转到对应的case标签
                }
                else
                {
                    // 普通匹配
                    // 枚举在 IL 里按 int32 承载，case 里的枚举标签同样是 ldc.i4，
                    // 直接 ceq 即可匹配（与解释器/VM 一致）。
                    if (switchValueType == typeof(int) || switchValueType == typeof(bool) ||
                        switchValueType == typeof(char) || switchValueType == typeof(double) ||
                        switchValueType.IsEnum)
                    {
                        // 值类型：重新加载 switch 值后直接 Ceq
                        ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);
                        oldCase.Expression.Accept(this);
                        ilGenerator.Emit(OpCodes.Ceq);
                    }
                    else if (switchValueType == typeof(string))
                    {
                        // 字符串比较需要调用 string.Equals(string, string)
                        ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);
                        oldCase.Expression.Accept(this);
                        var equalsMethod = typeof(string).GetMethod("Equals", [typeof(string), typeof(string)])!;
                        ilGenerator.Emit(OpCodes.Call, equalsMethod);
                    }
                    else
                    {
                        // 其他类型（含静态类型 object，例如 for-in 循环变量）：
                        // 逐个操作数装箱后调用 object.Equals(object, object)。
                        // 之前按「实例方法 object.Equals(object)」调用，只压了实参、且
                        // 实参未装箱，生成无效 IL（for-in 里的 switch 整段无法验证）。
                        ilGenerator.Emit(OpCodes.Ldloc, switchValueLocal);
                        if (switchValueType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, switchValueType);
                        }

                        oldCase.Expression.Accept(this);
                        var caseType = oldCase.Expression.Accept(new TypeInferenceVisitor(local));
                        if (caseType is { IsValueType: true })
                        {
                            ilGenerator.Emit(OpCodes.Box, caseType);
                        }

                        var equalsMethod = typeof(object).GetMethod("Equals", [typeof(object), typeof(object)])!;
                        ilGenerator.Emit(OpCodes.Call, equalsMethod);
                    }

                    // 如果相等，跳转到对应的case标签
                }

                ilGenerator.Emit(OpCodes.Brtrue, caseLabel);
            }

            // 所有case都不匹配，跳转到default或结束
            ilGenerator.Emit(OpCodes.Br, defaultLabel);
        }

        // 生成各个case块
        for (var i = 0; i < node.SwitchCaseList.Count; i++)
        {
            var oldCase = node.SwitchCaseList[i];
            var caseLabel = caseLabels[i];

            // 标记case标签
            ilGenerator.MarkLabel(caseLabel);

            // 生成case块的IL代码
            oldCase.BlockStatement.Accept(this);

            // 检查case块是否以return语句结尾
            var lastStatement = oldCase.BlockStatement.Count > 0
                ? oldCase.BlockStatement[^1]
                : null;

            // 如果不是return语句，跳转到结束标签
            if (lastStatement is not ReturnStatement)
            {
                ilGenerator.Emit(OpCodes.Br, labelEnd);
            }
        }

        // 生成default块
        if (node.DefaultBlockStatement is not null)
        {
            ilGenerator.MarkLabel(defaultLabel);
            node.DefaultBlockStatement.Accept(this);
        }

        // 结束标签
        ilGenerator.MarkLabel(labelEnd);

        return null;
    
    }

    /// <summary>
    /// 解析 catch 子句应绑定的变量名：命名形式用自己的名字，裸 <c>catch { }</c> 或省略变量
    /// 绑定隐含名 <c>exception</c>；显式 <c>_</c> 是弃元，返回 null 表示不绑定。
    /// </summary>
    private static string? ResolveCatchVariableName(CatchClause clause)
    {
        if (clause.BindingKind == CatchBindingKind.Discard)
            return null;
        if (clause.BindingKind == CatchBindingKind.Named)
            return string.IsNullOrEmpty(clause.Variable?.IdName) ? "exception" : clause.Variable!.IdName;
        return "exception";
    }

    private static bool HasAnyCatchType(CatchClause clause) => clause.Types.Count > 0;

    private static int _asyncTryFieldCounter;

    /// <summary>
    /// 访问 TryStatement 节点（编译器）
    /// </summary>
    public object? VisitTryStatement(TryStatement node)
    {
        if (local.AsyncStateMachineGenerator is { } asyncSm &&
            (asyncSm.RequiresAsyncCatch(node) || asyncSm.RequiresAsyncFinally(node)))
        {
            EmitAsyncTryStatement(node, asyncSm);
            return null;
        }

        // 检查是否有finally块且try/catch中包含return
        // 注意：在异步状态机模式下，return 语句会编译为 Leave 指令，这是合法的，所以跳过检查
        if (node.FinallyBlock is not null && local.AsyncStateMachineGenerator == null && local.ReturnLabel == null)
        {
            if (ContainsReturnStatement(node.TryBlock))
            {
                throw new CompilerException("当有finally块时，try块中不能包含return语句", node.Position);
            }

            foreach (var clause in node.CatchClauses)
            {
                if (ContainsReturnStatement(clause.Body))
                {
                    throw new CompilerException("当有finally块时，catch块中不能包含return语句", node.Position);
                }
            }
        }

        // try/catch/else/finally 各分支对同一变量的赋值先汇合槽位，
        // 避免某个分支换掉槽位后其它分支写入的值丢失。
        ControlFlowTypeAnalyzer.PrecomputeBranchSlots(
            new[] { (OldStatement?)node.TryBlock }
                .Concat(node.CatchClauses.Select(c => (OldStatement?)c.Body))
                .Concat(node.ElseBlock is null ? [] : new[] { (OldStatement?)node.ElseBlock })
                .Append(node.FinallyBlock),
            local,
            ilGenerator);

        // 定义结束标签
        var endOfTryCatchLabel = ilGenerator.DefineLabel();

        // 语言 finally 处理器内的嵌套 try 构造：登记结束标签。处理器内的
        // return/break/continue 不能直接跨区域 br，先 leave 到这里，
        // 再由构造后的续传检查继续向 finally 末尾传递（T19）。
        var nestedInFinallyHandler = local.IsInFinallyBlock && local.FinallyCompletionStack.Count > 0;
        if (nestedInFinallyHandler)
        {
            local.FinallyExitLabels.Push(endOfTryCatchLabel);
        }

        var tryHandlerDepthLocal = ilGenerator.DeclareLocal(typeof(int));
        EmitSaveHandlerDepth(ilGenerator, tryHandlerDepthLocal);

        // else 只走 try 的正常落底路径：标志位只在 try 体末尾置位，
        // catch、return/break/continue、重抛都不会把控制流带到 else。
        var hasElse = node.ElseBlock is not null;
        LocalBuilder? normalCompletedLocal = null;
        if (hasElse)
        {
            normalCompletedLocal = ilGenerator.DeclareLocal(typeof(bool));
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Stloc, normalCompletedLocal);
            local.BeginTryElseCapture(node);
        }

        // 有 finally 时把 else 放在 try/catch 与 finally 之间：外层异常块承载 finally，
        // 内层循环块承载 catch，else 只在外层 try 的自然落底路径上执行。
        var wrapForElseBeforeFinally = hasElse && node.FinallyBlock is not null &&
                                       node.CatchClauses.Count > 0;

        // 父区域派发跳到 try 之前的落点，再顺序进入 try 首指令，
        // 避免外层派发直接分支进受保护区域（部分 JIT 会生成损坏的流图）。
        if (local.AsyncStateMachineGenerator is not null)
        {
            local.AsyncStateMachineGenerator.MarkProtectedRegionPreEntry(ilGenerator, node);
        }

        // 开始异常处理块
        ilGenerator.BeginExceptionBlock();
        if (wrapForElseBeforeFinally)
        {
            ilGenerator.BeginExceptionBlock();
        }

        // 异步状态机：try 区域的首指令处发射本区域的恢复派发链
        if (local.AsyncStateMachineGenerator is not null)
        {
            local.AsyncStateMachineGenerator.EnterProtectedRegion(ilGenerator, node);
        }

        // 生成try块的IL代码（记录受保护区域：内部 break/continue 必须用 leave）
        var wasInProtectedRegion = local.IsInProtectedRegion;
        local.IsInProtectedRegion = true;
        node.TryBlock.Accept(this);
        local.IsInProtectedRegion = wasInProtectedRegion;

        if (hasElse)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Stloc, normalCompletedLocal!);
            // catch / finally 里的分支变量不属于成功路径，捕获到此为止。
            local.EndTryElseCapture(node);
        }

        // Try 块结束，跳出（如果不是 return）
        // 但 IL 自动处理 try 块结束到 finally/end 的流转吗？
        // 通常 try 块结束后会跳过 catch 块。System.Reflection.Emit 会处理这个吗？
        // BeginCatchBlock 会发出 leave 吗？不，它只是标记。
        // 如果 try 块执行完，它应该跳过 catch。
        // ILGenerator.BeginCatchBlock 会自动发出 leave 指令从 try 块跳出吗？
        // 文档说：BeginCatchBlock ... Emits the instruction to leave the protected block.
        // 所以不需要我们在 try 块末尾手动 emit leave。

        // 生成catch块
        // 我们只生成一个通用的 catch(Exception)，然后在内部进行类型分发
        if (node.CatchClauses.Count > 0)
        {
            ilGenerator.BeginCatchBlock(typeof(Exception));
            
            // 声明本地变量存储异常
            var exceptionLocal = ilGenerator.DeclareLocal(typeof(Exception));
            ilGenerator.Emit(OpCodes.Stloc, exceptionLocal);
            var captureLocal = ilGenerator.DeclareLocal(typeof(CapturedLangError));
            var boundLocal = ilGenerator.DeclareLocal(typeof(object));
            EmitPrepareCatchEntry(ilGenerator, exceptionLocal, captureLocal, boundLocal,
                tryHandlerDepthLocal, node.Position);
            
            // 遍历每个catch块进行检查
            foreach (var clause in node.CatchClauses)
            {
                var nextCatchLabel = ilGenerator.DefineLabel();
                var filter = clause.Filter;
                var catchBlock = clause.Body;

                // 命名 catch 用自己的变量名；裸 catch 绑定隐含名 exception，
                // 与解释器/虚拟机一致。null 表示弃元 `_`，不建立绑定。
                var catchVariableName = ResolveCatchVariableName(clause);

                // 1. 检查类型匹配（联合类型任一命中）
                EmitCatchClauseTypeMatch(exceptionLocal, clause, nextCatchLabel);

                EmitPushHandlerState(ilGenerator, boundLocal, captureLocal, tryHandlerDepthLocal);

                CatchBindingScope? bindingScope = null;
                if (catchVariableName is not null)
                {
                    bindingScope = BeginCatchBinding(catchVariableName, boundLocal);
                }

                if (filter != null)
                {
                    EmitCatchFilterCheck(filter, nextCatchLabel);
                }

                // 执行块（catch 块同样是受保护区域）；嵌套 finally 保证任何退出都弹出处理器
                var catchWasInProtectedRegion = local.IsInProtectedRegion;
                var syncCatchBodyDone = ilGenerator.DefineLabel();
                ilGenerator.BeginExceptionBlock();
                local.IsInProtectedRegion = true;
                catchBlock.Accept(this);
                ilGenerator.Emit(OpCodes.Leave, syncCatchBodyDone);
                ilGenerator.BeginFinallyBlock();
                EmitPopHandlerState(ilGenerator);
                ilGenerator.EndExceptionBlock();
                ilGenerator.MarkLabel(syncCatchBodyDone);
                local.IsInProtectedRegion = catchWasInProtectedRegion;

                if (bindingScope is not null)
                {
                    EndCatchBinding(bindingScope);
                }

                // 跳出 catch 逻辑 (处理完毕)
                ilGenerator.Emit(OpCodes.Leave, endOfTryCatchLabel);
                
                // 下一个 catch 块的标签
                ilGenerator.MarkLabel(nextCatchLabel);
            }
            
            // 如果所有 catch 块都不匹配，重新抛出
            ilGenerator.Emit(OpCodes.Rethrow);
        }

        var exceptionBlockClosed = false;
        if (wrapForElseBeforeFinally)
        {
            ilGenerator.EndExceptionBlock();
        }
        else if (hasElse && node.FinallyBlock is null)
        {
            // 没有 finally：else 必须位于异常块之外，才不会被同级 catch 接住。
            ilGenerator.EndExceptionBlock();
            exceptionBlockClosed = true;
        }

        if (hasElse)
        {
            var skipElseLabel = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Ldloc, normalCompletedLocal!);
            ilGenerator.Emit(OpCodes.Brfalse, skipElseLabel);

            // try 内被块作用域移除、但所有正常落底路径都已赋值的局部，
            // 在 else 的独立作用域里并回；catch / finally / 后继代码不受影响。
            var elseScope = local.PushBlockScope();
            try
            {
                local.BindTryElseBindings(node);
                node.ElseBlock!.Accept(this);
            }
            finally
            {
                local.PopBlockScope(elseScope);
            }

            ilGenerator.MarkLabel(skipElseLabel);
            local.RemoveTryElseCapture(node);
        }

        // try/catch/else 已生成完：finally 体内（或构造后）属于处理器自身的控制转移，
        // 不再需要经过本构造的结束标签。
        if (nestedInFinallyHandler)
        {
            local.FinallyExitLabels.Pop();
        }

        // 生成finally块
        LocalManager.FinallyCompletionContext? completionContext = null;
        if (node.FinallyBlock is not null)
        {
            ilGenerator.BeginFinallyBlock();

            // 异步状态机在 await 处挂起时用 leave 离开受保护区域，CLR 会顺带执行 finally。
            // 挂起不是函数退出，用户 finally 只能执行一次；与 Roslyn 一致，
            // 在 finally 体前按 state < 0 守卫，挂起返回时跳过用户代码。
            Label? suspendedSkipLabel = null;
            if (local.AsyncStateMachineGenerator is not null)
            {
                suspendedSkipLabel = ilGenerator.DefineLabel();
                local.AsyncStateMachineGenerator.EmitSuspendedFinallyGuard(
                    ilGenerator, suspendedSkipLabel.Value);
            }

            // 语言 finally 的完成状态上下文（T19）：处理器内不能 leave，
            // return/break/continue 先记录完成类型，endfinally 之后统一派发。
            if (local.AsyncStateMachineGenerator is null)
            {
                var returnFlag = ilGenerator.DeclareLocal(typeof(int));
                var loopKind = ilGenerator.DeclareLocal(typeof(int));
                completionContext = new LocalManager.FinallyCompletionContext
                {
                    ReturnFlag = returnFlag,
                    LoopKind = loopKind,
                    EndLabel = ilGenerator.DefineLabel(),
                    OuterBreakTarget = local.BreakLabel,
                    OuterContinueTarget = local.ContinueLabel
                };

                ilGenerator.Emit(OpCodes.Ldc_I4_0);
                ilGenerator.Emit(OpCodes.Stloc, returnFlag);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
                ilGenerator.Emit(OpCodes.Stloc, loopKind);
                local.FinallyCompletionStack.Push(completionContext);
            }

            var wasInFinallyBlock = local.IsInFinallyBlock;
            var wasProtectedForFinally = local.IsInProtectedRegion;
            local.IsInFinallyBlock = true;
            // 处理器内任何向外跳出都必须经由完成标志；处理器内的内层循环转移用 br。
            local.IsInProtectedRegion = false;
            try
            {
                node.FinallyBlock.Accept(this);
            }
            finally
            {
                local.IsInFinallyBlock = wasInFinallyBlock;
                local.IsInProtectedRegion = wasProtectedForFinally;
                if (completionContext is not null)
                {
                    local.FinallyCompletionStack.Pop();
                    ilGenerator.MarkLabel(completionContext.EndLabel);
                }
            }

            if (suspendedSkipLabel is not null)
            {
                ilGenerator.MarkLabel(suspendedSkipLabel.Value);
            }
        }

        if (!exceptionBlockClosed)
        {
            ilGenerator.EndExceptionBlock();
        }

        // 标记结束标签
        ilGenerator.MarkLabel(endOfTryCatchLabel);

        // finally 完成派发（T19）：正常沿途（try/catch 正常完成）在 endfinally 之后
        // 按完成标志执行真正的 return/break/continue；异常展开不会走到这里。
        if (completionContext is not null)
        {
            EmitFinallyCompletionDispatch(completionContext, node);
        }

        // 构造后的续传检查（T19）：处理器内嵌套构造完成时若外层完成标志已置位，
        // 立即继续向 finally 末尾传递，跳过处理器内构造之后的剩余语句。
        if (nestedInFinallyHandler)
        {
            var enclosingContext = local.FinallyCompletionStack.Peek();
            var checkLoopLabel = ilGenerator.DefineLabel();
            var resumeDoneLabel = ilGenerator.DefineLabel();

            ilGenerator.Emit(OpCodes.Ldloc, enclosingContext.ReturnFlag);
            ilGenerator.Emit(OpCodes.Brfalse, checkLoopLabel);
            EmitHandlerSafeCompletionTransfer(enclosingContext);
            ilGenerator.MarkLabel(checkLoopLabel);

            ilGenerator.Emit(OpCodes.Ldloc, enclosingContext.LoopKind);
            ilGenerator.Emit(OpCodes.Brfalse, resumeDoneLabel);
            EmitHandlerSafeCompletionTransfer(enclosingContext);
            ilGenerator.MarkLabel(resumeDoneLabel);
        }

        return null;
    }

    /// <summary>
    /// 发出语言 finally 完成派发（T19）：return 优先于 break/continue；
    /// 嵌套在更外层 finally 的处理器里时把完成类型向上传递，不能直接 leave 出处理器。
    /// </summary>
    private void EmitFinallyCompletionDispatch(LocalManager.FinallyCompletionContext context, TryStatement node)
    {
        var enclosing = local.FinallyCompletionStack.Count > 0
            ? local.FinallyCompletionStack.Peek()
            : null;

        var noReturnLabel = ilGenerator.DefineLabel();
        var noLoopLabel = ilGenerator.DefineLabel();

        // return：标志为 1（只有 ReturnLabel 存在时 VisitReturnStatement 才允许生成）
        if (local.ReturnLabel is not null)
        {
            ilGenerator.Emit(OpCodes.Ldloc, context.ReturnFlag);
            ilGenerator.Emit(OpCodes.Brfalse, noReturnLabel);
            if (enclosing is not null)
            {
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Stloc, enclosing.ReturnFlag);
                EmitHandlerSafeCompletionTransfer(enclosing);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Leave, local.ReturnLabel.Value);
            }

            ilGenerator.MarkLabel(noReturnLabel);
        }

        // break(2) / continue(3)
        ilGenerator.Emit(OpCodes.Ldloc, context.LoopKind);
        ilGenerator.Emit(OpCodes.Brfalse, noLoopLabel);
        if (enclosing is not null)
        {
            ilGenerator.Emit(OpCodes.Ldloc, context.LoopKind);
            ilGenerator.Emit(OpCodes.Stloc, enclosing.LoopKind);
            EmitHandlerSafeCompletionTransfer(enclosing);
        }
        else if (context.OuterBreakTarget is not null && context.OuterContinueTarget is not null)
        {
            var breakDispatchLabel = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Ldloc, context.LoopKind);
            ilGenerator.Emit(OpCodes.Ldc_I4_2);
            ilGenerator.Emit(OpCodes.Beq, breakDispatchLabel);

            EmitLoopTransfer(context.OuterContinueTarget.Value);

            ilGenerator.MarkLabel(breakDispatchLabel);
            EmitLoopTransfer(context.OuterBreakTarget.Value);
        }
        else if (context.OuterBreakTarget is not null)
        {
            // 只有 break 目标（如 switch）：完成标志只可能是 2
            EmitLoopTransfer(context.OuterBreakTarget.Value);
        }
        else if (context.OuterContinueTarget is not null)
        {
            EmitLoopTransfer(context.OuterContinueTarget.Value);
        }
        // 无循环目标时标志不可能非 0，不需要派发。

        ilGenerator.MarkLabel(noLoopLabel);
    }

    private void EmitLoopTransfer(Label target)
    {
        ilGenerator.Emit(local.IsInProtectedRegion ? OpCodes.Leave : OpCodes.Br, target);
    }

    /// <summary>
    /// 在异步状态机中发射含 await 的 catch / finally 块（Roslyn 风格处理器体搬移）。
    /// </summary>
    private void EmitAsyncTryStatement(TryStatement node, IAsyncStateMachineGenerator sm)
    {
        var id = Interlocked.Increment(ref _asyncTryFieldCounter);
        var hasAsyncCatch = sm.RequiresAsyncCatch(node);
        var hasAsyncFinally = sm.RequiresAsyncFinally(node);
        var hasElse = node.ElseBlock is not null;
        var hasClrFinally = node.FinallyBlock is not null;

        if (!hasAsyncFinally && !hasElse)
        {
            // 仅异步 catch（无 finally、无 else）
            EmitAsyncCatchCore(node, sm, id, null);
            return;
        }

        if (!hasAsyncFinally && !hasClrFinally)
        {
            // 异步 catch + else（无 finally）：else 位于 catch 分派之后、异常块之外。
            var elseFlagVar = $"<>e_normal_{id}";
            local.DefineVariable(ilGenerator, elseFlagVar, typeof(bool));
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            local.StoreVariable(ilGenerator, elseFlagVar, node.Position);
            local.BeginTryElseCapture(node);
            EmitAsyncCatchCore(node, sm, id, elseFlagVar);
            EmitAsyncElse(node, elseFlagVar);
            local.RemoveTryElseCapture(node);
            return;
        }

        // 异步 finally（或 else 需要落在 try/catch 与 finally 之间）：
        // 使用外层 guard try/catch 捕获异常，把 finally 体搬到异常块之外
        var reasonVar = $"<>f_reason_{id}";
        var pendingExVar = $"<>f_ex_{id}";
        local.DefineVariable(ilGenerator, reasonVar, typeof(int));
        local.DefineVariable(ilGenerator, pendingExVar, typeof(Exception));

        string? normalFlagVar = null;
        if (hasElse)
        {
            normalFlagVar = $"<>e_normal_{id}";
            local.DefineVariable(ilGenerator, normalFlagVar, typeof(bool));
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            local.StoreVariable(ilGenerator, normalFlagVar, node.Position);
            local.BeginTryElseCapture(node);
        }

        var finallyLabel = ilGenerator.DefineLabel();
        var endOfTryCatchLabel = ilGenerator.DefineLabel();

        var oldBreakLabel = local.BreakLabel;
        var oldContinueLabel = local.ContinueLabel;
        Label? breakInterceptLabel = oldBreakLabel.HasValue ? ilGenerator.DefineLabel() : null;
        Label? continueInterceptLabel = oldContinueLabel.HasValue ? ilGenerator.DefineLabel() : null;

        // 初始化待决原因与异常
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        local.StoreVariable(ilGenerator, reasonVar, node.Position);
        ilGenerator.Emit(OpCodes.Ldnull);
        local.StoreVariable(ilGenerator, pendingExVar, node.Position);

        sm.PushAsyncFinallyScope(reasonVar, finallyLabel);
        if (breakInterceptLabel.HasValue) local.BreakLabel = breakInterceptLabel.Value;
        if (continueInterceptLabel.HasValue) local.ContinueLabel = continueInterceptLabel.Value;

        var guardKey = sm.GetFinallyGuardRegionKey(node);
        sm.MarkProtectedRegionPreEntry(ilGenerator, guardKey);

        ilGenerator.BeginExceptionBlock();
        sm.EnterProtectedRegion(ilGenerator, guardKey);

        var outerProtected = local.IsInProtectedRegion;
        local.IsInProtectedRegion = true;

        if (node.CatchClauses.Count == 0)
        {
            node.TryBlock.Accept(this);
            if (normalFlagVar is not null)
            {
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                local.StoreVariable(ilGenerator, normalFlagVar, node.Position);
                local.EndTryElseCapture(node);
            }
        }
        else if (hasAsyncCatch)
        {
            EmitAsyncCatchCore(node, sm, id, normalFlagVar);
        }
        else
        {
            EmitSyncCatchInsideGuard(node, sm, normalFlagVar);
        }

        // try 正常落底才进入 else；catch 处理完、重抛、跳出都不会把控制流带到这里。
        if (normalFlagVar is not null)
        {
            EmitAsyncElse(node, normalFlagVar);
            local.RemoveTryElseCapture(node);
        }

        // 正常离开：reason = 0，跳到异步 finally 体
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        local.StoreVariable(ilGenerator, reasonVar, node.Position);
        ilGenerator.Emit(OpCodes.Leave, finallyLabel);

        // 拦截跳出本 try 的 break / continue
        if (breakInterceptLabel.HasValue)
        {
            ilGenerator.MarkLabel(breakInterceptLabel.Value);
            ilGenerator.Emit(OpCodes.Ldc_I4_3);
            local.StoreVariable(ilGenerator, reasonVar, node.Position);
            ilGenerator.Emit(OpCodes.Leave, finallyLabel);
        }

        if (continueInterceptLabel.HasValue)
        {
            ilGenerator.MarkLabel(continueInterceptLabel.Value);
            ilGenerator.Emit(OpCodes.Ldc_I4_4);
            local.StoreVariable(ilGenerator, reasonVar, node.Position);
            ilGenerator.Emit(OpCodes.Leave, finallyLabel);
        }

        // 外层 guard catch：捕获任意未处理异常并转交异步 finally
        ilGenerator.BeginCatchBlock(typeof(Exception));
        var guardExLocal = ilGenerator.DeclareLocal(typeof(Exception));
        ilGenerator.Emit(OpCodes.Stloc, guardExLocal);
        ilGenerator.Emit(OpCodes.Ldloc, guardExLocal);
        local.StoreVariable(ilGenerator, pendingExVar, node.Position);
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        local.StoreVariable(ilGenerator, reasonVar, node.Position);
        ilGenerator.Emit(OpCodes.Leave, finallyLabel);

        ilGenerator.EndExceptionBlock();

        local.IsInProtectedRegion = outerProtected;
        local.BreakLabel = oldBreakLabel;
        local.ContinueLabel = oldContinueLabel;
        sm.PopAsyncFinallyScope();

        // 异步 finally 体（位于外层 guard 异常块外部，可自由 await）
        ilGenerator.MarkLabel(finallyLabel);
        node.FinallyBlock?.Accept(this);

        // 根据待决原因继续控制流：
        // 1 = 重抛异常，2 = return，3 = break，4 = continue，0 = 正常继续
        var checkReturnLabel = ilGenerator.DefineLabel();
        local.LoadVariable(ilGenerator, reasonVar, node.Position);
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Bne_Un, checkReturnLabel);
        local.LoadVariable(ilGenerator, pendingExVar, node.Position);
        ilGenerator.Emit(OpCodes.Call,
            typeof(System.Runtime.ExceptionServices.ExceptionDispatchInfo).GetMethod(
                nameof(System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture))!);
        ilGenerator.Emit(OpCodes.Callvirt,
            typeof(System.Runtime.ExceptionServices.ExceptionDispatchInfo).GetMethod(
                nameof(System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw), Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Br, endOfTryCatchLabel);

        ilGenerator.MarkLabel(checkReturnLabel);
        var checkBreakLabel = ilGenerator.DefineLabel();
        local.LoadVariable(ilGenerator, reasonVar, node.Position);
        ilGenerator.Emit(OpCodes.Ldc_I4_2);
        ilGenerator.Emit(OpCodes.Bne_Un, checkBreakLabel);
        sm.EmitAsyncFinallyReturnContinuation(ilGenerator);

        ilGenerator.MarkLabel(checkBreakLabel);
        if (oldBreakLabel.HasValue)
        {
            var checkContinueLabel = ilGenerator.DefineLabel();
            local.LoadVariable(ilGenerator, reasonVar, node.Position);
            ilGenerator.Emit(OpCodes.Ldc_I4_3);
            ilGenerator.Emit(OpCodes.Bne_Un, checkContinueLabel);
            ilGenerator.Emit(local.IsInProtectedRegion ? OpCodes.Leave : OpCodes.Br, oldBreakLabel.Value);
            ilGenerator.MarkLabel(checkContinueLabel);
        }

        if (oldContinueLabel.HasValue)
        {
            local.LoadVariable(ilGenerator, reasonVar, node.Position);
            ilGenerator.Emit(OpCodes.Ldc_I4_4);
            ilGenerator.Emit(OpCodes.Bne_Un, endOfTryCatchLabel);
            ilGenerator.Emit(local.IsInProtectedRegion ? OpCodes.Leave : OpCodes.Br, oldContinueLabel.Value);
        }

        ilGenerator.MarkLabel(endOfTryCatchLabel);
    }

    /// <summary>
    /// 在异步状态机里发射 try 成功分支：只有 try 体正常落底（标志置位）才进入 else，
    /// 并把 try 体内被块作用域隐藏的分支绑定重新暴露给 else。
    /// </summary>
    private void EmitAsyncElse(TryStatement node, string normalFlagVar)
    {
        var skipElseLabel = ilGenerator.DefineLabel();
        local.LoadVariable(ilGenerator, normalFlagVar, node.Position);
        ilGenerator.Emit(OpCodes.Brfalse, skipElseLabel);

        var elseScope = local.PushBlockScope();
        try
        {
            local.BindTryElseBindings(node);
            local.BindTryElseAsyncBindings(ilGenerator, node);
            node.ElseBlock!.Accept(this);
        }
        finally
        {
            local.PopBlockScope(elseScope);
        }

        ilGenerator.MarkLabel(skipElseLabel);
    }

    /// <summary>
    /// 在外层异步 finally guard 内部发射同步 try/catch 块（catch 体本身不含挂起点）。
    /// </summary>
    private void EmitSyncCatchInsideGuard(TryStatement node, IAsyncStateMachineGenerator sm, string? normalFlagVar)
    {
        var innerEndLabel = ilGenerator.DefineLabel();
        var handlerDepthLocal = ilGenerator.DeclareLocal(typeof(int));
        EmitSaveHandlerDepth(ilGenerator, handlerDepthLocal);

        sm.MarkProtectedRegionPreEntry(ilGenerator, node);
        ilGenerator.BeginExceptionBlock();
        sm.EnterProtectedRegion(ilGenerator, node);

        var prevProtected = local.IsInProtectedRegion;
        local.IsInProtectedRegion = true;
        node.TryBlock.Accept(this);

        if (normalFlagVar is not null)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            local.StoreVariable(ilGenerator, normalFlagVar, node.Position);
            local.EndTryElseCapture(node);
        }

        ilGenerator.BeginCatchBlock(typeof(Exception));
        var exceptionLocal = ilGenerator.DeclareLocal(typeof(Exception));
        ilGenerator.Emit(OpCodes.Stloc, exceptionLocal);
        var captureLocal = ilGenerator.DeclareLocal(typeof(CapturedLangError));
        var boundLocal = ilGenerator.DeclareLocal(typeof(object));
        EmitPrepareCatchEntry(ilGenerator, exceptionLocal, captureLocal, boundLocal,
            handlerDepthLocal, node.Position);

        foreach (var clause in node.CatchClauses)
        {
            var nextCatchLabel = ilGenerator.DefineLabel();
            var filter = clause.Filter;
            var catchBlock = clause.Body;

            EmitCatchClauseTypeMatch(exceptionLocal, clause, nextCatchLabel);

            EmitPushHandlerState(ilGenerator, boundLocal, captureLocal, handlerDepthLocal);

            // 命名 catch 用自己的变量名；裸 catch 绑定隐含名 exception。
            var catchVariableName = ResolveCatchVariableName(clause);

            CatchBindingScope? bindingScope = null;
            if (catchVariableName is not null)
            {
                bindingScope = BeginCatchBinding(catchVariableName, boundLocal);
            }

            if (filter is not null)
            {
                EmitCatchFilterCheck(filter, nextCatchLabel);
            }

            var bodyDoneLabel = ilGenerator.DefineLabel();
            ilGenerator.BeginExceptionBlock();
            local.IsInProtectedRegion = true;
            catchBlock.Accept(this);
            ilGenerator.Emit(OpCodes.Leave, bodyDoneLabel);
            ilGenerator.BeginFinallyBlock();
            EmitPopHandlerState(ilGenerator);
            ilGenerator.EndExceptionBlock();
            ilGenerator.MarkLabel(bodyDoneLabel);
            local.IsInProtectedRegion = prevProtected;

            if (bindingScope is not null)
            {
                EndCatchBinding(bindingScope);
            }
            ilGenerator.Emit(OpCodes.Leave, innerEndLabel);
            ilGenerator.MarkLabel(nextCatchLabel);
        }

        ilGenerator.Emit(OpCodes.Rethrow);
        ilGenerator.EndExceptionBlock();

        local.IsInProtectedRegion = prevProtected;
        ilGenerator.MarkLabel(innerEndLabel);
    }

    /// <summary>
    /// 发射异步 catch 降级：CLR catch 块仅保存异常并匹配索引，catch 块体搬移到 EndExceptionBlock 之后。
    /// </summary>
    private void EmitAsyncCatchCore(TryStatement node, IAsyncStateMachineGenerator sm, int id, string? normalFlagVar)
    {
        var caughtExVar = $"<>c_ex_{id}";
        var matchedIdxVar = $"<>c_idx_{id}";
        local.DefineVariable(ilGenerator, caughtExVar, typeof(Exception));
        local.DefineVariable(ilGenerator, matchedIdxVar, typeof(int));
        var handlerDepthLocal = ilGenerator.DeclareLocal(typeof(int));
        var captureLocal = ilGenerator.DeclareLocal(typeof(CapturedLangError));
        var boundLocal = ilGenerator.DeclareLocal(typeof(object));
        EmitSaveHandlerDepth(ilGenerator, handlerDepthLocal);

        var catchDispatchLabel = ilGenerator.DefineLabel();
        var afterCatchLabel = ilGenerator.DefineLabel();
        var catchBindingFields = new string?[node.CatchClauses.Count];

        ilGenerator.Emit(OpCodes.Ldc_I4_M1);
        local.StoreVariable(ilGenerator, matchedIdxVar, node.Position);
        ilGenerator.Emit(OpCodes.Ldnull);
        local.StoreVariable(ilGenerator, caughtExVar, node.Position);

        sm.MarkProtectedRegionPreEntry(ilGenerator, node);
        ilGenerator.BeginExceptionBlock();
        sm.EnterProtectedRegion(ilGenerator, node);

        var prevProtected = local.IsInProtectedRegion;
        local.IsInProtectedRegion = true;
        node.TryBlock.Accept(this);

        if (normalFlagVar is not null)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            local.StoreVariable(ilGenerator, normalFlagVar, node.Position);
            local.EndTryElseCapture(node);
        }

        ilGenerator.Emit(OpCodes.Leave, afterCatchLabel);

        ilGenerator.BeginCatchBlock(typeof(Exception));
        var exceptionLocal = ilGenerator.DeclareLocal(typeof(Exception));
        ilGenerator.Emit(OpCodes.Stloc, exceptionLocal);
        ilGenerator.Emit(OpCodes.Ldloc, exceptionLocal);
        local.StoreVariable(ilGenerator, caughtExVar, node.Position);
        EmitPrepareCatchEntry(ilGenerator, exceptionLocal, captureLocal, boundLocal,
            handlerDepthLocal, node.Position);

        for (var i = 0; i < node.CatchClauses.Count; i++)
        {
            var clause = node.CatchClauses[i];
            var filter = clause.Filter;
            var nextCatchLabel = ilGenerator.DefineLabel();

            EmitCatchClauseTypeMatch(exceptionLocal, clause, nextCatchLabel);

            EmitPushHandlerState(ilGenerator, boundLocal, captureLocal, handlerDepthLocal);

            var catchVariableName = ResolveCatchVariableName(clause);
            CatchBindingScope? bindingScope = null;
            if (catchVariableName is not null)
            {
                bindingScope = BeginCatchBinding(catchVariableName, boundLocal);
                catchBindingFields[i] = bindingScope.HiddenFieldName;
            }

            if (filter is not null)
            {
                EmitCatchFilterCheck(filter, nextCatchLabel);
            }

            if (bindingScope is not null)
            {
                EndCatchBinding(bindingScope);
            }

            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            local.StoreVariable(ilGenerator, matchedIdxVar, node.Position);
            ilGenerator.Emit(OpCodes.Leave, catchDispatchLabel);

            ilGenerator.MarkLabel(nextCatchLabel);
        }

        ilGenerator.Emit(OpCodes.Rethrow);
        ilGenerator.EndExceptionBlock();
        local.IsInProtectedRegion = prevProtected;

        // 搬移到 CLR 异常块外部的 catch 体分派（可自由 await）
        ilGenerator.MarkLabel(catchDispatchLabel);
        for (var i = 0; i < node.CatchClauses.Count; i++)
        {
            var clause = node.CatchClauses[i];
            var catchBlock = clause.Body;
            var nextDispatchLabel = ilGenerator.DefineLabel();

            local.LoadVariable(ilGenerator, matchedIdxVar, node.Position);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Bne_Un, nextDispatchLabel);

            // 命名 catch 用自己的变量名；裸 catch 绑定隐含名 exception。
            var dispatchVariableName = ResolveCatchVariableName(clause);

            CatchBindingScope? dispatchScope = null;
            if (dispatchVariableName is not null)
            {
                dispatchScope = BeginExistingAsyncCatchBinding(
                    dispatchVariableName, catchBindingFields[i]!);
            }

            catchBlock.Accept(this);
            EmitPopHandlerState(ilGenerator);

            if (dispatchScope is not null)
            {
                EndCatchBinding(dispatchScope);
            }

            ilGenerator.Emit(OpCodes.Br, afterCatchLabel);
            ilGenerator.MarkLabel(nextDispatchLabel);
        }

        ilGenerator.MarkLabel(afterCatchLabel);
    }

    /// <summary>
    /// 检查语句是否包含 Return 语句
    /// </summary>
    private bool ContainsReturnStatement(OldStatement statement)
    {
        if (statement is ReturnStatement) return true;
        for (int i = 0; i < statement.Count; i++)
        {
            var child = statement[i];
            if (child != null && ContainsReturnStatement(child)) return true;
        }
        return false;
    }

    /// <summary>
    /// 访问 YieldStatement 节点（编译器）
    /// </summary>
    public object? VisitYieldStatement(YieldStatement node)
    {
        if (local.AsyncStateMachineGenerator is { IsAsyncGenerator: true } asyncGen)
        {
            node.YieldExpression.Accept(this);
            var valueType = node.YieldExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            asyncGen.EmitYield(ilGenerator, node, valueType);
            return null;
        }

        // 同步生成器在 IL 后端没有实现：`yield` 不会发射任何指令，
        // 而调用方仍按「函数返回生成器对象」使用，整个方法会被 JIT 判为无效 IL。
        // 这里给出明确错误，避免把无效 IL 留到运行期。
        throw new CompilerException(
            "IL 模式暂不支持同步生成器（yield）：该语句没有 IL 实现，请改用解释器或虚拟机模式执行",
            node.Position);
    }

    private static bool ContainsYieldStatement(OldStatement? statement)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;
            case YieldStatement:
                return true;
            case BlockStatement block:
                for (var i = 0; i < block.Count; i++)
                {
                    if (ContainsYieldStatement(block[i])) return true;
                }
                return false;
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsYieldStatement(child.Block)) return true;
                }
                return ContainsYieldStatement(ifStmt.ElseBlock);
            case WhileStatement whileStmt:
                return ContainsYieldStatement(whileStmt.Block);
            case ForStatement forStmt:
                return ContainsYieldStatement(forStmt.Block);
            case ForInStatement forInStmt:
                return ContainsYieldStatement(forInStmt.Body);
            case AsyncForInStatement asyncForInStmt:
                return ContainsYieldStatement(asyncForInStmt.Body);
            case SwitchStatement switchStmt:
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    if (ContainsYieldStatement(caseStmt.BlockStatement)) return true;
                }
                return ContainsYieldStatement(switchStmt.DefaultBlockStatement);
            case CaseStatement caseStmt:
                return ContainsYieldStatement(caseStmt.BlockStatement);
            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    if (ContainsYieldStatement(selectCase.BlockStatement)) return true;
                }
                return ContainsYieldStatement(selectStmt.DefaultCase);
            case TryStatement tryStmt:
                if (ContainsYieldStatement(tryStmt.TryBlock)) return true;
                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (ContainsYieldStatement(clause.Body)) return true;
                }
                return ContainsYieldStatement(tryStmt.FinallyBlock);
            case UsingStatement usingStmt:
                return ContainsYieldStatement(usingStmt.BlockStatement);
            case DeferStatement deferStmt:
                return ContainsYieldStatement(deferStmt.Statement);
            default:
                for (var i = 0; i < statement.Count; i++)
                {
                    if (ContainsYieldStatement(statement[i])) return true;
                }
                return false;
        }
    }

    /// <summary>
    /// 访问 CaseStatement 节点（编译器）
    /// </summary>
    public object? VisitCaseStatement(CaseStatement node)
    {
        // CaseStatement 由 SwitchStatement 的 IL 生成逻辑直接处理；独立访问时按原实现生成。
        var labelCase = ilGenerator.DefineLabel();
        node.Expression.Accept(this);
        ilGenerator.Emit(OpCodes.Br, labelCase);
        ilGenerator.MarkLabel(labelCase);
        node.BlockStatement.Accept(this);
        return null;
    }

    /// <summary>
    /// 访问 ClassInit 节点（编译器）
    /// </summary>
    public object? VisitClassInit(ClassInit node)
    {
        // 前向物化父类时会重入本方法（A extends B、B extends A 会无限递归）。
        // 用「正在生成」集合发现循环继承，抛出可捕获的语言错误而不是栈溢出。
        var className = node.Syntax.ClassName;
        if (!local.MaterializingClasses.Add(node))
        {
            throw new TypeError(node.Position,
                $"检测到循环继承：类 '{className}' 直接或间接继承了自身");
        }

        try
        {
            return VisitClassInitCore(node);
        }
        finally
        {
            local.MaterializingClasses.Remove(node);
        }
    }

    /// <summary>
    /// 登记块内全部类声明（类名 → 声明节点），供 <see cref="VisitClassInitCore"/> 解析前向父链。
    /// </summary>
    /// <remarks>
    /// 块的声明部分（<see cref="BlockStatement.ImportStatements"/>）按源码顺序逐个编译，
    /// 子类写在父类之前时，父类此时还不在 <see cref="LocalManager.ClassVar"/> 里，
    /// 父链会退回 <c>LangObject</c>、父类字段/方法对子类不可见。先登记声明节点，
    /// 解析父类时再按需物化，保持解释器「类声明整体可见」的语义。
    /// </remarks>
    private static void RegisterForwardClassDeclarations(BlockStatement block, LocalManager target)
    {
        foreach (var statement in block.ImportStatements)
        {
            if (statement is ClassInit classInit)
            {
                target.PendingClassDeclarations.TryAdd(classInit.Syntax.ClassName, classInit);
            }
        }
    }

    /// <summary>
    /// 父类写在本类之后（前向声明）时，先按登记表物化父类类型，供常规父链解析使用。
    /// </summary>
    private void MaterializeForwardParentClass(ClassInit node, LocalManager target)
    {
        var template = node.GetTypeTemplate();
        var parentClassName = template.ParentClassName;
        if (string.IsNullOrEmpty(parentClassName))
        {
            return;
        }

        // 父类已生成，或已是泛型模板（裸泛型父类由下方的特化分支处理）。
        if (target.ClassVar.ContainsKey(parentClassName) ||
            target.GenericClasses.ContainsKey(parentClassName))
        {
            return;
        }

        if (!target.PendingClassDeclarations.TryGetValue(parentClassName, out var pending) ||
            pending is not ClassInit pendingClass)
        {
            return;
        }

        // 直接物化父类：VisitClassInit 的「正在生成」集合负责发现 A extends B、B extends A
        // 这类循环继承并抛语言错误，这里不要重复登记父类名。
        pendingClass.Accept(this);
    }

    private TypeTemplate ResolveClassTemplateForCompiler(ClassInit node, LocalManager target)
    {
        if (!ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            return node.GetTypeTemplate();
        }

        var classified = ClassInheritanceClassifier.Classify(
            node.Syntax,
            name => ResolveInheritableSymbolForCompiler(name, target));

        return ClassSyntaxRuntimeFactory.CreateResolved(
            node.Syntax,
            classified,
            nested => ResolveClassTemplateForCompiler(nested, target));
    }

    private static ResolvedInheritableSymbol ResolveInheritableSymbolForCompiler(string name, LocalManager target)
    {
        if (ClassInheritanceClassifier.IsBuiltinNonInheritableName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (target.PendingClassDeclarations.TryGetValue(name, out var pending) &&
            pending is ClassInit pendingInit)
        {
            var syntax = pendingInit.Syntax;
            var kind = syntax.IsInterface
                ? InheritableSymbolKind.Interface
                : syntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                syntax.ClassName,
                syntax.GenericParameters is { Count: > 0 },
                syntax.GenericParameters?.Count ?? 0);
        }

        if (target.GenericClasses.TryGetValue(name, out var genericTemplate))
        {
            var kind = genericTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : genericTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                genericTemplate.ClassName,
                genericTemplate.IsGeneric,
                genericTemplate.GenericParameters?.Count ?? 0);
        }

        if (target.Interpreter?.Manager.GetAny(new LangId(name)) is TypeTemplate runtimeTemplate)
        {
            var kind = runtimeTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : runtimeTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                runtimeTemplate.ClassName,
                runtimeTemplate.IsGeneric,
                runtimeTemplate.GenericParameters?.Count ?? 0);
        }

        if (target.ClassVar.TryGetValue(name, out var compiledType))
        {
            if (compiledType.IsEnum)
            {
                return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
            }

            var kind = compiledType.IsInterface
                ? InheritableSymbolKind.Interface
                : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(kind, name);
        }

        if (target.DelegateVar.ContainsKey(name) ||
            target.LocalVar.ContainsKey(name) ||
            target.Interpreter?.Manager.GetValue(new LangId(name)) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (LangErrorTypes.IsSubclassable(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        return new ResolvedInheritableSymbol(InheritableSymbolKind.Unknown, name);
    }

    /// <summary>父类名是否解析为未被本地绑定遮蔽的可构造内置错误类型。</summary>
    private static bool IsUnshadowedConstructibleErrorParent(string name, LocalManager target)
    {
        if (!LangErrorTypes.IsSubclassable(name))
            return false;
        if (target.PendingClassDeclarations.ContainsKey(name) ||
            target.GenericClasses.ContainsKey(name) ||
            target.ClassVar.ContainsKey(name))
            return false;
        if (target.DelegateVar.ContainsKey(name) || target.LocalVar.ContainsKey(name))
            return false;
        if (target.Interpreter is not null &&
            (target.Interpreter.Manager.GetAny(new LangId(name)) is TypeTemplate ||
             target.Interpreter.Manager.GetValue(new LangId(name)) is not null))
            return false;
        return true;
    }

    /// <summary>
    /// 访问 ClassInit 节点的实际生成逻辑（父链解析、字段与方法定义）。
    /// </summary>
    private object? VisitClassInitCore(ClassInit node)
    {
        if (ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            var resolvedTemplate = ResolveClassTemplateForCompiler(node, local);
            node = ClassInitRuntimeExtensions.CreateForTemplate(resolvedTemplate);
        }

        // 0. 如果是泛型类，注册到泛型类缓存中，不立即生成类型。
        // 后导入模块的同名泛型类必须覆盖先前的模板，否则模块自己的特化/标签身份会串用；
        // 同一模块重复发射时覆盖为等价的同源模板，不影响已生成的静态外壳。
        if (node.GetTypeTemplate().IsGeneric)
        {
            MergeMixinMembers(node, local);
            var genericTemplate = node.GetTypeTemplate();
            local.GenericClasses[genericTemplate.ClassName] = genericTemplate;
            TryDefineGenericStaticShell(node, local);
            return null;
        }

        // Mixin：解释器/VM 在构建方法表时会合并 mixin 的字段与方法，
        // IL 直接按类模板生成类型，需要先把 mixin 成员并入类模板（类自身成员优先）。
        // 静态数据字段不并入模板，而是返回归属信息，稍后重定向到声明 mixin 的静态字段。
        var mixinStaticFields = MergeMixinMembers(node, local);

        // 1. 检查类或接口是否已经存在
        var className = node.GetTypeTemplate().ClassName;
        var declaredTypeName = className;
        var sourcePath = CurrentClassSourcePath();
        var classDeclarations = local.ClassDeclarations;
        if (local.ClassVar.TryGetValue(className, out var existingClass))
        {
            // 同一模块重复发射（缓存命中）不再生成；不同模块的同名类必须各自生成独立类型，
            // 否则两个模块的业务异常会共用先加载者的 Type，跨模块 catch 互相命中。
            if (IsClassAlreadyDeclaredInModule(sourcePath, className) ||
                !classDeclarations.TypeOrigins.TryGetValue(existingClass, out var existingOrigin) ||
                string.Equals(existingOrigin, sourcePath, StringComparison.Ordinal))
            {
                return null;
            }

            declaredTypeName = CreateUniqueClassName(className);
        }
        else if (classDeclarations.UsedTypeNames.Contains(className))
        {
            // 前一个同名类已被选择性别名导入撤销裸名绑定，但程序集里仍占用该类型名。
            declaredTypeName = CreateUniqueClassName(className);
        }
        else
        {
            classDeclarations.UsedTypeNames.Add(className);
        }

        // 1.5 先递归编译类体内声明的嵌套类（完整名 Outer.Inner 登记到 ClassVar），
        // 外层类的字段初始化、方法体与返回类型注解才能按类体内可见的短名解析。
        var nestedTypes = CompileNestedClasses(node, local);

        // 1.6 父类声明写在本类之后时按登记表补生成父类：否则父链只到 LangObject，
        // 父类字段/方法在子类里全部不可见（`val` 未声明 / ATTRIBUTE_ERROR）。
        MaterializeForwardParentClass(node, local);

        // 2. 获取或创建所属编译会话的动态程序集和模块
        var moduleBuilder = local.EnsureDynamicModule();

        // 3. 定义基类或接口的基础类型
        Type? baseType = null;
        TypeAttributes typeAttributes;
        var declaredParentName = node.GetTypeTemplate().ParentClassName;
        
        if (node.GetTypeTemplate().IsInterface)
        {
            // 接口的处理
            typeAttributes = TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract;
        }
        else
        {
            // 类的处理
            typeAttributes = TypeAttributes.Public | TypeAttributes.BeforeFieldInit;

            // 定义基类
            // 父类名同时命中泛型模板与 ClassVar 时（泛型类带静态成员会额外生成只含静态成员的
            // 「静态外壳」并登记 ClassVar），必须优先按泛型模板的 object 特化取基类，
            // 否则子类会继承只有静态成员的外壳，丢掉父类的实例字段（批次 45）。
            var parentClassName = node.GetTypeTemplate().ParentClassName;
            if (parentClassName is not null &&
                local.GenericClasses.TryGetValue(parentClassName, out var bareGenericParent) &&
                bareGenericParent.IsGeneric &&
                bareGenericParent.GenericParameters is { Count: > 0 } bareGenericParameters)
            {
                // 非泛型子类继承裸泛型父类（class IntBox extends Box）：子类没有类型参数可绑定，
                // 父类的每个类型参数按动态类型处理 —— 用 object 特化父类模板作为基类，
                // 与「extends Box<T> 按位置绑定」和裸类名静态调用的 object 特化同一条规则。
                // 父类字段注解里的 T 随特化变成 object，父类 init 与子类共用同一套字段槽位。
                var parentTypeArguments = bareGenericParameters.ToDictionary(
                    parameter => parameter.Name,
                    _ => typeof(object));
                try
                {
                    baseType = GenericClassSpecializer.CreateSpecialization(
                        bareGenericParent, parentTypeArguments, local);
                }
                catch (Exception exception) when (exception is TypeError or ArgumentException)
                {
                    // 约束不接受 object 的父类（如 where T: struct）无法动态特化：
                    // 与解释器/VM 同口径拒绝，提示让子类声明类型参数。
                    throw new TypeError(node.Position,
                        $"泛型父类 '{bareGenericParent.ClassName}' 的类型参数约束不接受默认动态（object）特化；" +
                        $"请让子类声明类型参数（例如 class {node.GetTypeTemplate().ClassName}<T> " +
                        $"extends {bareGenericParent.ClassName}<T>）或改为继承非泛型父类（{exception.Message}）");
                }
            }
            else if (parentClassName is not null &&
                     local.ClassVar.TryGetValue(parentClassName, out var parentType))
            {
                baseType = parentType;
            }
            else
            {
                // 如果没有指定父类，使用 LangObject 作为基类
                // 这样所有 Old8Lang 自定义类都有统一的基类，方便运算符重载
                baseType = typeof(LangObject);
            }
        }

        // 3.5 业务异常类：父类是可构造内置错误或业务异常类时为异常对象。
        // 内置错误根没有 CLR 基类，统一挂到 BusinessErrorObject 标记基类上。
        var isBusinessClass = false;
        if (!node.GetTypeTemplate().IsInterface && !node.GetTypeTemplate().IsMixin &&
            declaredParentName is not null)
        {
            if (local.ClassVar.TryGetValue(declaredParentName, out var businessParentType) &&
                BusinessErrorRuntime.TryGetInfo(businessParentType, out _))
            {
                isBusinessClass = true;
            }
            else if (IsUnshadowedConstructibleErrorParent(declaredParentName, local))
            {
                isBusinessClass = true;
                if (baseType == typeof(LangObject))
                    baseType = typeof(BusinessErrorObject);
            }
        }

        if (isBusinessClass)
        {
            var businessTemplate = node.GetTypeTemplate();
            var memberPositions = new List<(string Name, SourcePosition Position)>();
            foreach (var (memberId, _) in businessTemplate.Variates)
                memberPositions.Add((memberId.IdName,
                    memberId.Position.Line > 0 ? memberId.Position : businessTemplate.Position));
            foreach (var (memberId, _) in businessTemplate.StaticVariates)
                memberPositions.Add((memberId.IdName,
                    memberId.Position.Line > 0 ? memberId.Position : businessTemplate.Position));
            BusinessErrorRuntime.ValidateReservedMembers(businessTemplate.ClassName, memberPositions);
        }

        // 4. 定义类型（类或接口）
        var typeBuilder = moduleBuilder.DefineType(
            declaredTypeName,
            typeAttributes,
            baseType);

        if (node.GetTypeTemplate().Contract is { HasInvariants: true } invariantContract)
        {
            Old8Lang.Runtime.Contracts.ContractTypeRegistry.Register(typeBuilder, invariantContract);
        }

        if (isBusinessClass)
        {
            var businessTemplate = node.GetTypeTemplate();
            var hasExplicitInit = false;
            var initPosition = businessTemplate.Position;
            foreach (var (memberId, _) in businessTemplate.Variates)
            {
                if (memberId.IdName != "init")
                    continue;
                hasExplicitInit = true;
                initPosition = memberId.Position.Line > 0 ? memberId.Position : businessTemplate.Position;
                break;
            }

            BusinessErrorRuntime.Register(
                businessTemplate.ClassName,
                typeBuilder,
                businessTemplate.ParentClassName,
                hasExplicitInit,
                initPosition,
                name => local.ClassVar.TryGetValue(name, out var parentType) &&
                        BusinessErrorRuntime.TryGetInfo(parentType, out var info)
                    ? info
                    : null,
                name => !IsUnshadowedConstructibleErrorParent(name, local));
        }

        // 5. 创建一个新的LocalManager实例，用于生成当前类或接口的IL代码
        // 这样可以避免不同类之间的方法混淆
        var classLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            InClassEnv = typeBuilder,
            Globals = local.Globals,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            ClassMethodDefaults = local.ClassMethodDefaults
        };

        // 类体中的方法、字段初始化器同样需要可见此前已创建的类（例如
        // Derived 的静态方法引用 Base.count）。同时登记正在创建的类型，
        // 使类自身的静态成员可在声明体内解析。
        foreach (var (name, knownType) in local.ClassVar)
        {
            classLocal.ClassVar[name] = knownType;
        }

        // 类方法体在声明模块的上下文中编译：封存声明时可见的模块函数与泛型函数，
        // 让父方法调用自有辅助函数时不被导入方同名函数干扰（T10）。
        // 但同名类/父类方法优先于模块顶层函数，不能被拷贝的函数绑定截走隐式 this 调用。
        var classMethodNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in node.GetTypeTemplate().Variates.Keys)
            classMethodNames.Add(member.IdName);
        for (var baseClassCursor = typeBuilder.BaseType;
             baseClassCursor is not null && baseClassCursor != typeof(object) && baseClassCursor != typeof(LangObject);
             baseClassCursor = baseClassCursor.BaseType)
        {
            const BindingFlags baseFlags = BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var method in baseClassCursor.GetMethods(baseFlags))
            {
                if (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly)
                    classMethodNames.Add(method.Name);
            }
        }

        bool ShadowsClassMethod(string key)
        {
            var separator = key.IndexOf('$');
            var name = separator >= 0 ? key[..separator] : key;
            return classMethodNames.Contains(name);
        }

        foreach (var (key, method) in local.DelegateVar)
        {
            if (!ShadowsClassMethod(key))
                classLocal.DelegateVar[key] = method;
        }

        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (!ShadowsClassMethod(key))
                classLocal.FuncParameters[key] = parameters;
        }

        foreach (var (key, function) in local.GenericFunctions)
        {
            if (!ShadowsClassMethod(key))
                classLocal.GenericFunctions[key] = function;
        }

        foreach (var (key, genericTemplate) in local.GenericClasses)
        {
            classLocal.GenericClasses[key] = genericTemplate;
        }

        foreach (var (key, value) in local.GlobalStaticClasses)
        {
            classLocal.GlobalStaticClasses[key] = value;
        }

        foreach (var alias in local.ModuleAliases)
        {
            classLocal.ModuleAliases.Add(alias);
        }

        foreach (var (alias, exports) in local.ModuleAliasExports)
        {
            classLocal.ModuleAliasExports[alias] = exports;
        }

        classLocal.ClassVar[node.GetTypeTemplate().ClassName] = typeBuilder;

        // 嵌套类已编译完成：把类体内可见的短名绑定到完成类型，
        // 供本类的字段类型推断、方法签名（含返回类型注解）与方法体解析。
        foreach (var (nestedName, nestedType) in nestedTypes)
        {
            classLocal.ClassVar[nestedName] = nestedType;
        }

        // 5.5 mixin 静态字段：裸名读写重定向到声明它的 mixin 类型的静态字段，
        // 与限定名 `MixinName.field` 共享同一份类级存储（多实例、多类累加）。
        // 声明 mixin 的类型若尚未生成（前向引用），退回旧的「本类单独一份存储」行为。
        foreach (var (fieldName, binding) in mixinStaticFields)
        {
            if (classLocal.ClassVar.TryGetValue(binding.OwnerName, out var ownerType) &&
                ownerType.GetField(fieldName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy) is { IsStatic: true } mixinStaticField)
            {
                classLocal.FieldVar[fieldName] = mixinStaticField;
                continue;
            }

            node.GetTypeTemplate().StaticVariates[binding.MemberId] = binding.Value;
        }

        // 6. 定义类或接口的成员
        if (node.GetTypeTemplate().IsInterface)
        {
            // 接口只能有方法，不能有字段
            node.DefineInterfaceMembers(typeBuilder, classLocal);
        }
        else
        {
            // 类可以有字段和方法
            // 6.1 定义字段
            var fieldBuilders = node.DefineFields(typeBuilder, classLocal);

            // 6.2 定义类的构造函数 (先于方法定义，以便方法中可以创建类的实例)
            var classTemplate = node.GetTypeTemplate();
            var hasExplicitInit = classTemplate.Variates.Keys.Any(k => k.IdName == "init");
            ClassInitRuntimeExtensions.DefineConstructor(typeBuilder, baseType!, fieldBuilders, classLocal,
                hasExplicitInit ? null : classTemplate.Contract);

            // 6.3 定义方法
            node.DefineMethods(typeBuilder, classLocal);

            // 6.4 静态字段初值：实例字段的初值由构造函数写入，静态字段必须在
            // .cctor 里初始化，否则 IL 模式下读到的是 CLR 默认值。
            node.DefineStaticFieldInitializer(typeBuilder, classLocal);
        }

        // 8. 创建类型
        var recordTemplate = node.GetTypeTemplate();
        if (recordTemplate.IsUnion)
            Old8Lang.Execution.UnionRuntime.ApplyIlUnionMetadata(
                typeBuilder,
                recordTemplate.ClassName,
                recordTemplate.UnionTags,
                recordTemplate.DeclarationIdentity);
        var createdType = typeBuilder.CreateType();

        if (recordTemplate.Contract is { HasInvariants: true } createdContract)
        {
            Old8Lang.Runtime.Contracts.ContractTypeRegistry.Register(createdType, createdContract);
        }

        if (isBusinessClass)
        {
            BusinessErrorRuntime.RebindTypeIdentity(typeBuilder, createdType);
        }

        // GetClassInfo 只能看到 CLR 基类，而「没写父类」与「显式 extends LangObject」
        // 都生成成 LangObject 基类；把源码声明的父类名登记下来供反射还原。
        ReflectionHelper.RegisterDeclaredBaseClass(createdType, node.GetTypeTemplate().ParentClassName);

        // 方法默认值登记随类型完成转移键，供类外调用点按默认值补全实参。
        classLocal.CommitClassMethodDefaults(typeBuilder, createdType);

        var recordTemplate2 = node.GetTypeTemplate();
        if (recordTemplate2.IsRecord)
            RecordRuntime.RegisterIlRecord(createdType, recordTemplate2.RecordFields);
        if (recordTemplate.IsUnion)
            Old8Lang.Execution.UnionRuntime.RegisterIlUnion(
                createdType,
                recordTemplate.ClassName,
                recordTemplate.UnionTags,
                recordTemplate.DeclarationIdentity);

        // 接口不进入 CLR 继承关系，is/as 对接口目标按类元数据判定（见 IlInterfaceRegistry）。
        var template = node.GetTypeTemplate();
        if (!template.IsInterface)
        {
            var assignableNames = new List<string>(template.ImplementsNames.Count + template.MixinNames.Count + 1)
            {
                template.ClassName
            };
            assignableNames.AddRange(template.ImplementsNames);
            assignableNames.AddRange(template.MixinNames);
            IlInterfaceRegistry.Register(createdType, assignableNames.ToArray());
        }

        // 9. 将类型添加到原始LocalManager中，以便其他类可以访问
        local.ClassVar[template.ClassName] = createdType;
        local.ClassDeclarations.TypeOrigins[createdType] = sourcePath;
        RecordClassDeclaration(sourcePath, className);

        return null;
    }

    /// <summary>类声明归属的模块路径；入口程序与模块都用绝对路径比较。</summary>
    private string CurrentClassSourcePath()
    {
        var path = local.FilePath;
        return string.IsNullOrEmpty(path) ? string.Empty : Path.GetFullPath(path);
    }

    private bool IsClassAlreadyDeclaredInModule(string sourcePath, string className) =>
        local.ClassDeclarations.DeclarationsByModule.TryGetValue(sourcePath, out var declared) &&
        declared.Contains(className);

    private string CreateUniqueClassName(string className)
    {
        var scope = local.ClassDeclarations;
        string candidate;
        do
        {
            candidate = $"{className}$module{++scope.DuplicateTypeSerial}";
        } while (!scope.UsedTypeNames.Add(candidate));

        return candidate;
    }

    private void RecordClassDeclaration(string sourcePath, string className)
    {
        if (!local.ClassDeclarations.DeclarationsByModule.TryGetValue(sourcePath, out var declared))
        {
            declared = new HashSet<string>(StringComparer.Ordinal);
            local.ClassDeclarations.DeclarationsByModule[sourcePath] = declared;
        }

        declared.Add(className);
    }

    private void RestoreDelegateTable(IReadOnlyDictionary<string, MethodInfo> snapshot)
    {
        local.DelegateVar.Clear();
        foreach (var (name, method) in snapshot)
            local.DelegateVar[name] = method;
    }

    private void RestoreFuncParameters(IReadOnlyDictionary<string, List<LangId>> snapshot)
    {
        local.FuncParameters.Clear();
        foreach (var (name, parameters) in snapshot)
            local.FuncParameters[name] = parameters;
    }

    private void RestoreGenericFunctionTable(IReadOnlyDictionary<string, FuncLangValue> snapshot)
    {
        local.GenericFunctions.Clear();
        foreach (var (name, function) in snapshot)
            local.GenericFunctions[name] = function;
    }

    /// <summary>把类表恢复到内联模块前的快照，撤销别名/选择性导入不该暴露的模块类。</summary>
    private void RestoreClassTable(IReadOnlyDictionary<string, Type> snapshot)
    {
        local.ClassVar.Clear();
        foreach (var (name, type) in snapshot)
        {
            local.ClassVar[name] = type;
        }
    }

    private void RestoreGenericClassTable(IReadOnlyDictionary<string, TypeTemplate> snapshot)
    {
        local.GenericClasses.Clear();
        foreach (var (name, template) in snapshot)
        {
            local.GenericClasses[name] = template;
        }
    }

    /// <summary>
    /// 递归编译类体内声明的嵌套类，并按完整名（<c>Outer.Inner</c>）登记为 CLR 类型。
    /// </summary>
    /// <returns>嵌套类短名 → 已完成的 CLR 类型，供外层类按类体内可见短名解析。</returns>
    /// <remarks>
    /// 嵌套类在类模板里以 <see cref="TypeTemplate"/> 成员出现（实例与静态成员槽都可能）。
    /// IL 之前既不生成嵌套类型，又把它当成占位字段交给构造函数求初值，导致
    /// <c>Outer.Make() -&gt; Inner</c> 在编译期就以 InvalidCastException 失败。
    /// 这里沿用虚拟机 <c>ProcessNestedClasses</c> 的完整命名方式，先于外层类型生成，
    /// 两层及以上嵌套由递归自然覆盖。
    /// </remarks>
    private static IEnumerable<LangExpression> EnumerateTemplateMembers(TypeTemplate template)
    {
        foreach (var member in template.Variates)
        {
            yield return member.Value;
        }

        foreach (var member in template.StaticVariates)
        {
            yield return member.Value;
        }
    }

    private Dictionary<string, Type> CompileNestedClasses(ClassInit node, LocalManager local)
    {
        var nestedTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
        var template = node.GetTypeTemplate();

        foreach (var memberExpr in EnumerateTemplateMembers(template))
        {
            if (memberExpr is not TypeTemplate nestedTemplate)
            {
                continue;
            }

            var qualifiedName = template.ClassName + "." + nestedTemplate.ClassName;
            if (!local.ClassVar.ContainsKey(qualifiedName))
            {
                var qualifiedTemplate = new TypeTemplate(
                    qualifiedName,
                    nestedTemplate.Variates,
                    nestedTemplate.StaticVariates,
                    nestedTemplate.ParentClassName,
                    nestedTemplate.IsMixin,
                    nestedTemplate.MixinNames,
                    nestedTemplate.ImplementsNames,
                    nestedTemplate.IsInterface,
                    nestedTemplate.IsAbstract,
                    nestedTemplate.GenericParameters,
                    nestedTemplate.ParentGenericTypeParameters,
                    nestedTemplate.Position);

                var nestedInit = ClassInitRuntimeExtensions.CreateForTemplate(qualifiedTemplate);
                nestedInit.Accept(this);
            }

            if (local.ClassVar.TryGetValue(qualifiedName, out var nestedType) && nestedType is Type completedType)
            {
                nestedTypes[nestedTemplate.ClassName] = completedType;
            }
        }

        return nestedTypes;
    }

    /// <summary>
    /// 为泛型类生成一个非泛型的「静态外壳」类型。
    /// </summary>
    /// <remarks>
    /// 泛型类的静态成员属于未特化的类本身：解释器把 <c>Holder.count</c> 解析到同一个
    /// TypeTemplate，两种特化都读写同一份存储。IL 的泛型类只登记模板、不生成类型，
    /// 因此 <c>Holder.count</c> / <c>Holder.bump()</c> 会被当成未声明变量。
    /// 这里为模板生成只含静态字段与静态方法的同名类型，并登记到 <see cref="LocalManager.ClassVar"/>，
    /// 让类名的静态访问和普通类一样解析；特化类型随后复用外壳的静态字段，实现跨特化共享。
    /// 静态成员签名或方法体引用类型参数时（无法在不特化的前提下编译）不生成外壳，退回旧行为。
    /// </remarks>
    private void TryDefineGenericStaticShell(ClassInit node, LocalManager local)
    {
        var template = node.GetTypeTemplate();
        var className = template.ClassName;

        // 没有静态成员就不生成外壳：否则同名非泛型类型会抢占类名解析，
        // 使 Box<T> 这类只有实例方法的泛型类在 'Box(...)' 调用时找不到实例方法。
        if (template.StaticVariates.Count == 0)
        {
            return;
        }

        if (local.ClassVar.ContainsKey(className))
        {
            return;
        }

        if (!GenericStaticMembersAreTypeParameterFree(template))
        {
            return;
        }

        try
        {
            var shellTemplate = new TypeTemplate(
                className,
                new Dictionary<ClassMemberId, LangExpression>(),
                template.StaticVariates,
                null,
                false,
                null,
                null,
                false,
                false,
                null,
                null,
                template.Position);
            var shellInit = ClassInitRuntimeExtensions.CreateForTemplate(shellTemplate);
            shellInit.Accept(this);
        }
        catch (Exception)
        {
            // 外壳只是解析入口；生成失败时撤销登记，让静态成员仍按原路径（经特化类型）处理。
            local.ClassVar.Remove(className);
        }
    }

    /// <summary>
    /// 判断泛型类的静态成员签名是否完全不含类型参数。
    /// </summary>
    private static bool GenericStaticMembersAreTypeParameterFree(TypeTemplate template)
    {
        if (template.GenericParameters is not { Count: > 0 } genericParameters)
        {
            return true;
        }

        var parameterNames = genericParameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);

        bool ReferencesTypeParameter(string? annotation)
        {
            if (string.IsNullOrWhiteSpace(annotation))
            {
                return false;
            }

            var tokens = annotation.Split(
                ['<', '>', ',', '?', '[', ']', '(', ')', '.', ' ', '\t'],
                StringSplitOptions.RemoveEmptyEntries);
            return tokens.Any(parameterNames.Contains);
        }

        foreach (var (memberId, memberExpr) in template.StaticVariates)
        {
            if (ReferencesTypeParameter(memberId.AssumptionType))
            {
                return false;
            }

            if (memberExpr is not FuncLangValue funcValue)
            {
                continue;
            }

            if (ReferencesTypeParameter(funcValue.Id?.AssumptionType))
            {
                return false;
            }

            if (funcValue.Ids is { } parameters &&
                parameters.Any(parameter => ReferencesTypeParameter(parameter.AssumptionType)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 访问 FuncInit 节点（编译器）
    /// </summary>
    public object? VisitFuncInit(FuncInit node)
    {

        // 验证 params 参数的合法性
        node.ValidateParamsParameter();

        // 生成器 / 泛型等提前返回路径也先完成规约绑定与声明合法性校验。
        node.GetFuncValue().EnsureContractsBound();

        // 应用装饰器（如果有）
        // 在 IL 模式下，我们需要在编译时应用装饰器
        // 策略：使用解释器执行装饰器函数，获取包装后的函数，然后编译包装后的函数
        var funcToCompile = node.GetFuncValue();
        if (funcToCompile.Decorators is { Count: > 0 })
        {
            // 需要一个 VariateManager 来执行装饰器
            // 从 LocalManager 的 Interpreter 获取 VariateManager
            if (local.Interpreter?.Manager is not null)
            {
                funcToCompile = FuncInitRuntimeExtensions.ApplyDecoratorsForCompiler(node.GetFuncValue(), local);
            }
            else
            {
                throw new CompilerException("IL 模式下应用装饰器需要解释器上下文", node.Position);
            }
        }

        // 参数/返回类型的推断已由 Compiler.Compile 在整棵程序上完成，
        // 结果通过 local.InferredFunctionParamTypes / InferredFunctionReturnTypes 提供。
        // 这里不再做逐函数推断：局部推断看不到调用点，且会清空共享的约束上下文。

        // 验证函数类型注解完整性（IL 模式要求）；同步生成器返回类型由编译器确定为 IlSyncGenerator
        var isSyncGenerator = ContainsYieldStatement(funcToCompile.BlockStatement);
        if (!isSyncGenerator)
        {
            node.ValidateTypeAnnotations(local);
        }

        // 获取方法的名称
        var methodName = funcToCompile.Id!.IdName;

        // 对于泛型函数，只注册定义，不生成IL
        // 泛型函数的代码生成会在实例化时由 GenericMethodSpecializer 处理
        if (funcToCompile.IsGeneric)
        {
            local.GenericFunctions[methodName] = funcToCompile;
            // 同时也需要注册到 DelegateVar，以便能够被识别为函数（虽然不能直接调用）
            // 但为了避免被当作普通函数调用（没有泛型参数），我们只在 GenericFunctions 中注册
            // FunctionCallExpression 会检查 GenericFunctions
            return null;
        }

        if (funcToCompile.Method is not null)
        {
            local.DelegateVar.Add(methodName, funcToCompile.Method);
            return null;
        }

        // 使用参数的类型注解来确定参数类型
        // 对于 params 参数，类型应该是数组类型（已经是 array<T>）
        var parameterTypes = funcToCompile.Ids!.Select(item =>
        {
            var resolved = item.Accept(new TypeInferenceVisitor(local));
            // 可空值类型形参用 object 承载 null 与已装箱的值；引用可空类型维持原表示。
            return resolved is null ? null : IlReturnTypeHelper.ResolveStorage(resolved, item.AssumptionType);
        }).ToArray();

        // 消费程序级推断得到的参数类型；显式注解与默认值始终优先。
        if (TypeInferenceConfig.Instance.EnableTypeInference &&
            local.InferredFunctionParamTypes.TryGetValue(methodName, out var inferredParameterTypes) &&
            inferredParameterTypes.Length == parameterTypes.Length)
        {
            for (var i = 0; i < parameterTypes.Length; i++)
            {
                var parameterId = funcToCompile.Ids![i];
                if (!string.IsNullOrEmpty(parameterId.AssumptionType) || parameterId.DefaultValue is not null)
                    continue;

                if (inferredParameterTypes[i] is { } inferredParameterType)
                    parameterTypes[i] = inferredParameterType;
            }
        }

        // 创建一个新的LocalManager实例，专门用于函数体的IL生成
        // 这样可以避免函数内部的局部变量与外部的局部变量冲突
        // 但需要保留DelegateVar、ClassVar等全局信息，以便函数内部可以调用其他函数
        var funcLocal = new LocalManager()
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            IsPersistedAssemblyMode = local.IsPersistedAssemblyMode,
            PersistedTypeBuilder = local.PersistedTypeBuilder,
            PersistedGlobalFields = local.PersistedGlobalFields,
            PersistedStaticMethods = local.PersistedStaticMethods,
            GenericSpecializations = local.GenericSpecializations,
            GenericClassSpecializations = local.GenericClassSpecializations,
            GenericClassConstructors = local.GenericClassConstructors,
            GenericClassInitializers = local.GenericClassInitializers,
            OwnBody = funcToCompile.BlockStatement
        };

        funcLocal.InheritLocalVarAnnotations(local);

        // 复制全局信息：委托、类、全局静态类、泛型函数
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

        foreach (var (key, value) in local.GenericClasses)
        {
            funcLocal.GenericClasses[key] = value;
        }

        // 模块别名也在函数体的独立 DynamicMethod 里可见：模块内 `import "./x" as m` 后，
        // 函数体里的 `m.member` 与顶层同口径按该模块自己的导出快照解析。
        foreach (var alias in local.ModuleAliases)
        {
            funcLocal.ModuleAliases.Add(alias);
        }

        foreach (var (alias, exports) in local.ModuleAliasExports)
        {
            funcLocal.ModuleAliasExports[alias] = exports;
        }

        // 先处理参数，将它们添加到funcLocal中，这样GetItemType才能正确推断返回类型
        for (var i = 0; i < funcToCompile.Ids!.Count; i++)
        {
            var id = funcToCompile.Ids[i];
            if (id.IdName == "_") continue; // `_` 形参是弃元，不建立绑定也不参与推断
            var paramType = parameterTypes[i];
            // 创建一个临时的LocalBuilder来表示参数
            // 注意：这里我们不能使用真正的LocalBuilder，因为还没有创建ILGenerator
            // 所以我们使用一个占位符，稍后会替换
            funcLocal.LocalVarTypes[id.IdName] = paramType!;
            var annotation = id.AssumptionType;
            if (!string.IsNullOrWhiteSpace(annotation))
            {
                var resolvedAnnotation = local.CurrentGenericTypeResolver?.ResolveAnnotation(annotation) ?? annotation;
                funcLocal.LocalVarAnnotations[id.IdName] = resolvedAnnotation;
                funcLocal.LogicalVarTypes[id.IdName] =
                    ResolveAnnotationTypeInfo(resolvedAnnotation, local) ??
                    ClrTypeLowering.FromClrType(paramType);
            }
            else
            {
                funcLocal.LogicalVarTypes[id.IdName] = ClrTypeLowering.FromClrType(paramType);
            }
        }

        // 优先使用显式声明的返回类型
        // 如果类型注解存在但OutputType返回null/object，则仍尝试推断（用于兼容性）
        var returnType = funcToCompile.Id?.Accept(new TypeInferenceVisitor(local));
        var hasExplicitReturnType = !string.IsNullOrEmpty(funcToCompile.Id?.AssumptionType);
        if (!hasExplicitReturnType &&
            TypeInferenceConfig.Instance.EnableTypeInference &&
            local.InferredFunctionReturnTypes.TryGetValue(methodName, out var inferredReturnType))
        {
            // 程序级推断合并了所有 return 分支，比 GetItemType 只看第一个 return 更准确。
            returnType = inferredReturnType;
        }
        else if (returnType is null || returnType == typeof(object))
        {
            // 如果OutputType无法解析，尝试从函数体推断
            returnType = FuncLangValue.GetItemType(funcToCompile.BlockStatement, funcLocal);
        }

        // int? / bool? 等可空值类型返回没有 CLR 载体，改用 object 承载 null，
        // 否则 return null 会在返回路径对空引用 unbox.any 而抛 NRE。
        returnType = IlReturnTypeHelper.Resolve(funcToCompile.Id, returnType);

        // 同步生成器函数：返回 IlSyncGenerator（惰性状态机）
        if (isSyncGenerator)
        {
            returnType = typeof(IlSyncGenerator);
        }

        // 装饰器应用后的函数体是解释器里构造的 wrapper 闭包（自由变量不在当前
        // IL 作用域），直接编译会解析不到被装饰函数。这里改为生成转发委托：
        // 运行期按名字调用解释器管理器里已装饰好的函数。
        // 装饰器可以改变返回值类型（例如 int -> string），因此非 void 转发委托统一返回 object。
        if (node.GetFuncValue().Decorators is { Count: > 0 })
        {
            var forwarderReturnType = returnType == typeof(void) ? typeof(void) : typeof(object);
            var forwarder = new DynamicMethod(
                methodName,
                forwarderReturnType,
                parameterTypes!,
                true);

            var forwarderIl = forwarder.GetILGenerator();
            forwarderIl.Emit(OpCodes.Ldstr, methodName);
            forwarderIl.Emit(OpCodes.Ldc_I4, parameterTypes!.Length);
            forwarderIl.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < parameterTypes.Length; index++)
            {
                forwarderIl.Emit(OpCodes.Dup);
                forwarderIl.Emit(OpCodes.Ldc_I4, index);
                forwarderIl.Emit(OpCodes.Ldarg, index);
                var parameterType = parameterTypes[index]!;
                if (parameterType.IsValueType)
                {
                    forwarderIl.Emit(OpCodes.Box, parameterType);
                }

                forwarderIl.Emit(OpCodes.Stelem_Ref);
            }

            forwarderIl.Emit(OpCodes.Call,
                typeof(IlRuntimeFunctions).GetMethod(nameof(IlRuntimeFunctions.InvokeByName))!);

            if (forwarderReturnType == typeof(void))
            {
                forwarderIl.Emit(OpCodes.Pop);
            }

            forwarderIl.Emit(OpCodes.Ret);

            var forwarderKey = methodName;
            if (funcToCompile.Ids is not null)
            {
                forwarderKey = $"{methodName}${string.Join("_", parameterTypes.Select(t => t!.Name))}";
            }

            RegisterFunctionBinding(local, forwarderKey, forwarder);
            if (funcToCompile.Ids is not null)
            {
                RegisterFunctionParameters(local, forwarderKey, funcToCompile.Ids);
            }

            RegisterCompiledFunctionReflection(forwarder, methodName, funcToCompile);

            return null;
        }

        // 嵌套具名函数引用外层局部变量/形参：独立 DynamicMethod 看不到这些绑定，
        // 函数体内会解析失败（R10）。与 lambda 一致改为闭包编译，并把委托绑定到
        // 当前局部槽位，调用点沿用已有的局部委托直调路径。
        if (!isSyncGenerator &&
            !local.IsTopLevelScope &&
            local.AsyncStateMachineGenerator is null &&
            TryEmitNamedFunctionClosure(ilGenerator, local, funcToCompile, methodName, parameterTypes))
        {
            return null;
        }

        // 【修复递归调用】在编译函数体之前，先将函数注册到 DelegateVar
        // 这样递归调用时就能找到自己的方法引用
        var delegateKey = methodName;
        if (funcToCompile.Ids is not null)
        {
            var paramTypeNames = string.Join("_", parameterTypes!.Select(t => t!.Name));
            delegateKey = $"{methodName}${paramTypeNames}";
        }

        // 定义新的方法（持久化模式下定义在 PersistedTypeBuilder 上作为 public static 方法）
        System.Reflection.MethodInfo compiledFuncMethod;
        ILGenerator methodIl;
        if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
        {
            var methodBuilder = local.PersistedTypeBuilder.DefineMethod(
                methodName,
                System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static,
                returnType,
                parameterTypes!);
            compiledFuncMethod = methodBuilder;
            methodIl = methodBuilder.GetILGenerator();
            local.PersistedStaticMethods[delegateKey] = methodBuilder;
        }
        else
        {
            var dynamicMethod = new DynamicMethod(
                methodName,
                returnType,
                parameterTypes!,
                true
            );
            IlDebugMap.Current?.RegisterMethod(dynamicMethod);
            compiledFuncMethod = dynamicMethod;
            methodIl = dynamicMethod.GetILGenerator();
        }

        // 先注册到 local.DelegateVar（外部作用域）
        RegisterFunctionBinding(local, delegateKey, compiledFuncMethod);

        // 登记函数反射元数据：IL 模式把函数当值传给 GetFunctionInfo 时按 MethodInfo 还原名称/形参。
        RegisterCompiledFunctionReflection(compiledFuncMethod, methodName, funcToCompile);

        // 同时注册到 funcLocal.DelegateVar（函数内部作用域），支持递归调用
        funcLocal.DelegateVar.TryAdd(delegateKey, compiledFuncMethod);

        // 对于泛型函数，也需要注册基础版本
        if (funcToCompile.IsGeneric)
        {
            RegisterFunctionBinding(local, methodName, compiledFuncMethod);
            funcLocal.DelegateVar.TryAdd(methodName, compiledFuncMethod);
            local.GenericFunctions[methodName] = funcToCompile;
        }

        // 清空funcLocal
        funcLocal.LocalVar.Clear();

        if (isSyncGenerator)
        {
            for (var i = 0; i < funcToCompile.Ids!.Count; i++)
            {
                var id = funcToCompile.Ids[i];
                if (id.IdName == "_") continue; // `_` 形参是弃元，不建立局部变量
                var paramType = parameterTypes[i];
                var localVar = methodIl.DeclareLocal(paramType!);
                funcLocal.AddLocalVar(id.IdName, localVar);
                methodIl.Emit(OpCodes.Ldarg, i);
                methodIl.Emit(OpCodes.Stloc, localVar);
            }

            funcToCompile.GenerateSyncGeneratorMethodBody(methodIl, funcLocal);

            if (funcToCompile.Ids is not null)
            {
                RegisterFunctionParameters(local, delegateKey, funcToCompile.Ids);
            }

            return null;
        }

        // 处理参数：注册到 ArgumentIndices，不生成 IL 副本；`_` 形参是弃元，不注册。
        for (var i = 0; i < funcToCompile.Ids!.Count; i++)
        {
            var id = funcToCompile.Ids[i];
            if (id.IdName == "_") continue;
            // 记录参数索引
            funcLocal.ArgumentIndices[id.IdName] = i;
        }

        // 可删除的形参在函数入口视为有效；后续赋值与删除会更新标志位。
        foreach (var argumentName in funcLocal.ArgumentIndices.Keys)
        {
            funcLocal.EmitMarkDeletionFlagValid(methodIl, argumentName);
        }

        // 为支持defer，使用try-finally包装函数体
        // 声明返回值局部变量（如果需要）
        funcLocal.ReturnTypeAnnotation = funcToCompile.Id?.AssumptionType?.Trim();
        if (returnType != typeof(void))
        {
            funcLocal.ReturnValueLocal = methodIl.DeclareLocal(returnType);
        }

        // 创建函数结束标签
        var endLabel = methodIl.DefineLabel();
        funcLocal.ReturnLabel = endLabel;

        // 规约入口检查：快照规约引用的标量形参，在进入函数体前检查 requires。
        funcToCompile.EnsureContractsBound();
        var functionContract = funcToCompile.Contract;
        var ownerContract = funcToCompile.OwnerContract;
        Dictionary<int, LocalBuilder>? contractSnapshots = null;
        Action<ILGenerator>? contractLoadThis = null;
        Func<string, FieldInfo?>? contractResolveField = null;
        if (functionContract is not null || ownerContract is not null)
        {
            if (ownerContract is not null || functionContract is { HasImplicitThis: true })
            {
                contractLoadThis = il => il.Emit(OpCodes.Ldarg_0);
                contractResolveField = name =>
                    funcLocal.FieldVar.TryGetValue(name, out var field) ? field : null;
            }

            if (functionContract is not null)
            {
                contractSnapshots = Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitParameterSnapshots(
                    methodIl, functionContract,
                    index => il => il.Emit(OpCodes.Ldarg, index));
            }

            Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitEntryChecks(
                methodIl, functionContract, ownerContract, contractSnapshots,
                contractLoadThis, contractResolveField,
                isConstructor: functionContract?.IsConstructor ?? false);
        }

        // 开始 try-finally 块
        methodIl.BeginExceptionBlock();
        // 纯计算函数（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
        var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(funcToCompile.BlockStatement)
            ? LangErrorBridge.EmitBeginFunctionScope(methodIl,
                funcToCompile.Id?.IdName ?? methodName, funcToCompile.Position)
            : LangErrorBridge.EmitBeginFunctionScope(methodIl);

        // --perf 时在函数入口记录一次函数级采样（退出在 finally 中配对，异常路径也会执行）。
        if (Old8Lang.Compiler.IlCompilerOptions.FunctionProfilingEnabled)
        {
            methodIl.Emit(OpCodes.Ldstr, methodName);
            methodIl.Emit(OpCodes.Call,
                typeof(Old8Lang.Compiler.IlFunctionProfiler).GetMethod(nameof(Old8Lang.Compiler.IlFunctionProfiler.Enter))!);
        }

        // 生成方法体的 IL 代码
        funcLocal.CatchAssignedVariables.UnionWith(CatchAssignmentScanner.Collect(funcToCompile.BlockStatement));
        funcToCompile.BlockStatement.Accept(new CompilerVisitor(methodIl, funcLocal));

        // 检查函数体的最后一个语句是否是 ReturnStatement
        var lastStatement = funcToCompile.BlockStatement.Count > 0
            ? funcToCompile.BlockStatement[^1]
            : null;

        // 如果最后一个语句不是 ReturnStatement，提供默认返回值
        if (lastStatement is not ReturnStatement)
        {
            if (returnType != typeof(void))
            {
                // 为有返回值的函数提供默认值并存储到ReturnValueLocal
                if (returnType.IsValueType)
                {
                    if (returnType == typeof(int))
                    {
                        methodIl.Emit(OpCodes.Ldc_I4_0);
                    }
                    else if (returnType == typeof(double))
                    {
                        methodIl.Emit(OpCodes.Ldc_R8, 0.0);
                    }
                    else if (returnType == typeof(bool))
                    {
                        methodIl.Emit(OpCodes.Ldc_I4_0);
                    }
                    else
                    {
                        var defaultLocal = methodIl.DeclareLocal(returnType);
                        methodIl.Emit(OpCodes.Ldloca, defaultLocal);
                        methodIl.Emit(OpCodes.Initobj, returnType);
                        methodIl.Emit(OpCodes.Ldloc, defaultLocal);
                    }
                }
                else
                {
                    methodIl.Emit(OpCodes.Ldnull);
                }

                methodIl.Emit(OpCodes.Stloc, funcLocal.ReturnValueLocal!);
            }

            methodIl.Emit(OpCodes.Leave, endLabel);
        }

        // Finally 块：执行 defer 语句
        methodIl.BeginFinallyBlock();
        funcLocal.IsInFinallyBlock = true;
        funcLocal.GenerateDeferIL(methodIl);
        funcLocal.IsInFinallyBlock = false;
        LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);

        // 与入口的 Enter 配对：正常返回与异常展开都会经过 finally。
        if (Old8Lang.Compiler.IlCompilerOptions.FunctionProfilingEnabled)
        {
            methodIl.Emit(OpCodes.Call,
                typeof(Old8Lang.Compiler.IlFunctionProfiler).GetMethod(nameof(Old8Lang.Compiler.IlFunctionProfiler.Exit))!);
        }

        methodIl.EndExceptionBlock();

        // 标记函数结束位置
        methodIl.MarkLabel(endLabel);

        // 规约出口检查：所有正常返回与 finally 完成后、加载返回值前检查 ensures / 类型不变量。
        if (functionContract is not null || ownerContract is not null)
        {
            Action<ILGenerator>? loadResult = functionContract is { HasResultValue: true } && funcLocal.ReturnValueLocal is not null
                ? il => Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitLoadLocalScalar(
                    il, funcLocal.ReturnValueLocal, functionContract.ReturnKind)
                : null;
            Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitExitChecks(
                methodIl, functionContract, ownerContract, contractSnapshots,
                loadResult, contractLoadThis, contractResolveField);
        }

        // 加载返回值并返回
        if (returnType != typeof(void))
        {
            methodIl.Emit(OpCodes.Ldloc, funcLocal.ReturnValueLocal!);
        }

        methodIl.Emit(OpCodes.Ret);

        // 注意：函数已经在编译函数体之前注册到 DelegateVar（第160-181行）
        // 这里只需要存储函数的参数列表信息，用于支持默认参数
        if (funcToCompile.Ids is not null)
        {
            RegisterFunctionParameters(local, delegateKey, funcToCompile.Ids);

            // 对于泛型函数，也存储基础版本的参数信息
            if (funcToCompile.IsGeneric)
            {
                RegisterFunctionParameters(local, methodName, funcToCompile.Ids);
            }
        }
    
    
        return null;
    }

    /// <summary>
    /// 嵌套具名函数引用外层局部变量/形参时，按闭包编译并把委托绑定到当前局部槽位。
    /// 返回 false 时保持原来的独立 DynamicMethod 路径（顶层函数、无外层引用）。
    /// 递归的嵌套函数若同时引用外层绑定，会先登记自身委托槽位再收集捕获。
    /// </summary>
    private bool TryEmitNamedFunctionClosure(
        ILGenerator ilGenerator,
        LocalManager local,
        FuncLangValue func,
        string methodName,
        Type?[] parameterTypes)
    {
        if (func.Ids is null)
        {
            return false;
        }

        var selfReferencing = GlobalVariableAnalysis.ReferencesName(func.BlockStatement, methodName);

        var freeNames = GlobalVariableAnalysis.CollectFreeNames(func);

        // 自身名字不是外层绑定：能否解析成递归调用取决于闭包槽位，不参与「是否捕获外层」判断。
        var outerFreeNames = selfReferencing
            ? freeNames.Where(name => name != methodName).ToHashSet(StringComparer.Ordinal)
            : freeNames;
        var capturesOuterBinding = outerFreeNames.Any(name =>
            name != "this" &&
            (local.LocalVar.ContainsKey(name) ||
             local.ArgumentIndices.ContainsKey(name) ||
             local.CapturedLocals.ContainsKey(name) ||
             local.SharedCapturedLocals.ContainsKey(name)));

        // 类方法体（MethodBuilder，位于动态程序集模块）中声明具名函数时，独立
        // DynamicMethod 属于另一个模块：调用点 Call 以及 this 字段/方法引用都无法
        // 导入 token（"Unable to import a global method or field from a different module"）。
        // 与 lambda 一致改为闭包编译，经局部委托调用；引用 this 时一并捕获。
        // 已经是 DynamicMethod 的外层作用域（顶层函数、lambda）保持原直调路径，
        // 但引用 this 时独立 DynamicMethod 同样解析不到实例，也改走闭包。
        var requiresClosure = local.InClassEnv is not null &&
                              (!local.IsInDynamicMethod ||
                               GlobalVariableAnalysis.ReferencesThis(func.BlockStatement));

        // 块内声明会先于同块赋值语句编译（GenerateImportIl 提升），此刻外层局部还不在
        // LocalVar 里。对「本函数稍后会赋值」的名字先建共享捕获单元，后续赋值语句
        // （EmitDefaultSetValueToIl 优先写共享单元）与闭包读写同一份存储（R10）。
        var preparedPendingCapture = PreparePendingCaptureCells(ilGenerator, local, outerFreeNames);

        if (!capturesOuterBinding && !preparedPendingCapture && !requiresClosure)
        {
            // 没有外层引用（含仅自递归）时保持独立 DynamicMethod 路径。
            return false;
        }

        if (selfReferencing)
        {
            // 递归的嵌套具名函数要在捕获分析之前先登记自身委托槽位（object[1] 单元）：
            // 闭包体里的自调用从该单元取出委托动态调用，闭包创建后再把委托写回单元。
            // 否则自调用会让名字解析不到外层绑定，捕获分析在记录其它外层变量前中断。
            RegisterRecursiveSelfSlot(ilGenerator, local, methodName);
        }

        var closureMethod = func.EmitLambdaClosure(ilGenerator, local, methodName);
        EmitAssignDelegateToLocalSlot(methodName);

        local.LocalVarTypes[methodName] = typeof(Delegate);

        // 与 lambda 赋值一致：登记委托签名供调用点直调；不同路径返回类型不一致时汇合为 object。
        var delegateReturnType = closureMethod.ReturnType;
        if (local.LocalDelegateReturnTypes.TryGetValue(methodName, out var previousReturnType) &&
            previousReturnType != delegateReturnType)
        {
            delegateReturnType = typeof(object);
        }
        local.LocalDelegateReturnTypes[methodName] = delegateReturnType;

        var closureParameterTypes = parameterTypes.Select(type => type ?? typeof(object)).ToArray();
        if (closureMethod is MethodInfo closureMethodInfo)
        {
            // 显示类/持久化方法的真实形参可能比调用点推断更保守，按实际签名登记；
            // DynamicMethod 不支持读取形参信息，沿用 VisitFuncInit 推断的类型。
            try
            {
                closureParameterTypes = closureMethodInfo.GetParameters()
                    .Select(parameter => parameter.ParameterType)
                    .ToArray();
            }
            catch (NotSupportedException)
            {
            }
        }

        if (closureParameterTypes.Length <= 16 &&
            !closureParameterTypes.Any(static type => type.IsByRef || type.IsPointer) &&
            !closureMethod.ReturnType.IsByRef)
        {
            local.LocalDelegateTypes[methodName] =
                System.Linq.Expressions.Expression.GetDelegateType([.. closureParameterTypes, closureMethod.ReturnType]);
        }
        else
        {
            local.LocalDelegateTypes.Remove(methodName);
        }

        local.FuncParameters[methodName] = func.Ids;
        return true;
    }

    /// <summary>
    /// 递归的嵌套具名函数：在创建闭包前先登记自身名字的共享捕获单元（<c>object[1]</c>）。
    /// 闭包体按捕获槽位解析自调用，闭包创建后由 <c>EmitAssignDelegateToLocalSlot</c>
    /// 把委托写回同一单元（先建单元、后写委托，形成「先登记后收集」的两趟绑定）。
    /// 同时登记一个同名的 Delegate 局部槽位，让外层作用域里的后续调用按函数值解析。
    /// </summary>
    private static void RegisterRecursiveSelfSlot(ILGenerator ilGenerator, LocalManager local, string methodName)
    {
        if (!local.TryGetSharedCapturedLocal(methodName, out _))
        {
            var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, cellLocal);
            local.SharedCapturedLocals[methodName] = new SharedCapturedLocal(cellLocal, typeof(Delegate));
        }

        if (!local.LocalVar.ContainsKey(methodName))
        {
            local.AddLocalVar(methodName, ilGenerator.DeclareLocal(typeof(Delegate)));
        }
    }

    /// <summary>
    /// 为「本函数稍后会赋值、此刻尚未建立」的外层局部预建共享捕获单元（<c>object[1]</c>）。
    /// 只在名字属于当前函数体赋值集合（<see cref="LocalManager.OwnBody"/>）时预建；
    /// 返回是否至少预建了一个单元。
    /// </summary>
    private static bool PreparePendingCaptureCells(
        ILGenerator ilGenerator,
        LocalManager local,
        HashSet<string> freeNames)
    {
        var assignedLocals = local.OwnBody is { } ownBody
            ? GlobalVariableAnalysis.CollectAssignedLocalNames(ownBody)
            : null;
        if (assignedLocals is { Count: 0 } && local.LocalVarTypes.Count == 0)
        {
            return false;
        }

        var prepared = false;
        foreach (var name in freeNames)
        {
            if (name == "this" ||
                local.LocalVar.ContainsKey(name) ||
                local.ArgumentIndices.ContainsKey(name) ||
                local.CapturedLocals.ContainsKey(name) ||
                local.SharedCapturedLocals.ContainsKey(name) ||
                local.HasLocalBinding(name))
            {
                continue;
            }

            if (local.Globals is { } globals &&
                (globals.IsSlotScoped(name) || globals.IsGlobalScoped(name)))
            {
                continue;
            }

            var willBeLocal = assignedLocals is null
                ? local.LocalVarTypes.ContainsKey(name)
                : assignedLocals.Contains(name);
            if (!willBeLocal)
            {
                continue;
            }

            var cellType = local.LocalVarTypes.TryGetValue(name, out var knownType) && knownType is not null
                ? knownType
                : typeof(object);
            var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, cellLocal);
            local.SharedCapturedLocals[name] = new SharedCapturedLocal(cellLocal, cellType);
            prepared = true;
        }

        return prepared;
    }


    /// <summary>
    /// 把 `class C with M` / `implements I` 的 mixin/接口默认成员并入类模板，
    /// 供 IL 生成字段/方法。类自身成员优先；mixin 的解析顺序与解释器一致：
    /// 自身成员 &gt; `with` 列表中靠后的 mixin &gt; 靠前的 mixin &gt; `extends` 的父 mixin（递归），
    /// 因此按优先级从高到低遍历，先登记者胜出。
    /// </summary>
    /// <returns>
    /// mixin 静态数据字段名 → 声明它的 mixin 类名（连同成员信息）。这些字段不复制进本类模板：
    /// 裸名与限定名 <c>MixinName.field</c> 必须共享同一份类级存储，因此由调用方把
    /// <see cref="LocalManager.FieldVar"/> 重定向到声明 mixin 的静态字段（见 <c>VisitClassInit</c>）。
    /// </returns>
    private static Dictionary<string, (ClassMemberId MemberId, LangExpression Value, string OwnerName)>
        MergeMixinMembers(ClassInit node, LocalManager local)
    {
        var mixinStaticFields = new Dictionary<string, (ClassMemberId, LangExpression, string)>(StringComparer.Ordinal);

        var template = node.GetTypeTemplate();
        if (template.IsMixin)
        {
            // mixin 类型自身的方法体也可能裸名读写父 mixin 的静态字段（`mixin Q extends P`）。
            // 自身静态成员已在模板里，这里只登记父链静态数据字段的归属，不并入父 mixin 的其它成员。
            if (local.Interpreter?.Manager is { } mixinManager)
            {
                var visitedMixins = new HashSet<string>(StringComparer.Ordinal) { template.ClassName };
                CollectParentMixins(template);

                void CollectParentMixins(TypeTemplate source)
                {
                    void MergeParent(string name)
                    {
                        if (mixinManager.GetAny(new LangId(name)) is not TypeTemplate parent ||
                            !visitedMixins.Add(parent.ClassName))
                        {
                            return;
                        }

                        foreach (var (memberId, memberValue) in parent.StaticVariates)
                        {
                            if (memberValue is FuncLangValue or MethodOverloadList or TypeTemplate)
                            {
                                continue;
                            }

                            if (template.StaticVariates.Keys.Any(existing => existing.IdName == memberId.IdName) ||
                                template.Variates.Keys.Any(existing => existing.IdName == memberId.IdName))
                            {
                                continue;
                            }

                            mixinStaticFields.TryAdd(memberId.IdName, (memberId, memberValue, parent.ClassName));
                        }

                        CollectParentMixins(parent);
                    }

                    // 优先级与类一致：`with` 列表靠后者优先，`extends` 的父 mixin 最低。
                    for (var i = source.MixinNames.Count - 1; i >= 0; i--)
                    {
                        MergeParent(source.MixinNames[i]);
                    }

                    if (source.ParentClassName is not null)
                    {
                        MergeParent(source.ParentClassName);
                    }
                }
            }

            return mixinStaticFields;
        }

        if (local.Interpreter?.Manager is not { } manager)
        {
            return mixinStaticFields;
        }

        var mergedNames = new HashSet<string>(StringComparer.Ordinal);

        void MergeMembers(TypeTemplate source, bool includeFields)
        {
            foreach (var (memberId, memberValue) in source.Variates)
            {
                // 接口中只有签名的方法声明没有实现体，不并入实现类（缺失即调用错误）。
                if (memberValue is FuncLangValue { IsDeclarationOnly: true })
                {
                    continue;
                }

                if (!includeFields && memberValue is not FuncLangValue && memberValue is not MethodOverloadList)
                {
                    continue;
                }

                if (template.Variates.Keys.Any(existing => existing.IdName == memberId.IdName))
                {
                    continue;
                }

                template.Variates[memberId] = memberValue;
            }

            foreach (var (memberId, memberValue) in source.StaticVariates)
            {
                if (template.StaticVariates.Keys.Any(existing => existing.IdName == memberId.IdName))
                {
                    continue;
                }

                // 静态数据字段属于声明它的 mixin 类型：不能在本类再复制一份存储，
                // 否则裸名写入只改本类副本，`MixinName.field` 仍读旧值（三模式不一致）。
                // 这里只登记归属，VisitClassInit 把它重定向到 mixin 的静态字段。
                if (memberValue is not FuncLangValue and not MethodOverloadList and not TypeTemplate)
                {
                    if (!mixinStaticFields.ContainsKey(memberId.IdName))
                    {
                        mixinStaticFields[memberId.IdName] = (memberId, memberValue, source.ClassName);
                    }

                    continue;
                }

                template.StaticVariates[memberId] = memberValue;
            }
        }

        TypeTemplate? ResolveTemplate(string name)
        {
            if (manager.GetAny(new LangId(name)) is TypeTemplate fromManager)
            {
                return fromManager;
            }

            if (local.PendingClassDeclarations.TryGetValue(name, out var pending) &&
                pending is ClassInit pendingInit)
            {
                return pendingInit.GetTypeTemplate();
            }

            return null;
        }

        void MergeTemplate(TypeTemplate source, bool includeFields)
        {
            if (!mergedNames.Add(source.ClassName))
            {
                return;
            }

            // 自身成员优先级最高。
            MergeMembers(source, includeFields);

            // `with A, B`：靠后的 B 覆盖靠前的 A，与解释器的后混入者优先一致。
            for (var i = source.MixinNames.Count - 1; i >= 0; i--)
            {
                if (ResolveTemplate(source.MixinNames[i]) is { } declaredMixin)
                {
                    MergeTemplate(declaredMixin, includeFields);
                }
            }

            // `extends` 的父 mixin 优先级最低（与解释器一致）。
            if (source.ParentClassName is not null &&
                ResolveTemplate(source.ParentClassName) is { } parentTemplate)
            {
                MergeTemplate(parentTemplate, includeFields);
            }
        }

        for (var i = template.MixinNames.Count - 1; i >= 0; i--)
        {
            if (ResolveTemplate(template.MixinNames[i]) is { } mixin)
            {
                MergeTemplate(mixin, includeFields: true);
            }
        }

        foreach (var interfaceName in template.ImplementsNames)
        {
            if (ResolveTemplate(interfaceName) is { } interfaceTemplate)
            {
                MergeTemplate(interfaceTemplate, includeFields: false);
            }
        }

        return mixinStaticFields;
    }

    /// <summary>
    /// 登记函数绑定。导入模块体内联时按解释器语义「后定义覆盖先定义」；
    /// 普通同文件重名保留首个绑定（重名错误由静态检查报告）。
    /// </summary>
    private static void RegisterFunctionBinding(LocalManager target, string key, MethodInfo method)
    {
        if (target.IsImportingModule)
            target.DelegateVar[key] = method;
        else
            target.DelegateVar.TryAdd(key, method);
    }

    /// <summary>
    /// 登记函数参数列表，覆盖规则与 <see cref="RegisterFunctionBinding"/> 一致。
    /// </summary>
    private static void RegisterFunctionParameters(LocalManager target, string key, List<LangId>? parameters)
    {
        if (parameters is null) return;
        if (target.IsImportingModule)
            target.FuncParameters[key] = parameters;
        else
            target.FuncParameters.TryAdd(key, parameters);
    }

    /// <summary>
    /// 访问 ImportStatement 节点（编译器）
    /// </summary>
    public object? VisitImportStatement(ImportStatement node)
    {

        string moduleName = node.ImportString;
        bool isDirectory = false;

        // 优先级 1: 标准库（Old8LangLib 和 Old8Lang.NetLib）
        // 在 IL 模式下，标准库由 C# 运行时提供，但我们需要验证其是否可用
        // 编译器始终由宿主创建的解释器驱动；没有解释器时使用共享空目录，绝不读取进程默认目录。
        var standardLibraries = local.Interpreter?.Manager.StandardLibraries ?? StandardLibraryCatalog.Empty;
        if (standardLibraries.IsStandardLibrary(moduleName))
        {
            if (standardLibraries.GetLibraryInfo(moduleName)?.InterpreterOnly == true)
            {
                throw new ModeUnsupportedError(node.Position, "IL", $"GUI 入口（模块 '{moduleName}'）");
            }

            // 验证标准库是否可用（程序集和类是否存在）
            if (!StandardLibraryLoader.ValidateStandardLibrary(moduleName, out var errorMessage, standardLibraries))
            {
                throw new ImportError(node.Position, moduleName,
                    $"编译时验证失败: {errorMessage}\n\n" +
                    "请确保标准库程序集已正确部署到运行时目录。");
            }

            if (!node.FromClause && StandardLibraryLoader.TryLoadStandardLibrary(
                    moduleName, new VariateManager { StandardLibraries = standardLibraries }, out var standardModule))
                local.GlobalStaticClasses[node.ModuleAlias ?? moduleName] = standardModule;
            else if (node.FromClause && StandardLibraryLoader.TryLoadStandardLibrary(
                         moduleName, new VariateManager { StandardLibraries = standardLibraries },
                         out var fromModule) && fromModule is UnifiedModule fromLibrary)
            {
                // import { F as G } from "Module"：把函数符号以别名登记，调用点按标准库函数发射
                foreach (var specifier in node.Specifiers)
                {
                    var symbol = fromLibrary.GetSymbol(specifier.Name)
                                 ?? throw new ImportError(node.Position, moduleName,
                                     $"模块 '{moduleName}' 中未找到符号 '{specifier.Name}'");
                    local.GlobalStaticClasses[specifier.Alias] = symbol;
                }
            }

            return null;
        }

        // 非顶层的模块别名导入（if/函数体里的 import "mod" as m）：顶层已在 Compiler 入口
        // 统一预登记；这里补上块内的同口径登记，否则别名成员访问会落到「变量未声明」。
        if (node.GetModuleAlias() is { } nestedAlias &&
            !local.ModuleAliases.Contains(nestedAlias) &&
            local.Interpreter is not null)
        {
            // 解释器按 manager.Path 解析相对模块路径；模块体内联期间它必须指向当前模块文件，
            // 否则模块目录与进程工作目录不同时（例如测试的临时目录）会报「无法导入模块」。
            var interpreterManager = local.Interpreter.Manager;
            var interpreterPath = interpreterManager.Path;
            interpreterManager.Path = local.FilePath;
            try
            {
                node.Accept(RuntimeVisitors.CreateInterpreter(interpreterManager));
            }
            finally
            {
                interpreterManager.Path = interpreterPath;
            }

            local.ModuleAliases.Add(nestedAlias);
        }

        // 使用 ModuleResolver 进行统一的模块解析
        var resolver = new ModuleResolver(standardLibraries);
        var resolution = resolver.ResolveModule(moduleName, local.FilePath);

        // 如果解析失败，抛出详细错误
        if (!resolution.IsSuccess)
        {
            throw new ImportError(node.Position, moduleName, resolution);
        }

        // 处理不同类型的模块
        string? resolvedPath = resolution.ResolvedPath;

        // 对于本地文件、第三方包和子模块，继续处理
        if (string.IsNullOrEmpty(resolvedPath))
        {
            // 这种情况不应该发生，因为 IsSuccess 为 false 时已经抛出异常
            throw new ImportError(node.Position, moduleName, "模块解析失败，但未提供详细信息");
        }

        // 获取绝对路径作为缓存键
        var moduleAbsolutePath = Path.GetFullPath(resolvedPath);

        // 循环导入：缓存块会沿 ImportStatement 互相展开，必须在进入前拦截。
        if (!local.ModuleImportStack.Add(moduleAbsolutePath))
        {
            throw new ImportError(node.Position, moduleName,
                $"检测到循环依赖：模块 '{moduleName}' 正在导入中");
        }

        // 别名导入只绑定别名对象、选择性导入只绑定列表内的名字（与解释器/VM 一致）：
        // 只有普通导入把模块顶层变量整体提升为导入方裸名。
        var isModuleAliasImport = node.GetModuleAlias() is not null;
        // 通配符 from（无符号列表）与普通导入一样提升模块全部导出。
        var isPlainImport = !isModuleAliasImport &&
                            (!node.FromClause || node.Specifiers.Count == 0);
        // 选择性导入只绑定列表内的符号，模块类不能以裸名泄漏；模块别名导入保持既有类表行为。
        var shouldHideModuleClasses = !isModuleAliasImport && node.FromClause && node.Specifiers.Count > 0;
        // 模块函数体可解析的导入变量名：普通导入不限，别名导入为空，选择性导入只含未改名的列表项。
        HashSet<string>? importedVariableFilter = isPlainImport
            ? null
            : isModuleAliasImport
                ? []
                : node.Specifiers.Where(s => s.Alias == s.Name)
                    .Select(s => s.Name)
                    .ToHashSet(StringComparer.Ordinal);

        try
        {
            // 检查模块缓存
            if (local.Interpreter?.ModuleCache.TryGetValue(moduleAbsolutePath, out var cachedBlock) == true)
            {
                // 使用缓存的模块
                var cachedOriginalPath = local.FilePath;
                local.FilePath = moduleAbsolutePath;
                // 缓存命中仍会重新发射模块内的声明（函数/类，GenerateImportIl 的 ImportStatements 部分），
                // 这些体里的模块变量必须按同一套「模块 + 变量名」隔离槽位解析，否则报「变量未声明」。
                var cachedModuleVariables = new HashSet<string>(StringComparer.Ordinal);
                foreach (var statement in cachedBlock.OtherStatements)
                {
                    CollectModuleAssignedNames(statement, cachedModuleVariables);
                }

                var cachedVariableMap = BuildModuleVariableMap(moduleAbsolutePath, cachedModuleVariables);
                var cachedPreviousModuleVariables = local.Globals?.ActiveModuleVariables;
                var cachedPreviousModuleImports = local.Globals?.ActiveModuleImports;
                if (local.Globals is not null)
                {
                    local.Globals.ActiveModuleVariables = cachedVariableMap;
                    // 缓存命中不再重放模块体，它自己 import 的变量沿用首次内联时记下的映射。
                    local.Globals.ActiveModuleImports = new Dictionary<string, string>(StringComparer.Ordinal);
                }

                try
                {
                    // 缓存命中：模块体已在首次导入时发射过，重复发射会让顶层副作用执行多次。
                    // 但仍会重发模块内的类声明，前向父链同样要先登记。
                    var cachedClassesBefore = new Dictionary<string, Type>(local.ClassVar, StringComparer.Ordinal);
                    var cachedGenericClassesBefore = new Dictionary<string, TypeTemplate>(local.GenericClasses, StringComparer.Ordinal);
                    RegisterForwardClassDeclarations(cachedBlock, local);
                    cachedBlock.GenerateImportIl(ilGenerator, local, includeBody: false);
                    // 别名/选择性导入不把模块类泄漏成导入方裸名；只有普通导入才提升。
                    if (shouldHideModuleClasses)
                    {
                        RestoreClassTable(cachedClassesBefore);
                        RestoreGenericClassTable(cachedGenericClassesBefore);
                    }
                }
                finally
                {
                    if (local.Globals is not null)
                    {
                        local.Globals.ActiveModuleVariables = cachedPreviousModuleVariables;
                        local.Globals.ActiveModuleImports = cachedPreviousModuleImports;
                    }

                    local.FilePath = cachedOriginalPath;
                }

                var cachedModuleExports =
                    local.FileModuleExports.TryGetValue(moduleAbsolutePath, out var cachedRegistered)
                        ? cachedRegistered
                        : null;
                RegisterFileModuleAliases(node, cachedModuleExports);
                RegisterModuleAliasExports(node, cachedModuleExports);
                PropagateModuleVariableSlots(cachedModuleExports, importedVariableFilter);
                return null;
            }

            // 执行导入并缓存
            var code = isDirectory ? Apis.FromDirectory(moduleAbsolutePath) : Apis.FromFile(moduleAbsolutePath);
            var importOriginalPath = local.FilePath;
            // 解释器上下文的 Manager.Path 也要指向模块文件：模块体内的嵌套别名导入会走解释器侧
            // 路径解析，保持空值会退化成「相对当前工作目录」，与解释器/VM 按模块自身目录解析不一致。
            var importOriginalManagerPath = local.Interpreter?.Manager.Path ?? "";
            local.FilePath = moduleAbsolutePath;
            if (local.Interpreter is not null)
            {
                local.Interpreter.Manager.Path = moduleAbsolutePath;
            }
            try
            {
                var block = local.Interpreter?.BuildModule(code, moduleAbsolutePath);

                // 缓存模块
                if (block is not null && local.Interpreter is not null)
                {
                    local.Interpreter.ModuleCache[moduleAbsolutePath] = block;
                }

                var wasImportingModule = local.IsImportingModule;
                local.IsImportingModule = true;
                // 模块体首次内联会把导出直接登记进当前 LocalManager。快照内联前后的差异，
                // 得到「这个模块自身导出了什么」；重复导入命中缓存时必须按这份快照解析别名，
                // 否则同名符号已被后导入的模块覆盖，别名会全部指向最后一个模块。
                var delegatesBefore = new Dictionary<string, MethodInfo>(local.DelegateVar, StringComparer.Ordinal);
                var parametersBefore = new Dictionary<string, List<LangId>>(local.FuncParameters, StringComparer.Ordinal);
                var classesBefore = new Dictionary<string, Type>(local.ClassVar, StringComparer.Ordinal);
                var genericFunctionsBefore = new Dictionary<string, FuncLangValue>(local.GenericFunctions, StringComparer.Ordinal);
                var genericClassesBefore = new Dictionary<string, TypeTemplate>(local.GenericClasses, StringComparer.Ordinal);
                var localsBefore = new HashSet<string>(local.LocalVar.Keys, StringComparer.Ordinal);
                // 模块顶层变量：内联前先算出名字集合，供「模块 + 变量名」隔离槽位使用。
                // 必须在编译模块体之前建立映射，模块体的赋值、函数体读取才会归到本模块槽位。
                var moduleAssignedNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (var statement in block?.OtherStatements ?? [])
                {
                    CollectModuleAssignedNames(statement, moduleAssignedNames);
                }

                var moduleVariableMap = BuildModuleVariableMap(moduleAbsolutePath, moduleAssignedNames);
                var previousModuleVariables = local.Globals?.ActiveModuleVariables;
                var previousModuleImports = local.Globals?.ActiveModuleImports;
                // 本模块 import 进来的模块变量：内联期间由内层导入逐个登记，
                // 内联结束后并入导出快照，供导入方的函数体绑定到提供方槽位。
                var moduleImports = new Dictionary<string, string>(StringComparer.Ordinal);
                if (local.Globals is not null)
                {
                    local.Globals.ActiveModuleVariables = moduleVariableMap;
                    local.Globals.ActiveModuleImports = moduleImports;
                }

                FileModuleExports freshExports;
                try
                {
                    // 模块函数在独立 DynamicMethod 中执行，只能通过全局槽位读取模块顶层变量；
                    // 入口程序的 GlobalVariableAnalysis 看不到被内联的模块块，必须先按模块补齐槽位。
                    if (block is not null)
                    {
                        MergeImportedModuleGlobals(block);
                    }

                    try
                    {
                        if (block is not null)
                        {
                            RegisterForwardClassDeclarations(block, local);
                        }

                        block?.GenerateImportIl(ilGenerator, local, includeBody: true);
                    }
                    finally
                    {
                        local.IsImportingModule = wasImportingModule;
                    }

                    freshExports = CaptureModuleExports(
                        delegatesBefore, parametersBefore, classesBefore, genericFunctionsBefore, genericClassesBefore);
                    // 别名/选择性导入只绑定别名/列表内符号：函数与泛型函数也不能以裸名泄漏进导入方，
                    // 否则模块内注入的 CaptureAsync 等私有辅助会覆盖导入方同名用户声明。
                    if (!isPlainImport)
                    {
                        RestoreDelegateTable(delegatesBefore);
                        RestoreFuncParameters(parametersBefore);
                        RestoreGenericFunctionTable(genericFunctionsBefore);
                    }
                    // 别名/选择性导入只绑定列表内的符号：模块类不能以裸名泄漏进导入方。
                    if (shouldHideModuleClasses)
                    {
                        RestoreClassTable(classesBefore);
                        RestoreGenericClassTable(genericClassesBefore);
                    }
                    // 契约（三模式一致）：普通 import "mod" 把模块顶层变量提升到导入方作用域
                    // （裸名可读、后导入者覆盖）；这里按模块另记一份值快照供选择性导入与别名使用，
                    // 并把提升到全局槽位的模块变量复制回导入方裸名绑定。
                    CaptureModuleVariables(freshExports, localsBefore, moduleAssignedNames, moduleVariableMap);
                    if (isPlainImport)
                    {
                        PromoteModuleVariables(freshExports);
                    }
                    // 该模块作用域里可读的模块变量（自己声明的优先，其次是自己 import 进来的）：
                    // 导入方的函数体要靠它把裸名绑定到提供方模块的槽位。
                    foreach (var (name, slotName) in moduleVariableMap)
                    {
                        freshExports.VariableSlots[name] = slotName;
                    }

                    foreach (var (name, slotName) in moduleImports)
                    {
                        freshExports.VariableSlots.TryAdd(name, slotName);
                    }

                    local.FileModuleExports[moduleAbsolutePath] = freshExports;
                }
                finally
                {
                    if (local.Globals is not null)
                    {
                        local.Globals.ActiveModuleVariables = previousModuleVariables;
                        local.Globals.ActiveModuleImports = previousModuleImports;
                    }
                }
            }
            finally
            {
                local.FilePath = importOriginalPath;
                if (local.Interpreter is not null)
                {
                    local.Interpreter.Manager.Path = importOriginalManagerPath;
                }
            }

            local.FileModuleExports.TryGetValue(moduleAbsolutePath, out var freshRegistered);
            RegisterFileModuleAliases(node, freshRegistered);
            RegisterModuleAliasExports(node, freshRegistered);
            PropagateModuleVariableSlots(freshRegistered, importedVariableFilter);

            return null;
        }
        finally
        {
            local.ModuleImportStack.Remove(moduleAbsolutePath);
        }
    }

    /// <summary>
    /// 判断选择性导入的符号是否由该模块导出：优先按模块自身的导出快照查，
    /// 没有快照时退回当前作用域里的同名登记。
    /// </summary>
    private bool HasModuleExport(string name, FileModuleExports? exports)
    {
        if (exports is not null)
        {
            var functionPrefix = $"{name}$";
            return exports.Delegates.Keys.Any(key =>
                       key == name || key.StartsWith(functionPrefix, StringComparison.Ordinal)) ||
                   exports.Classes.ContainsKey(name) ||
                   exports.GenericFunctions.ContainsKey(name) ||
                   exports.GenericClasses.ContainsKey(name) ||
                   exports.Variables.ContainsKey(name);
        }

        return local.DelegateVar.ContainsKey(name) ||
               local.ClassVar.ContainsKey(name) ||
               local.GenericFunctions.ContainsKey(name) ||
               local.GenericClasses.ContainsKey(name) ||
               local.LocalVar.ContainsKey(name) ||
               local.GlobalStaticClasses.ContainsKey(name) ||
               (local.Globals is { } globals && globals.IsSlot(name));
    }

    /// <summary>
    /// 为 <c>import { name as alias } from "./file.old8"</c> 登记文件模块别名。
    /// </summary>
    /// <remarks>
    /// 文件模块的 IL 编译把模块体内联进当前方法：函数、类、泛型与模块变量都直接登记在
    /// 当前 <see cref="LocalManager"/> 的同名键下。这里把这些条目复制到别名键，
    /// 让 <c>alias(...)</c> / <c>alias.member</c> 按普通名字解析，与解释器/VM 的别名导入一致。
    /// 标准库的别名导入已在上方按 <c>GlobalStaticClasses</c> 单独处理，不会走到这里。
    /// </remarks>
    private void RegisterFileModuleAliases(ImportStatement node, FileModuleExports? exports)
    {
        if (!node.FromClause || node.Specifiers.Count == 0)
        {
            return;
        }

        foreach (var specifier in node.Specifiers)
        {
            var name = specifier.Name;
            var alias = specifier.Alias;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(alias))
            {
                continue;
            }

            // 缺失符号与解释器/VM 同口径报 IMPORT_ERROR；此前 IL 静默跳过，程序继续执行。
            if (!HasModuleExport(name, exports))
            {
                throw new ImportError(node.Position, node.ImportString,
                    $"模块 '{node.ImportString}' 中未找到符号 '{name}'");
            }

            // 显式选择性导入按导入顺序覆盖既有绑定（与解释器/VM 的「后导入覆盖先导入」一致）。
            // 别名与原名相同的条目也要重新绑定：普通导入可能已被后导入模块的同名符号覆盖，
            // 只有显式导入本身才能把该模块的定义/值带进作用域。
            RegisterFunctionAlias(name, alias, exports);
            RegisterClassAlias(name, alias, exports);
            RegisterGenericAlias(name, alias, exports);
            RegisterVariableAlias(name, alias, exports);
            if (alias != name)
            {
                RegisterStaticClassAlias(name, alias);
            }
        }
    }

    /// <summary>
    /// 登记模块别名到该模块自身导出快照的映射，供 <c>alias.member</c> 按模块解析。
    /// </summary>
    private void RegisterModuleAliasExports(ImportStatement node, FileModuleExports? exports)
    {
        if (exports is null || node.GetModuleAlias() is not { } alias)
        {
            return;
        }

        local.ModuleAliasExports[alias] = exports;
    }

    /// <summary>
    /// 入口块编译前，先把排在函数/类声明之后的静态导入所提供模块变量登记到入口作用域。
    /// </summary>
    /// <remarks>
    /// 静态导入在 AST 里被提升进 <see cref="BlockStatement.ImportStatements"/>，但列表仍保留源码顺序：
    /// 函数声明写在 import 之前时，<c>GenerateImportIl</c> 会先编译函数体，此时
    /// <see cref="GlobalVariableScope.ActiveModuleImports"/> 尚未建立，函数体里的裸名读取
    /// 会报「变量未声明」（批次 51）。这里在编译任何语句之前按模块补齐槽位与映射，
    /// 只登记元数据、不内联模块体，模块体仍由后面的 ImportStatement 按原顺序发射。
    /// 导入在声明之前时映射已随导入建立，无需重复处理。
    /// </remarks>
    private void PreRegisterImportedModuleVariables(BlockStatement node)
    {
        if (local.Globals is not { ActiveModuleImports: not null } globals || local.Interpreter is not { } interpreter)
        {
            return;
        }

        var hasPriorDeclaration = false;
        foreach (var statement in node.ImportStatements)
        {
            if (statement is not ImportStatement import)
            {
                hasPriorDeclaration = true;
                continue;
            }

            if (hasPriorDeclaration)
            {
                PreRegisterImportedModuleVariables(import, globals, interpreter);
            }
        }
    }

    /// <summary>
    /// 解析单个导入并登记其模块变量的隔离槽位与入口/当前作用域映射（不发射模块体）。
    /// </summary>
    private void PreRegisterImportedModuleVariables(
        ImportStatement import,
        GlobalVariableScope globals,
        ILangInterpreter interpreter)
    {
        // 别名导入只绑定别名对象、选择性导入只绑定列出的符号：都没有提升裸名模块变量，
        // 预登记会让解释器/VM 报名称错误的程序在 IL 下被静默放行。
        HashSet<string>? exposedNames = null;
        if (import.GetModuleAlias() is not null)
        {
            return;
        }

        if (import.FromClause)
        {
            // 只处理不带改名的选择性导入：改名后的裸名是导入方的副本，不能绑定模块存储。
            exposedNames = new HashSet<string>(
                import.Specifiers.Where(specifier => specifier.Name == specifier.Alias).Select(s => s.Name),
                StringComparer.Ordinal);
            if (exposedNames.Count == 0)
            {
                return;
            }
        }

        var standardLibraries = interpreter.Manager.StandardLibraries;
        if (standardLibraries.IsStandardLibrary(import.ImportString))
        {
            return;
        }

        ModuleResolutionResult resolution;
        try
        {
            resolution = new ModuleResolver(standardLibraries).ResolveModule(import.ImportString, local.FilePath);
        }
        catch
        {
            // 真正的 ImportStatement 编译会按原口径报告解析错误。
            return;
        }

        if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
        {
            return;
        }

        var moduleAbsolutePath = Path.GetFullPath(resolution.ResolvedPath);
        if (local.FileModuleExports.TryGetValue(moduleAbsolutePath, out var knownExports))
        {
            RegisterPreRegisteredVariableSlots(globals, knownExports.VariableSlots, exposedNames);
            return;
        }

        BlockStatement? block;
        try
        {
            var isDirectory = Directory.Exists(moduleAbsolutePath);
            var code = isDirectory ? Apis.FromDirectory(moduleAbsolutePath) : Apis.FromFile(moduleAbsolutePath);
            block = interpreter.BuildModule(code, moduleAbsolutePath);
        }
        catch
        {
            // 解析失败由真正的导入环节报错，这里只放弃预登记。
            return;
        }

        if (block is null)
        {
            return;
        }

        var moduleAssignedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in block.OtherStatements)
        {
            CollectModuleAssignedNames(statement, moduleAssignedNames);
        }

        var moduleVariableMap = BuildModuleVariableMap(moduleAbsolutePath, moduleAssignedNames);
        var previousModuleVariables = globals.ActiveModuleVariables;
        var previousModuleImports = globals.ActiveModuleImports;
        var previousPath = local.FilePath;
        globals.ActiveModuleVariables = moduleVariableMap;
        globals.ActiveModuleImports = new Dictionary<string, string>(StringComparer.Ordinal);
        local.FilePath = moduleAbsolutePath;
        try
        {
            // 与导入内联时同口径：模块函数体引用的顶层变量提升为模块隔离槽位。
            MergeImportedModuleGlobals(block);
        }
        finally
        {
            globals.ActiveModuleVariables = previousModuleVariables;
            globals.ActiveModuleImports = previousModuleImports;
            local.FilePath = previousPath;
        }

        RegisterPreRegisteredVariableSlots(globals, moduleVariableMap, exposedNames);
    }

    /// <summary>把预登记的模块变量映射并入当前作用域；后导入者覆盖先导入者。</summary>
    private static void RegisterPreRegisteredVariableSlots(
        GlobalVariableScope globals,
        IReadOnlyDictionary<string, string> variableSlots,
        HashSet<string>? exposedNames)
    {
        if (globals.ActiveModuleImports is not { } imports)
        {
            return;
        }

        foreach (var (name, slotName) in variableSlots)
        {
            if (name.Length == 0 || name[0] == '\u0001' || !globals.IsSlot(slotName))
            {
                continue;
            }

            if (exposedNames is not null && !exposedNames.Contains(name))
            {
                continue;
            }

            imports[name] = slotName;
        }
    }

    /// <summary>
    /// 把刚导入模块的模块变量并入「当前模块 import 进来的变量」映射。
    /// </summary>
    /// <remarks>
    /// 嵌套导入（A 导入 B，A 的导出函数读 B 的模块变量）时，B 的变量落在 B 自己的隔离槽位上。
    /// A 的函数体编译进独立 <c>DynamicMethod</c>，看不到内联时建立的裸名局部槽，
    /// 只能按本映射把裸名解析到 B 的槽位（同一份存储）。后导入者覆盖先导入者，
    /// 模块自己的声明优先级由 <see cref="GlobalVariableScope.ResolveSlotName"/> 保证；
    /// 入口作用域也带本映射（批次 50），入口函数体才能读到导入提升的模块变量。
    /// <paramref name="onlyNames"/> 非空时只传播其中的名字（选择性导入只含未改名的列表项）。
    /// </remarks>
    private void PropagateModuleVariableSlots(FileModuleExports? exports, HashSet<string>? onlyNames)
    {
        if (exports is null || local.Globals is not { } globals || globals.ActiveModuleImports is not { } imports)
        {
            return;
        }

        foreach (var (name, slotName) in exports.VariableSlots)
        {
            if (name.Length == 0 || name[0] == '\u0001' || !globals.IsSlot(slotName))
            {
                continue;
            }

            if (onlyNames is not null && !onlyNames.Contains(name))
            {
                continue;
            }

            imports[name] = slotName;
        }
    }

    /// <summary>
    /// 计算模块内联前后各符号表的差异，得到该模块自身的导出快照。
    /// </summary>
    private FileModuleExports CaptureModuleExports(
        Dictionary<string, MethodInfo> delegatesBefore,
        Dictionary<string, List<LangId>> parametersBefore,
        Dictionary<string, Type> classesBefore,
        Dictionary<string, FuncLangValue> genericFunctionsBefore,
        Dictionary<string, TypeTemplate> genericClassesBefore)
    {
        var exports = new FileModuleExports();
        foreach (var (key, method) in local.DelegateVar)
        {
            if (!delegatesBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, method))
            {
                exports.Delegates[key] = method;
            }
        }

        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (exports.Delegates.ContainsKey(key) ||
                (!parametersBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, parameters)))
            {
                exports.Parameters[key] = parameters;
            }
        }

        foreach (var (key, type) in local.ClassVar)
        {
            if (!classesBefore.TryGetValue(key, out var previous) || previous != type)
            {
                exports.Classes[key] = type;
            }
        }

        foreach (var (key, function) in local.GenericFunctions)
        {
            if (!genericFunctionsBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, function))
            {
                exports.GenericFunctions[key] = function;
            }
        }

        foreach (var (key, template) in local.GenericClasses)
        {
            if (!genericClassesBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, template))
            {
                exports.GenericClasses[key] = template;
            }
        }

        return exports;
    }

    /// <summary>
    /// 为模块顶层变量建立「导入那一刻的值快照」，登记进该模块的导出表（不改动裸名绑定）。
    /// </summary>
    /// <remarks>
    /// 契约（三模式一致）：普通 <c>import "mod"</c> 与解释器/VM 一样把模块顶层变量提升到
    /// 导入方作用域，裸名直接可读。IL 把模块体内联进同一方法，后导入模块的同名赋值会复写
    /// 同一个局部槽位；按模块另存一份值快照，<c>alias.member</c> 与选择性导入才能取回
    /// 「本模块」的值（与解释器模块对象的符号快照一致）。
    /// </remarks>
    private void CaptureModuleVariables(
        FileModuleExports exports,
        HashSet<string> localsBefore,
        HashSet<string> moduleAssignedNames,
        IReadOnlyDictionary<string, string> moduleVariableMap)
    {
        var candidates = new HashSet<string>(moduleAssignedNames, StringComparer.Ordinal);
        foreach (var name in local.LocalVar.Keys)
        {
            if (!localsBefore.Contains(name))
            {
                candidates.Add(name);
            }
        }

        foreach (var name in candidates)
        {
            if (name.Length == 0 || name[0] == '\u0001')
            {
                continue;
            }

            // 模块隔离槽位才是模块顶层变量的真实存储。导入方可能残留同名裸名局部变量
            // （上一个模块提升过来的），必须先取槽位快照，否则会把导入方的旧值当成模块导出值。
            if (local.Globals is { } globals && moduleVariableMap.TryGetValue(name, out var slotName) &&
                globals.IsSlot(slotName))
            {
                var slotType = globals.GetType(slotName);
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                    ilGenerator, local, slotName, slotType);
                var snapshot = ilGenerator.DeclareLocal(slotType);
                ilGenerator.Emit(OpCodes.Stloc, snapshot);
                exports.Variables[name] = snapshot;
                exports.VariableTypes[name] = slotType;
                continue;
            }

            if (local.LocalVar.TryGetValue(name, out var slot))
            {
                var slotType = local.LocalVarTypes.TryGetValue(name, out var known) ? known : slot.LocalType;
                var snapshot = ilGenerator.DeclareLocal(slotType);
                ilGenerator.Emit(OpCodes.Ldloc, slot);
                ilGenerator.Emit(OpCodes.Stloc, snapshot);
                exports.Variables[name] = snapshot;
                exports.VariableTypes[name] = slotType;
            }
        }
    }

    /// <summary>
    /// 把内联模块的顶层变量名映射到「模块 + 变量名」隔离槽位名。
    /// </summary>
    /// <remarks>
    /// 槽位名不能再是裸名：两个模块各自声明 <c>payload</c> 时，模块内函数必须读写
    /// 自己模块的槽位，否则后导入模块会覆盖先导入模块的值（批次 41 遗留）。
    /// 前缀带路径哈希，避免不同目录下的同名模块文件互相串味。
    /// </remarks>
    private static IReadOnlyDictionary<string, string> BuildModuleVariableMap(
        string moduleAbsolutePath,
        IEnumerable<string> moduleVariableNames)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var prefix = BuildModuleVariablePrefix(moduleAbsolutePath);
        foreach (var name in moduleVariableNames)
        {
            if (name.Length == 0 || name[0] == '\u0001')
            {
                continue;
            }

            map[name] = prefix + name;
        }

        return map;
    }

    /// <summary>模块隔离槽位前缀：稳定 FNV-1a 哈希 + 模块路径，避免跨模块同名冲突。</summary>
    private static string BuildModuleVariablePrefix(string moduleAbsolutePath)
    {
        var hash = 2166136261u;
        foreach (var ch in moduleAbsolutePath)
        {
            hash ^= ch;
            hash *= 16777619u;
        }

        var sanitized = new string(moduleAbsolutePath
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')
            .Take(48)
            .ToArray());
        return $"__o8module_{hash:x8}_{sanitized}_";
    }

    /// <summary>
    /// 把提升到模块隔离槽位的顶层变量复制回导入方的裸名绑定（普通导入的提升契约）。
    /// </summary>
    /// <remarks>
    /// 没有提升为槽位的模块变量在模块体内联时已直接写进导入方同名局部槽，裸名天然可读；
    /// 只有走隔离槽位的变量需要补这一步。后导入模块重复执行本方法即实现「后者覆盖先导入」。
    /// </remarks>
    private void PromoteModuleVariables(FileModuleExports exports)
    {
        if (local.Globals is not { } globals)
        {
            return;
        }

        foreach (var (name, snapshot) in exports.Variables.ToArray())
        {
            // 只有提升到模块隔离槽位的变量需要复制；其余在模块体内联时已写进导入方裸名绑定。
            var slotName = globals.ResolveSlotName(name);
            if (slotName == name || !globals.IsSlot(slotName))
            {
                continue;
            }

            if (!exports.VariableTypes.TryGetValue(name, out var snapshotType))
            {
                snapshotType = snapshot.LocalType;
            }

            if (globals.IsSlot(name))
            {
                ilGenerator.Emit(OpCodes.Ldloc, snapshot);
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                    ilGenerator, local, name, globals.GetType(name), snapshotType);
                continue;
            }

            if (local.LocalVar.TryGetValue(name, out var existing))
            {
                ilGenerator.Emit(OpCodes.Ldloc, snapshot);
                IlTypeCoercion.Emit(ilGenerator, snapshotType, existing.LocalType);
                ilGenerator.Emit(OpCodes.Stloc, existing);
                local.LocalVarTypes[name] = existing.LocalType;
                continue;
            }

            var promoted = ilGenerator.DeclareLocal(snapshotType);
            ilGenerator.Emit(OpCodes.Ldloc, snapshot);
            ilGenerator.Emit(OpCodes.Stloc, promoted);
            local.LocalVar[name] = promoted;
            local.LocalVarTypes[name] = snapshotType;
        }
    }

    /// <summary>
    /// 把被导入模块中会被模块函数体引用的顶层变量并入全局槽位表。
    /// </summary>
    /// <remarks>
    /// 模块函数编译成独立 <see cref="DynamicMethod"/>，只能通过全局槽位读取模块顶层变量；
    /// 入口程序的 <see cref="GlobalVariableAnalysis"/> 只分析入口块，内联的模块块必须按模块
    /// 单独分析后合并，否则模块函数体里的模块级变量会按「变量未声明」编译失败。
    /// 槽位按「模块 + 变量名」隔离（批次 44），合并时经当前模块映射换名，
    /// 两模块的同名变量不再共用裸名槽位。
    /// </remarks>
    private void MergeImportedModuleGlobals(BlockStatement block)
    {
        if (local.Globals is not { } globals || local.Interpreter is not { } interpreter)
        {
            return;
        }

        var moduleScope = Old8Lang.Compiler.GlobalVariableAnalysis.Analyze(block, local.FilePath, interpreter);
        foreach (var (name, type) in moduleScope.Types)
        {
            var slotName = globals.ResolveSlotName(name);
            globals.Types.TryAdd(slotName, type);
            // 模块顶层变量一律提升为隔离槽位：即使没有模块函数引用它，
            // 导入方的函数体也要能按导出表绑定到同一份存储（批次 51）。
            globals.Promote(slotName);
            var annotation = moduleScope.GetAnnotation(name);
            if (!string.IsNullOrEmpty(annotation))
            {
                globals.Annotations.TryAdd(slotName, annotation);
            }
        }

        foreach (var name in moduleScope.SlotNames)
        {
            globals.Promote(globals.ResolveSlotName(name));
        }
    }

    /// <summary>
    /// 收集模块体内在模块作用域赋值的名字（跳过函数/类等独立作用域的声明）。
    /// </summary>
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
    /// 复制具名函数的委托条目（含裸名字键与 <c>name$参数类型</c> 精确键）及其形参信息。
    /// </summary>
    private void RegisterFunctionAlias(string name, string alias, FileModuleExports? exports)
    {
        var sourceDelegates = exports?.Delegates ?? local.DelegateVar;
        var sourceParameters = exports?.Parameters ?? local.FuncParameters;
        var prefix = $"{name}$";
        foreach (var (key, method) in sourceDelegates.ToArray())
        {
            if (key != name && !key.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var aliasKey = alias + key[name.Length..];
            local.DelegateVar[aliasKey] = method;
            if (sourceParameters.TryGetValue(key, out var parameters))
            {
                local.FuncParameters[aliasKey] = parameters;
            }
        }
    }

    private void RegisterClassAlias(string name, string alias, FileModuleExports? exports)
    {
        var sourceClasses = exports?.Classes ?? local.ClassVar;
        if (sourceClasses.TryGetValue(name, out var classType))
        {
            local.ClassVar[alias] = classType;
        }

        foreach (var (key, value) in sourceClasses.ToArray())
        {
            if (!key.StartsWith($"{name}.", StringComparison.Ordinal))
            {
                continue;
            }

            // 嵌套类以 `Outer.Inner` 形式登记，别名同样替换前缀。
            local.ClassVar[alias + key[name.Length..]] = value;
        }
    }

    private void RegisterGenericAlias(string name, string alias, FileModuleExports? exports)
    {
        var sourceClasses = exports?.GenericClasses ?? local.GenericClasses;
        var sourceFunctions = exports?.GenericFunctions ?? local.GenericFunctions;
        if (sourceClasses.TryGetValue(name, out var genericClass))
        {
            local.GenericClasses[alias] = genericClass;
        }

        if (sourceFunctions.TryGetValue(name, out var genericFunction))
        {
            local.GenericFunctions[alias] = genericFunction;
        }
    }

    /// <summary>
    /// 复制模块变量的当前值到别名槽位。
    /// </summary>
    /// <remarks>
    /// 与函数/类不同，模块变量在导入时已有确定的值，别名以「导入那一刻的副本」绑定，
    /// 此后两者的写入互不影响（解释器里别名导入同样是导入的独立绑定）。
    /// 优先取该模块自身的导出快照：同名变量被后导入模块覆盖后，
    /// 只有快照还能给出「本模块」的槽位。
    /// </remarks>
    private void RegisterVariableAlias(string name, string alias, FileModuleExports? exports)
    {
        LocalBuilder? sourceLocal = null;
        Type? sourceType = null;
        if (exports is not null && exports.Variables.TryGetValue(name, out sourceLocal))
        {
            sourceType = exports.VariableTypes.TryGetValue(name, out var exportedType)
                ? exportedType
                : sourceLocal.LocalType;
        }
        else if (local.LocalVar.TryGetValue(name, out sourceLocal))
        {
            sourceType = local.LocalVarTypes.TryGetValue(name, out var localType)
                ? localType
                : sourceLocal.LocalType;
        }

        var entryGlobals = local.Globals is { } candidateGlobals &&
                           candidateGlobals.ActiveModuleVariables is null &&
                           candidateGlobals.IsSlot(alias)
            ? candidateGlobals
            : null;

        if (sourceLocal is not null)
        {
            sourceType ??= sourceLocal.LocalType;
            if (alias == name && exports is null)
            {
                // 同名且没有模块快照时槽位已在裸名下，无需复制。
                return;
            }

            local.EmitCheckDeletionFlag(ilGenerator, name);
            ilGenerator.Emit(OpCodes.Ldloc, sourceLocal);
            if (entryGlobals is not null)
            {
                // 入口函数在独立 DynamicMethod 中读取入口槽位；导入值直接写入槽位，
                // 不能再建入口局部副本，否则顶层重赋值和函数读取会分叉（I1/I2）。
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                    ilGenerator, local, alias, entryGlobals.GetType(alias), sourceType);
                local.LocalVarAnnotations.Remove(alias);
                return;
            }

            var aliasLocal = ilGenerator.DeclareLocal(sourceType);
            ilGenerator.Emit(OpCodes.Stloc, aliasLocal);
            local.LocalVar[alias] = aliasLocal;
            local.LocalVarTypes[alias] = sourceType;
            local.LocalVarAnnotations.Remove(alias);
            return;
        }

        // 被函数体引用而提升到全局槽位的模块变量：读取槽位后落到别名局部变量。
        if (local.Globals is { } globals && globals.IsSlot(name))
        {
            var slotType = globals.GetType(name);
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(ilGenerator, local, name, slotType);
            if (entryGlobals is not null)
            {
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                    ilGenerator, local, alias, entryGlobals.GetType(alias), slotType);
                local.LocalVarAnnotations.Remove(alias);
                return;
            }

            var aliasLocal = ilGenerator.DeclareLocal(slotType);
            ilGenerator.Emit(OpCodes.Stloc, aliasLocal);
            local.LocalVar[alias] = aliasLocal;
            local.LocalVarTypes[alias] = slotType;
        }
    }

    private void RegisterStaticClassAlias(string name, string alias)
    {
        if (local.GlobalStaticClasses.TryGetValue(name, out var staticClass))
        {
            local.GlobalStaticClasses[alias] = staticClass;
        }
    }

    /// <summary>
    /// 访问 NativeStatement 节点（编译器）
    /// </summary>
    public object? VisitNativeStatement(NativeStatement node)
    {
        // 优先从当前 AppDomain 已加载程序集中解析（如 Old8LangLib），避免重复 LoadFile 隔离加载上下文
        Assembly? assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, node.DllName, StringComparison.OrdinalIgnoreCase));

        if (assembly is null)
        {
            string path;
            try
            {
                path = DllPathResolver.ResolveDllPath(
                    node.DllName,
                    null,
                    local.FilePath,
                    local.Interpreter?.Manager.StandardLibraries ?? StandardLibraryCatalog.Empty);
            }
            catch (FileNotFoundException ex)
            {
                throw new ImportError(new SourcePosition(0, 0), $"IL 模式：导入原生库失败：\n{ex.Message}");
            }

            try
            {
                assembly = Assembly.LoadFrom(path);
            }
            catch (Exception ex)
            {
                throw new ImportError(new SourcePosition(0, 0), $"IL 模式：加载 DLL 文件失败：{path}\n错误：{ex.Message}");
            }
        }

        var type = assembly.GetType($"{node.DllName}.{node.ClassName}")
                   ?? assembly.GetType(node.ClassName)
                   ?? assembly.GetTypes().FirstOrDefault(t => t.Name == node.ClassName || t.FullName == node.ClassName);

        if (!string.IsNullOrEmpty(node.Name))
        {
            type = assembly.GetType($"{node.Name}.{node.ClassName}") ?? Type.GetType($"{node.Name}.{node.ClassName}") ?? type;
            if (type is null)
                throw new TypeError(node, $"找不到类型 {node.Name}.{node.ClassName}");

            local.ClassVar[node.ClassName] = type;
            return null;
        }

        if (type is null)
        {
            throw new TypeError(node, $"在程序集 '{node.DllName}' 中找不到类型 '{node.ClassName}'");
        }

        static void RegisterNativeMethod(LocalManager targetLocal, string registerName, MethodInfo method)
        {
            var paramTypeNames = string.Join("_", method.GetParameters().Select(p => p.ParameterType.Name));
            targetLocal.DelegateVar.TryAdd($"{registerName}${paramTypeNames}", method);
            targetLocal.DelegateVar.TryAdd(registerName, method);
        }

        if (!string.IsNullOrEmpty(node.MethodName))
        {
            var matched = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == node.MethodName)
                .ToArray();
            if (matched.Length == 0)
                throw new InvalidOperationError(node, $"找不到方法 {node.MethodName} 在 {node.ClassName} 类中");

            var registerName = string.IsNullOrEmpty(node.NativeName) ? node.MethodName : node.NativeName;
            foreach (var method in matched)
            {
                RegisterNativeMethod(local, registerName, method);
            }
            return null;
        }

        // 处理批量导入所有方法：extern "DllName" ClassName *
        if (node.ImportAll)
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static);
            if (methods.Length == 0)
            {
                throw new InvalidOperationError(node, $"类 {node.ClassName} 中没有找到公共静态方法");
            }

            foreach (var method in methods)
            {
                if (method.DeclaringType == typeof(object))
                    continue;

                RegisterNativeMethod(local, method.Name, method);
            }

            return null;
        }

        // 处理选择性导入多个方法：extern "DllName" ClassName { Method1, Method2 }
        if (node.MethodList is { Count: > 0 })
        {
            foreach (var methodName in node.MethodList)
            {
                var matched = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name == methodName)
                    .ToArray();
                if (matched.Length == 0)
                {
                    throw new InvalidOperationError(node, $"找不到方法 {methodName} 在 {node.ClassName} 类中");
                }

                foreach (var method in matched)
                {
                    RegisterNativeMethod(local, methodName, method);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 把具名函数的名称与形参登记到运行期反射表，供 IL 模式的 GetFunctionInfo 使用。
    /// </summary>
    private static void RegisterCompiledFunctionReflection(
        System.Reflection.MethodInfo method,
        string methodName,
        FuncLangValue func)
    {
        var parameters = func.Ids?.Select(id => id.IdName).ToList() ?? [];
        FunctionReflectionRegistry.Register(
            method,
            func.Id?.IdName ?? methodName,
            parameters,
            func.Ids?.Any(id => id.DefaultValue != null) ?? false,
            func.IsGeneric);
    }

    /// <summary>
    /// 异步函数版本的反射元数据登记。
    /// </summary>
    private static void RegisterCompiledFunctionReflection(
        System.Reflection.MethodInfo method,
        string methodName,
        AsyncFuncLangValue func)
    {
        var parameters = func.Ids?.Select(id => id.IdName).ToList() ?? [];
        FunctionReflectionRegistry.Register(
            method,
            func.Id?.IdName ?? methodName,
            parameters,
            func.Ids?.Any(id => id.DefaultValue != null) ?? false,
            isGeneric: false);
    }
}
