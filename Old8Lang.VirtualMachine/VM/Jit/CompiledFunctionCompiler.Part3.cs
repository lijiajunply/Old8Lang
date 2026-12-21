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
        private bool TryEmitFusedGlobalArithmeticWriteBack(
            Instruction[] instructions,
            int[] incomingJumps,
            int index,
            int depth,
            CompiledFunction self,
            HashSet<int> skipIndices)
        {
            if (index + 6 >= instructions.Length)
            {
                return false;
            }

            var load = instructions[index];
            if (load.OpCode != OpCode.LoadGlobal || load.Operand is not string name)
            {
                return false;
            }

            var loadConst = instructions[index + 1];
            if (loadConst.OpCode != OpCode.LoadConst)
            {
                return false;
            }

            var arithmetic = instructions[index + 2];
            if (arithmetic.OpCode is not (OpCode.Add or OpCode.Sub))
            {
                return false;
            }

            if (incomingJumps[index + 1] != 0 || incomingJumps[index + 2] != 0 || incomingJumps[index + 3] != 0)
            {
                return false;
            }

            if (!TryGetGuardPattern(instructions, incomingJumps, index + 3, out var guard, out _) ||
                guard.IsLocal ||
                !guard.TypeName.Equals("int", StringComparison.OrdinalIgnoreCase) ||
                guard.StoreInstruction.Operand is not string storeName ||
                !string.Equals(storeName, name, StringComparison.Ordinal))
            {
                return false;
            }

            if (_vm._bytecodeFile.ConstantPool.GetConstant(loadConst.IntOperand) is not int constant)
            {
                return false;
            }

            if (depth + 1 >= _stackLocals.Length)
            {
                return false;
            }

            EmitLoadGlobalInline(index, depth);
            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();

            EmitLoadKindAddress(depth);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
            _il.Emit(OpCodes.Bne_Un, slow);

            EmitLoadKindAddress(depth);
            _il.Emit(OpCodes.Ldfld, RawBitsField);
            _il.Emit(OpCodes.Ldc_I8, (long)constant);
            _il.Emit(arithmetic.OpCode == OpCode.Add ? OpCodes.Add : OpCodes.Sub);
            _il.Emit(OpCodes.Stloc, _tempLong);
            _il.Emit(OpCodes.Ldloc, _tempLong);
            _il.Emit(OpCodes.Ldc_I8, (long)int.MaxValue);
            _il.Emit(OpCodes.Bgt, slow);
            _il.Emit(OpCodes.Ldloc, _tempLong);
            _il.Emit(OpCodes.Ldc_I8, (long)int.MinValue);
            _il.Emit(OpCodes.Blt, slow);

            _il.Emit(OpCodes.Ldloc, _tempLong);
            _il.Emit(OpCodes.Conv_I4);
            _il.Emit(OpCodes.Call, FromIntMethod);
            _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
            EmitStoreGlobalInline(guard.StoreIndex, depth);
            _il.Emit(OpCodes.Br, done);

            _il.MarkLabel(slow);
            _il.Emit(OpCodes.Ldc_I4, constant);
            _il.Emit(OpCodes.Call, FromIntMethod);
            _il.Emit(OpCodes.Stloc, _stackLocals[depth + 1]);
            EmitInlineIntArithmetic(
                arithmetic.OpCode == OpCode.Add ? VmAdd : VmSub,
                depth,
                depth,
                depth + 1);
            EmitGuardStore(guard, depth + 1, self);

            _il.MarkLabel(done);
            for (int k = index + 1; k <= index + 6; k++)
            {
                skipIndices.Add(k);
            }

            return true;
        }

        private Dictionary<string, FunctionMetadata> GetDynamicGlobalFunctionCandidates()
        {
            if (_dynamicGlobalFunctionCandidates is not null)
            {
                return _dynamicGlobalFunctionCandidates;
            }

            var candidates = new Dictionary<string, FunctionMetadata>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            var functions = _vm._bytecodeFile.Functions;
            foreach (var caller in functions)
            {
                var instructions = caller.Instructions;
                for (int i = 1; i < instructions.Count; i++)
                {
                    var store = instructions[i];
                    if (store.OpCode != OpCode.StoreGlobal || store.Operand is not string globalName)
                    {
                        continue;
                    }

                    var producer = instructions[i - 1];
                    if (producer.OpCode != OpCode.MakeFunction)
                    {
                        continue;
                    }

                    int functionIndex = producer.IntOperand;
                    if ((uint)functionIndex >= (uint)functions.Count)
                    {
                        continue;
                    }

                    var target = functions[functionIndex];
                    if (!candidates.TryGetValue(globalName, out var existing))
                    {
                        candidates[globalName] = target;
                    }
                    else if (!ReferenceEquals(existing, target))
                    {
                        ambiguous.Add(globalName);
                    }
                }
            }

            foreach (var name in ambiguous)
            {
                candidates.Remove(name);
            }

            _dynamicGlobalFunctionCandidates = candidates;
            return candidates;
        }

        private FunctionMetadata?[] ComputeInlineDynamicCallTargets(
            Instruction[] instructions,
            int[] depths)
        {
            var result = new FunctionMetadata?[instructions.Length];
            var candidates = GetDynamicGlobalFunctionCandidates();
            if (candidates.Count == 0)
            {
                return result;
            }

            for (int i = 0; i < instructions.Length; i++)
            {
                var instruction = instructions[i];
                if (instruction.OpCode != OpCode.CallDynamic)
                {
                    continue;
                }

                int argCount = instruction.IntOperand;
                int depthBefore = depths[i];
                if (depthBefore <= argCount)
                {
                    continue;
                }

                int funcSlot = depthBefore - argCount - 1;
                string? globalName = null;
                for (int k = i - 1; k >= 0; k--)
                {
                    int kd = depths[k];
                    if (kd < 0)
                    {
                        continue;
                    }

                    if (kd > funcSlot)
                    {
                        continue;
                    }

                    if (kd == funcSlot && instructions[k] is { OpCode: OpCode.LoadGlobal } load &&
                        load.Operand is string name)
                    {
                        globalName = name;
                    }

                    break;
                }

                if (globalName is null ||
                    !candidates.TryGetValue(globalName, out var target) ||
                    target.Parameters.Count != argCount ||
                    !CanInlineFunction(target, skipReceiver: false) ||
                    !CanGuardInlineDynamicParameters(target))
                {
                    continue;
                }

                result[i] = target;
            }

            return result;
        }

        private static bool CanGuardInlineDynamicParameters(FunctionMetadata target)
        {
            for (int i = 0; i < target.Parameters.Count; i++)
            {
                var kind = target.GetFastParameterTypeKind(i);
                if (kind is FunctionMetadata.FastParameterTypeKind.None
                    or FunctionMetadata.FastParameterTypeKind.Any
                    or FunctionMetadata.FastParameterTypeKind.Object
                    or FunctionMetadata.FastParameterTypeKind.Int
                    or FunctionMetadata.FastParameterTypeKind.Bool
                    or FunctionMetadata.FastParameterTypeKind.Char
                    or FunctionMetadata.FastParameterTypeKind.Double)
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        private void EmitGuardParameterKind(int argSlot, FunctionMetadata.FastParameterTypeKind kind, Label fallback)
        {
            if (kind is FunctionMetadata.FastParameterTypeKind.None
                or FunctionMetadata.FastParameterTypeKind.Any
                or FunctionMetadata.FastParameterTypeKind.Object)
            {
                return;
            }

            if (kind == FunctionMetadata.FastParameterTypeKind.Double)
            {
                var accept = _il.DefineLabel();
                EmitLoadKindAddress(argSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Double);
                _il.Emit(OpCodes.Beq, accept);
                EmitLoadKindAddress(argSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                _il.Emit(OpCodes.Beq, accept);
                _il.Emit(OpCodes.Br, fallback);
                _il.MarkLabel(accept);
                return;
            }

            VmValueKind expected = kind switch
            {
                FunctionMetadata.FastParameterTypeKind.Int => VmValueKind.Int,
                FunctionMetadata.FastParameterTypeKind.Bool => VmValueKind.Bool,
                FunctionMetadata.FastParameterTypeKind.Char => VmValueKind.Char,
                _ => VmValueKind.Object
            };
            EmitLoadKindAddress(argSlot);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)expected);
            _il.Emit(OpCodes.Bne_Un, fallback);
        }

        private void EmitCompiledDynamicCall(int index, Instruction instruction, int argCount, int funcSlot)
        {
            var method = HCallDynamic[argCount];
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Ldarg_S, (byte)4);
            for (int k = 0; k <= argCount; k++)
            {
                _il.Emit(OpCodes.Ldloc, _stackLocals[funcSlot + k]);
            }

            _il.Emit(OpCodes.Call, method);
            _il.Emit(OpCodes.Stloc, _stackLocals[funcSlot]);
        }

        private bool TryEmitGuardedInlineDynamicCall(
            int index,
            Instruction instruction,
            FunctionMetadata target,
            int argCount,
            int funcSlot)
        {
            var fallback = _il.DefineLabel();
            var done = _il.DefineLabel();

            // 守卫：被调值必须是该目标函数元数据（无捕获环境的裸函数）。
            EmitLoadKindAddress(funcSlot);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Object);
            _il.Emit(OpCodes.Bne_Un, fallback);
            EmitLoadKindAddress(funcSlot);
            _il.Emit(OpCodes.Ldfld, ObjectRefField);
            EmitLoadStaticRef(target, typeof(FunctionMetadata));
            _il.Emit(OpCodes.Ceq);
            _il.Emit(OpCodes.Brfalse, fallback);

            for (int i = 0; i < argCount; i++)
            {
                EmitGuardParameterKind(funcSlot + 1 + i, target.GetFastParameterTypeKind(i), fallback);
            }

            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = funcSlot + 1 + i;
            }

            bool terminated = EmitInlineFunctionCore(
                target,
                instruction,
                sourceSlots,
                funcSlot,
                skipReceiver: false,
                done);
            if (!terminated)
            {
                EmitVoidResultToStackSlot(funcSlot);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(fallback);
            EmitCompiledDynamicCall(index, instruction, argCount, funcSlot);
            _il.MarkLabel(done);
            return true;
        }

        private void EmitCallInstruction(Instruction[] instructions, int index, int depth)
        {
            var instruction = instructions[index];
            var operands = (object[])instruction.Operand!;
            int argCount = (int)operands[0];
            int funcSlot = depth - argCount;

            if (TryGetDirectCallTargetForEmit(instruction, out var targetFunction, out var directArgCount,
                    out _, out _) &&
                argCount == directArgCount && argCount == targetFunction!.Parameters.Count &&
                argCount <= 8)
            {
                if (TryEmitInlineDirectCall(instruction, targetFunction, argCount, funcSlot))
                {
                    return;
                }
            }

            if (TryGetDirectCallTargetForEmit(instruction, out var directTargetFunction, out var directArgCount2,
                    out _, out _))
            {
                var directTarget = _compiled[directTargetFunction!];
                if (directTarget.FastParameterKinds is null ||
                    directArgCount2 != directTargetFunction!.Parameters.Count ||
                    directArgCount2 > 8)
                {
                    throw new UnsupportedCompiledFunctionException();
                }

                int refIndex = _staticRefs.Count;
                _staticRefs.Add(directTarget);
                _il.Emit(OpCodes.Ldarg_1);
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Ldarg_S, (byte)5);
                _il.Emit(OpCodes.Ldarg_S, (byte)4);
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldfld, CompiledStaticRefsField);
                _il.Emit(OpCodes.Ldc_I4, refIndex);
                _il.Emit(OpCodes.Ldelem_Ref);
                _il.Emit(OpCodes.Castclass, typeof(CompiledFunction));
                for (int k = 0; k < argCount; k++)
                {
                    _il.Emit(OpCodes.Ldloc, _stackLocals[funcSlot + k]);
                }

                _il.Emit(OpCodes.Call, HInvokeDirect[argCount]);
                _il.Emit(OpCodes.Stloc, _stackLocals[funcSlot]);
                return;
            }

            if (argCount > 4)
            {
                throw new UnsupportedCompiledFunctionException();
            }

            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Ldarg_S, (byte)4);
            _il.Emit(OpCodes.Ldarg_3);
            _il.Emit(OpCodes.Ldarg_2);
            for (int k = 0; k < argCount; k++)
            {
                _il.Emit(OpCodes.Ldloc, _stackLocals[funcSlot + k]);
            }

            _il.Emit(OpCodes.Call, HInvokeByName[argCount]);
            _il.Emit(OpCodes.Stloc, _stackLocals[funcSlot]);
        }

        private void EmitReturn(int index, int depth)
        {
            var returnType = _currentFunction!.ReturnType;
            bool hasReturnCheck = !string.IsNullOrEmpty(returnType) &&
                                  !returnType.Equals("void", StringComparison.OrdinalIgnoreCase) &&
                                  !returnType.Equals("any", StringComparison.OrdinalIgnoreCase) &&
                                  !returnType.Equals("object", StringComparison.OrdinalIgnoreCase);
            bool isFastInt = hasReturnCheck && returnType.Equals("int", StringComparison.OrdinalIgnoreCase);
            var returnLabel = _il.DefineLabel();

            if (isFastInt)
            {
                EmitLoadKindAddress(depth - 1);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                _il.Emit(OpCodes.Beq, returnLabel);
                EmitValidateReturnCall(index, depth - 1);
                _il.MarkLabel(returnLabel);
            }
            else if (hasReturnCheck)
            {
                EmitValidateReturnCall(index, depth - 1);
            }

            _il.Emit(OpCodes.Ldarg_S, (byte)6);
            _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
            _il.Emit(OpCodes.Stobj, typeof(VmValue));
            _il.Emit(OpCodes.Ldc_I4_1);
            _il.Emit(OpCodes.Ret);
        }

    }
}
