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

partial class CompilerVisitor
{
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

} 
