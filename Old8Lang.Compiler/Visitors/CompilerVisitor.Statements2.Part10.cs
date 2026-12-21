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

/// <summary>Partial implementation split from CompilerVisitor.Statements2.Part2.</summary>
partial class CompilerVisitor
{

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
