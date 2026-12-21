using System.Reflection;
using System.Reflection.Emit;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Closures;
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

            var done = _il.DefineLabel();
            bool terminated = EmitInlineFunctionCore(
                targetFunction,
                callInstruction,
                sourceSlots,
                funcSlot,
                skipReceiver: false,
                done);
            if (!terminated)
            {
                EmitVoidResultToStackSlot(funcSlot);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(done);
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

            var fallback = _il.DefineLabel();
            var done = _il.DefineLabel();

            _il.Emit(OpCodes.Ldloc, _stackLocals[receiverSlot]);
            EmitLoadStaticRef(cls, typeof(ClassMetadata));
            _il.Emit(OpCodes.Call, HReceiverMatchesClass);
            _il.Emit(OpCodes.Brfalse, fallback);

            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = receiverSlot + i;
            }

            bool terminated = EmitInlineFunctionCore(
                targetFunction,
                instructions[index],
                sourceSlots,
                receiverSlot,
                skipReceiver: true,
                done);
            if (!terminated)
            {
                EmitVoidResultToStackSlot(receiverSlot);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(fallback);
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Ldarg_S, (byte)4);
            for (int k = 0; k < argCount; k++)
            {
                _il.Emit(OpCodes.Ldloc, _stackLocals[receiverSlot + k]);
            }

            _il.Emit(OpCodes.Call, HCallMethod[argCount - 1]);
            _il.Emit(OpCodes.Stloc, _stackLocals[receiverSlot]);
            EmitRefreshConcurrencyFlag();
            _il.MarkLabel(done);
            return true;
        }

        private void EmitLoadInstruction(int index)
        {
            _il.Emit(OpCodes.Ldloc, _instructionsLocal);
            _il.Emit(OpCodes.Ldc_I4, index);
            _il.Emit(OpCodes.Ldelem_Ref);
        }
    }
}
