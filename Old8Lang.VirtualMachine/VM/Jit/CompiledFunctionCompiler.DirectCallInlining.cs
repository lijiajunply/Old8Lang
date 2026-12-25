using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private sealed partial class CompiledFunctionCompiler
    {
        private bool TryEmitInlineDirectCall(
            Instruction callInstruction,
            FunctionMetadata targetFunction,
            int argCount,
            int funcSlot)
        {
            if (!CanInlineFunction(targetFunction, skipReceiver: false) || !TryChargeInline(targetFunction))
            {
                return false;
            }

            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = funcSlot + i;
            }

            var done = Expression.Label("inlineDirectDone");
            var bodyStmts = new List<Expression>();
            bool terminated = BuildInlineFunctionCore(
                targetFunction,
                callInstruction,
                sourceSlots,
                funcSlot,
                skipReceiver: false,
                done,
                bodyStmts);
            if (!terminated)
            {
                bodyStmts.Add(BuildVoidResultToStackSlot(funcSlot));
                bodyStmts.Add(Expression.Goto(done));
            }

            bodyStmts.Add(Expression.Label(done));
            Emit(Expression.Block(bodyStmts));
            return true;
        }

        private bool TryEmitGuardedInlineMethod(
            Instruction[] instructions,
            int index,
            int argCount,
            int receiverSlot)
        {
            if (!TryResolveGuardedInlineTarget(instructions[index], index, argCount,
                    out var cls, out var targetFunction, out var feedback) ||
                !TryChargeInline(targetFunction))
            {
                return false;
            }

            var done = Expression.Label("inlineMethodDone");
            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = receiverSlot + i;
            }

            var inlineStmts = new List<Expression>();
            if (feedback is not null)
            {
                _session!.CountSpecializedSite();
                inlineStmts.Add(Expression.PreIncrementAssign(
                    Expression.Field(Expression.Constant(feedback), nameof(CallSiteFeedback.GuardedExecutions))));
            }

            bool terminated = BuildInlineFunctionCore(
                targetFunction,
                instructions[index],
                sourceSlots,
                receiverSlot,
                skipReceiver: true,
                done,
                inlineStmts);
            if (!terminated)
            {
                inlineStmts.Add(BuildVoidResultToStackSlot(receiverSlot));
                inlineStmts.Add(Expression.Goto(done));
            }

            inlineStmts.Add(Expression.Label(done));

            _vm._callSites?.MarkGuardedInline(instructions[index]);
            var callArgs = new Expression[3 + argCount];
            callArgs[0] = BuildLoadInstruction(index);
            callArgs[1] = _definingFileParam;
            callArgs[2] = _constantPoolParam;
            for (int k = 0; k < argCount; k++)
            {
                callArgs[3 + k] = _stackLocals[receiverSlot + k];
            }

            // 保护在目标副作用之前判定；失败时把已求值的接收者和实参交给原分派器，不重放任何内联指令。
            var profile = new List<Expression> { Expression.Empty() };
            EmitDispatchProfile(instructions[index], argCount, receiverSlot, profile.Add);
            var fallbackExpr = Expression.Block(
                Expression.Block(profile),
                feedback is null
                    ? Expression.Empty()
                    : Expression.Call(
                        Expression.Constant(feedback), nameof(CallSiteFeedback.RecordGuardFailure), Type.EmptyTypes),
                Expression.Assign(_stackLocals[receiverSlot], Expression.Call(_vmParam, HCallMethod[argCount - 1], callArgs)),
                BuildRefreshConcurrencyFlag());

            var guardCond = Expression.Call(
                HReceiverMatchesClass,
                _stackLocals[receiverSlot],
                Expression.Constant(cls, typeof(ClassMetadata)));

            Emit(Expression.IfThenElse(guardCond, Expression.Block(inlineStmts), fallbackExpr));
            return true;
        }

        /// <summary>
        /// 选择可带保护内联的接收者类型：优先用静态可知的构造类型，特化构建再参考运行期反馈。
        /// </summary>
        private bool TryResolveGuardedInlineTarget(
            Instruction instruction,
            int index,
            int argCount,
            [NotNullWhen(true)] out ClassMetadata? receiverClass,
            [NotNullWhen(true)] out FunctionMetadata? target,
            out CallSiteFeedback? feedback)
        {
            feedback = null;
            target = null;
            receiverClass = null;
            if (_approxCallMethodReceiverClass[index] is { } className)
            {
                receiverClass = _vm._bytecodeFile.Classes.Find(candidate => candidate.Name == className);
                return receiverClass is not null &&
                       TryResolveInlineMethod(
                           className, (string)((object[])instruction.Operand!)[1], argCount, out target) &&
                       target is not null;
            }

            feedback = _session?.FindStableFeedback(instruction);
            receiverClass = feedback?.StableType;
            // 字段权限从实际接收者类型查起：派生类可以把继承方法读写的字段重新声明为非公开。
            return receiverClass is not null &&
                   _vm.TryGetSpecializationTarget(feedback!, argCount, out target) &&
                   CanInlineFunction(target, skipReceiver: true, declaringClass: receiverClass);
        }

        /// <summary>仅在本虚拟机开启调用点画像时，为分派前的调用点生成一次记录；关闭时不产生任何代码。</summary>
        private void EmitDispatchProfile(
            Instruction instruction, int argCount, int receiverSlot, Action<Expression> emit)
        {
            if (_vm._callSites is not null)
            {
                emit(Expression.Call(
                    _vmParam, nameof(RecordMethodDispatch), Type.EmptyTypes,
                    Expression.Constant(instruction), _stackLocals[receiverSlot], Expression.Constant(argCount)));
            }
        }

        private Expression BuildLoadInstruction(int index) =>
            Expression.ArrayIndex(_instructionsLocal, Expression.Constant(index));
    }
}
