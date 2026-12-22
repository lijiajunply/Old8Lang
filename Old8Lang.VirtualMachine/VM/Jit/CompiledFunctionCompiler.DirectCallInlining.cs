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
            if (!CanInlineFunction(targetFunction, skipReceiver: false))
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
            string? className = _approxCallMethodReceiverClass[index];
            if (className is null)
            {
                return false;
            }

            var operands = (object[])instructions[index].Operand!;
            string methodName = (string)operands[1];
            if (!TryResolveInlineMethod(className, methodName, argCount, out var targetFunction) ||
                targetFunction is null)
            {
                return false;
            }

            ClassMetadata? cls = null;
            foreach (var candidate in _vm._bytecodeFile.Classes)
            {
                if (candidate.Name == className)
                {
                    cls = candidate;
                    break;
                }
            }

            if (cls is null)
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

            var callArgs = new Expression[3 + argCount];
            callArgs[0] = BuildLoadInstruction(index);
            callArgs[1] = _definingFileParam;
            callArgs[2] = _constantPoolParam;
            for (int k = 0; k < argCount; k++)
            {
                callArgs[3 + k] = _stackLocals[receiverSlot + k];
            }

            var fallbackExpr = Expression.Block(
                Expression.Assign(_stackLocals[receiverSlot], Expression.Call(_vmParam, HCallMethod[argCount - 1], callArgs)),
                BuildRefreshConcurrencyFlag());

            var guardCond = Expression.Call(
                HReceiverMatchesClass,
                _stackLocals[receiverSlot],
                Expression.Constant(cls, typeof(ClassMetadata)));

            Emit(Expression.IfThenElse(guardCond, Expression.Block(inlineStmts), fallbackExpr));
            return true;
        }

        private Expression BuildLoadInstruction(int index) =>
            Expression.ArrayIndex(_instructionsLocal, Expression.Constant(index));
    }
}
