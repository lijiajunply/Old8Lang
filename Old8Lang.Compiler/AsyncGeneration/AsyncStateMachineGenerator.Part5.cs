using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.AsyncGeneration;

/// <summary>Partial implementation split from AsyncStateMachineGenerator.</summary>
public partial class AsyncStateMachineGenerator
{

    /// <summary>
    /// 生成MoveNext方法
    /// </summary>
    private void GenerateMoveNextMethod(TypeBuilder typeBuilder)
    {
        var moveNextMethod = typeBuilder.DefineMethod(
            "MoveNext",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual | MethodAttributes.Final,
            null,
            Type.EmptyTypes);
            
        typeBuilder.AddInterfaceImplementation(typeof(IAsyncStateMachine));
        typeBuilder.DefineMethodOverride(moveNextMethod, typeof(IAsyncStateMachine).GetMethod("MoveNext")!);

        var il = moveNextMethod.GetILGenerator(64 * 1024);
        MoveNextIl = il;
        
        // 定义返回标签
        _retLabel = il.DefineLabel();
        _completeLabel = il.DefineLabel();

        var exceptionLocal = il.DeclareLocal(typeof(Exception));
        var frameActiveLocal = il.DeclareLocal(typeof(bool));
        il.BeginExceptionBlock();

        // 首次进入（状态 -1）登记调用帧；挂起恢复时 ExecutionContext 已带该帧，不再重复入栈。
        // 每次 MoveNext 退出（完成、挂起或异常）在 finally 中出栈一次。
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField!);
        il.Emit(OpCodes.Ldc_I4, StateCompleted);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.Stloc, frameActiveLocal);

        var skipPushLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField!);
        il.Emit(OpCodes.Ldc_I4_M1);
        il.Emit(OpCodes.Bne_Un, skipPushLabel);
        il.Emit(OpCodes.Ldstr, _functionName);
        il.Emit(OpCodes.Ldc_I4, _functionPosition.Line);
        il.Emit(OpCodes.Ldc_I4, _functionPosition.Column);
        il.Emit(OpCodes.Ldstr, _functionPosition.FileName ?? string.Empty);
        il.Emit(OpCodes.Call, typeof(Old8Lang.Error.Enhanced.LangErrorRuntime)
            .GetMethod(nameof(Old8Lang.Error.Enhanced.LangErrorRuntime.PushAsyncFrame))!);
        il.MarkLabel(skipPushLabel);

        il.BeginExceptionBlock();

        // --- 生成函数体 ---
        // 状态派发放在外层 try 区域内部：直接跳到方法体里的恢复标签，
        // 若恢复标签在用户 try 里则先跳到该 try 的首指令，由其入口派发链接手。
        // 这样任何分支都不会从 try 外部跳进区域中间（JIT 会判为无效 IL）。
        EmitRegionDispatch(il, _rootRegion);

        LocalManager.AsyncStateMachineGenerator = this;
        ExecutionModeDispatcher.GenerateIl(BlockStatement, il, LocalManager);
        
        // --- 完成处理 ---
        // 兜底：若控制流顺序到达函数体末尾（例如条件分支未 return），按返回 null 正常结束。
        EmitReturnInternal(il);

        il.BeginFinallyBlock();
        var skipPopLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldloc, frameActiveLocal);
        il.Emit(OpCodes.Brfalse, skipPopLabel);
        il.Emit(OpCodes.Call, typeof(Old8Lang.Error.Enhanced.LangErrorRuntime)
            .GetMethod(nameof(Old8Lang.Error.Enhanced.LangErrorRuntime.PopAsyncFrame))!);
        il.MarkLabel(skipPopLabel);
        il.EndExceptionBlock();
        
        // --- 异常处理 ---
        il.BeginCatchBlock(typeof(Exception));
        il.Emit(OpCodes.Stloc, exceptionLocal);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, StateCompleted);
        il.Emit(OpCodes.Stfld, StateField!);

        // 异常退出：用户 try/finally 与 await using 清理已经沿展开路径执行完毕，再运行函数级 defer。
        EmitRunDefers(il);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldloc, exceptionLocal);
        il.Emit(OpCodes.Call, typeof(AsyncTaskMethodBuilder<object>).GetMethod("SetException")!);
        il.Emit(OpCodes.Leave, _retLabel.Value);

        il.EndExceptionBlock();

        // 正常完成 / return：离开受保护区域（finally 已执行完）后再完成任务。
        il.MarkLabel(_completeLabel!.Value);
        // 正常完成/return：块级 using 与 await using 已在离开受保护区域时完成，现在执行函数级 defer。
        EmitRunDefers(il);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, _returnValueField!);
        il.Emit(OpCodes.Call, typeof(AsyncTaskMethodBuilder<object>).GetMethod("SetResult")!);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, StateCompleted);
        il.Emit(OpCodes.Stfld, StateField!);

        // 挂起返回与异常处理的出口：只结束 MoveNext，不改任务状态。
        il.MarkLabel(_retLabel.Value);
        il.Emit(OpCodes.Ret);
    }
    
    public int GetStateIndex(AwaitExpression expr) => GetAwaitNodeStateIndex(expr);

    public int GetAwaitNodeStateIndex(object node)
    {
        if (AwaitStateMap.TryGetValue(node, out int index)) return index;

        // 扫描阶段结束后不应再出现新的 await：那说明分析端漏掉了某个表达式节点，
        // 该状态不会出现在任何派发链里，恢复时会从函数体开头重跑（表现为重复求值或挂死）。
        if (_analysisComplete)
        {
            var position = node is IOldLangTree tree ? tree.Position : new SourcePosition();
            throw new CompilerException(
                "await 位于异步状态机无法恢复的表达式位置（分析阶段未登记该节点）",
                position);
        }

        int newIndex = AwaitStateMap.Count;
        AwaitStateMap[node] = newIndex;
        return newIndex;
    }

    
    /// <summary>
    /// 在用户 finally 体之前发射「挂起中不执行用户 finally」的守卫。
    /// </summary>
    /// <remarks>
    /// 负状态（-1 未开始 / -2 已完成）表示这次离开受保护区域是正常完成或异常传播，
    /// 应当执行用户 finally；非负状态表示是在某个 await 处挂起返回，
    /// 此时 CLR 也会因为 <c>leave</c> 触发 finally，必须跳过。
    /// </remarks>
    public void EmitSuspendedFinallyGuard(ILGenerator il, Label skipLabel)
    {
        if (StateField == null) throw new InvalidOperationException("State field not initialized");

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Bge, skipLabel);
    }

    public Label GetStateLabel(int stateIndex)
    {
        if (StateLabels.TryGetValue(stateIndex, out Label label)) return label;
        if (MoveNextIl == null) throw new InvalidOperationException("MoveNext ILGenerator not initialized");
        label = MoveNextIl.DefineLabel();
        StateLabels[stateIndex] = label;
        return label;
    }

    public void EmitAwaitYield(ILGenerator il, int stateIndex, LocalBuilder awaiterLocal)
    {
        // 1. 设置状态为 stateIndex
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, stateIndex);
        il.Emit(OpCodes.Stfld, StateField!);
        
        // 2. 保存 awaiter 到专用字段
        var awaiterField = GetOrCreateAwaiterField(stateIndex, awaiterLocal.LocalType);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, awaiterLocal);
        il.Emit(OpCodes.Stfld, awaiterField);
        
        // 3. 调用 AwaitUnsafeOnCompleted
        // 签名: void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, awaiterField);
        il.Emit(OpCodes.Ldarg_0);
        
        var awaitUnsafeOnCompletedMethod = typeof(AsyncTaskMethodBuilder<object>)
            .GetMethod("AwaitUnsafeOnCompleted", BindingFlags.Public | BindingFlags.Instance);
        
        if (awaitUnsafeOnCompletedMethod == null)
            throw new InvalidOperationException("Cannot find AwaitUnsafeOnCompleted method on AsyncTaskMethodBuilder<object>");
        
        // 创建泛型方法：AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>
        var genericMethod = awaitUnsafeOnCompletedMethod.MakeGenericMethod(awaiterLocal.LocalType, TypeBuilder!);
        il.Emit(OpCodes.Call, genericMethod);
            
        // 4. 返回 (挂起)
        il.Emit(OpCodes.Leave, _retLabel!.Value);
    }
    
    public void EmitAwaitResume(ILGenerator il, int stateIndex, LocalBuilder awaiterLocal)
    {
        // 1. 标记恢复标签
        il.MarkLabel(GetStateLabel(stateIndex));
        
        // 2. 从专用字段恢复 awaiter
        var awaiterField = GetOrCreateAwaiterField(stateIndex, awaiterLocal.LocalType);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, awaiterField);
        il.Emit(OpCodes.Stloc, awaiterLocal);
        
        // 3. 重置状态为 -1 (Running)
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, StateNotStarted);
        il.Emit(OpCodes.Stfld, StateField!);
    }

    public void EmitReturn(ILGenerator il, Type returnType)
    {
        var tempResult = il.DeclareLocal(typeof(object));
        if (returnType == typeof(void))
        {
            // void 与语言 null 在任务结果是 object 的表示边界上必须可区分：
            // 无返回值 async 的 await 结果用 VoidLangValue 单例承载，
            // 使 ?? 不把 void 当 null 处理（与解释器/VM 一致）。
            il.Emit(OpCodes.Ldsfld, VoidLangValueInstanceField);
        }
        else if (returnType.IsValueType)
        {
            il.Emit(OpCodes.Box, returnType);
        }

        il.Emit(OpCodes.Stloc, tempResult);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, tempResult);
        il.Emit(OpCodes.Stfld, _returnValueField!);

        if (_asyncFinallyStack.Count > 0)
        {
            var (reasonFieldName, finallyLabel) = _asyncFinallyStack.Peek();
            il.Emit(OpCodes.Ldc_I4_2);
            StoreVariable(il, reasonFieldName);
            il.Emit(OpCodes.Leave, finallyLabel);
            return;
        }

        il.Emit(OpCodes.Leave, _completeLabel!.Value);
        HasReturned = true;
    }

    private void EmitReturnInternal(ILGenerator il, LocalBuilder? resultLocal = null)
    {
        il.Emit(OpCodes.Ldarg_0);
        if (resultLocal != null)
        {
            il.Emit(OpCodes.Ldloc, resultLocal);
        }
        else
        {
            // 隐式完成 = 无返回值：与显式裸 return 相同，用 VoidLangValue 哨兵而非 null
            il.Emit(OpCodes.Ldsfld, VoidLangValueInstanceField);
        }

        il.Emit(OpCodes.Stfld, _returnValueField!);

        il.Emit(OpCodes.Leave, _completeLabel!.Value);
        HasReturned = true;
    }

    private void GenerateSetStateMachineMethod(TypeBuilder typeBuilder)
    {
        var setStateMachineMethod = typeBuilder.DefineMethod(
            "SetStateMachine",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual | MethodAttributes.Final,
            null,
            [typeof(IAsyncStateMachine)]);

        typeBuilder.DefineMethodOverride(setStateMachineMethod, typeof(IAsyncStateMachine).GetMethod("SetStateMachine")!);

        var il = setStateMachineMethod.GetILGenerator(64 * 1024);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(AsyncTaskMethodBuilder<object>).GetMethod("SetStateMachine")!);
        il.Emit(OpCodes.Ret);
    }
}
