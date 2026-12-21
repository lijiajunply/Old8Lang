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
using Old8Lang.Runtime.IlSupport;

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
            methodIl = methodBuilder.GetILGenerator(64 * 1024);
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

}
