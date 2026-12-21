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
        private LocalBuilder TempVm => _tempVmField ??= _il.DeclareLocal(typeof(VmValue));
        private LocalBuilder TempVmB => _tempVmBField ??= _il.DeclareLocal(typeof(VmValue));

        private static bool IsJumpOpcode(OpCode op) => op is
            OpCode.Jump or OpCode.JumpIfFalse or OpCode.JumpIfFalseStrict or OpCode.JumpIfTrue or
            OpCode.BranchIfNotEqual or OpCode.BranchIfEqual or OpCode.BranchIfGreaterEqual or
            OpCode.BranchIfGreater or OpCode.BranchIfLessEqual or OpCode.BranchIfLess;

        private static bool IsFusableArithmetic(OpCode op) => op is
            OpCode.AddLocals or OpCode.SubLocals or OpCode.MulLocals or
            OpCode.AddLocalConst or OpCode.SubLocalConst;

        private static int[] BuildIncomingJumpCounts(Instruction[] instructions)
        {
            var incoming = new int[instructions.Length];
            foreach (var ins in instructions)
            {
                if (IsJumpOpcode(ins.OpCode) || ins.OpCode == OpCode.Defer)
                {
                    int target = ins.IntOperand;
                    if ((uint)target < (uint)incoming.Length)
                    {
                        incoming[target]++;
                    }
                }
            }

            return incoming;
        }

        private static bool TryGetGuardPattern(
            Instruction[] instructions,
            int[] incomingJumps,
            int guardIndex,
            out GuardPattern pattern,
            out int nextIndex)
        {
            pattern = default;
            nextIndex = -1;
            if (guardIndex + 3 >= instructions.Length)
            {
                return false;
            }

            var cleared = instructions[guardIndex];
            if (cleared.OpCode != OpCode.LoadAnnotationCleared)
            {
                return false;
            }

            var jump = instructions[guardIndex + 1];
            if (jump.OpCode != OpCode.JumpIfTrue || jump.IntOperand != guardIndex + 3)
            {
                return false;
            }

            if (incomingJumps[guardIndex + 1] != 0 ||
                incomingJumps[guardIndex + 2] != 0 ||
                incomingJumps[guardIndex + 3] != 1)
            {
                return false;
            }

            var assert = instructions[guardIndex + 2];
            if (assert.OpCode != OpCode.AssertType ||
                assert.Operand is not object?[] { Length: >= 2 } operands ||
                operands[0] is not string typeName ||
                operands[1] is not string variableName)
            {
                return false;
            }

            var store = instructions[guardIndex + 3];
            bool isLocal;
            int localIndex = -1;
            if (store.OpCode == OpCode.StoreLocal)
            {
                if (cleared.Operand is not int clearedLocal || clearedLocal != store.IntOperand)
                {
                    return false;
                }

                isLocal = true;
                localIndex = store.IntOperand;
            }
            else if (store.OpCode == OpCode.StoreGlobal)
            {
                if (cleared.Operand is not string clearedName || store.Operand is not string storeName ||
                    !string.Equals(clearedName, storeName, StringComparison.Ordinal))
                {
                    return false;
                }

                isLocal = false;
            }
            else
            {
                return false;
            }

            pattern = new GuardPattern(guardIndex, guardIndex + 2, assert, guardIndex + 3, store,
                isLocal, localIndex, typeName, variableName);
            nextIndex = guardIndex + 4;
            return true;
        }

        private static bool GuardMatchesArithmetic(
            Instruction arithmetic,
            Instruction cleared,
            GuardPattern guard)
        {
            int dst = (arithmetic.IntOperand >> 16) & 0xFFFF;
            if (guard.IsLocal)
            {
                return guard.LocalIndex == dst && cleared.Operand is int local && local == dst;
            }

            if (cleared.Operand is string clearedName && guard.StoreInstruction.Operand is string storeName)
            {
                return string.Equals(clearedName, storeName, StringComparison.Ordinal);
            }

            return false;
        }

        private int[] ComputeStackDepths(Instruction[] instructions)
        {
            int count = instructions.Length;
            var depths = new int[count];
            Array.Fill(depths, -1);
            var pending = new Queue<int>();
            depths[0] = 0;
            pending.Enqueue(0);

            void SetDepth(int index, int value)
            {
                if ((uint)index >= (uint)count)
                {
                    throw new UnsupportedCompiledFunctionException();
                }

                if (depths[index] == -1)
                {
                    depths[index] = value;
                    pending.Enqueue(index);
                }
                else if (depths[index] != value)
                {
                    throw new UnsupportedCompiledFunctionException();
                }
            }

            while (pending.Count > 0)
            {
                int index = pending.Dequeue();
                int depth = depths[index];
                var ins = instructions[index];
                int after;
                bool fallsThrough = true;
                int targetDepth = -1;
                int branchTarget = -1;

                switch (ins.OpCode)
                {
                    case OpCode.Nop:
                    case OpCode.ExecuteDefers:
                    case OpCode.MarkAnnotationActive:
                        after = depth;
                        break;
                    case OpCode.LoadConst:
                    case OpCode.LoadLocal:
                    case OpCode.LoadNull:
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    case OpCode.LoadGlobal:
                    case OpCode.LoadThis:
                    case OpCode.MakeFunction:
                    case OpCode.MakeClosure:
                    case OpCode.NewObject:
                    case OpCode.AddLocals:
                    case OpCode.SubLocals:
                    case OpCode.MulLocals:
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                    case OpCode.LoadAnnotationCleared:
                        after = depth + 1;
                        break;
                    case OpCode.StoreLocal:
                    case OpCode.StoreGlobal:
                    case OpCode.Pop:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        break;
                    case OpCode.Dup:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth + 1;
                        break;
                    case OpCode.AssertType:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth;
                        break;
                    case OpCode.Add:
                    case OpCode.Sub:
                    case OpCode.Mul:
                    case OpCode.Mod:
                    case OpCode.Equal:
                    case OpCode.NotEqual:
                    case OpCode.Greater:
                    case OpCode.Less:
                    case OpCode.GreaterEqual:
                    case OpCode.LessEqual:
                        if (depth < 2) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        break;
                    case OpCode.GetField:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth;
                        break;
                    case OpCode.SetField:
                    {
                        if (ins.Operand is not string fieldName)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        if (fieldName.Length > 0 && fieldName[0] == '\u0002')
                        {
                            if (depth < 1) throw new UnsupportedCompiledFunctionException();
                            after = depth;
                        }
                        else if (fieldName.Length > 0 && fieldName[0] == '\u0003')
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }
                        else
                        {
                            if (depth < 2) throw new UnsupportedCompiledFunctionException();
                            after = depth - 2;
                        }

                        break;
                    }
                    case OpCode.GetIndex:
                        if (depth < 2) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        break;
                    case OpCode.NewList:
                        if (ins.IntOperand != 0) throw new UnsupportedCompiledFunctionException();
                        after = depth + 1;
                        break;
                    case OpCode.Jump:
                        fallsThrough = false;
                        branchTarget = ins.IntOperand;
                        targetDepth = depth;
                        after = depth;
                        break;
                    case OpCode.JumpIfFalse:
                    case OpCode.JumpIfTrue:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        branchTarget = ins.IntOperand;
                        targetDepth = after;
                        break;
                    case OpCode.JumpIfFalseStrict:
                        throw new UnsupportedCompiledFunctionException();
                    case OpCode.BranchIfNotEqual:
                    case OpCode.BranchIfEqual:
                    case OpCode.BranchIfGreaterEqual:
                    case OpCode.BranchIfGreater:
                    case OpCode.BranchIfLessEqual:
                    case OpCode.BranchIfLess:
                        if (depth < 2) throw new UnsupportedCompiledFunctionException();
                        after = depth - 2;
                        branchTarget = ins.IntOperand;
                        targetDepth = after;
                        break;
                    case OpCode.Call:
                    {
                        if (ins.Operand is not object[] operands || operands.Length < 2 ||
                            operands[0] is not int argCount || operands[1] is not string)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        if (argCount > 8 || depth < argCount)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        after = depth - argCount + 1;
                        break;
                    }
                    case OpCode.CallDynamic:
                    {
                        int argCount = ins.IntOperand;
                        if (argCount > 4 || depth < argCount + 1)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        after = depth - argCount;
                        break;
                    }
                    case OpCode.CallMethod:
                    {
                        if (ins.Operand is not object[] operands || operands.Length != 2 ||
                            operands[0] is not int argCount || operands[1] is not string)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        if (argCount < 1 || argCount > 4 || depth < argCount)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        after = depth - argCount + 1;
                        break;
                    }
                    case OpCode.Return:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        fallsThrough = false;
                        after = depth - 1;
                        break;
                    case OpCode.ReturnVoid:
                        fallsThrough = false;
                        after = depth;
                        break;
                    default:
                        throw new UnsupportedCompiledFunctionException();
                }

                if (branchTarget >= 0)
                {
                    SetDepth(branchTarget, targetDepth);
                }

                if (fallsThrough && index + 1 < count)
                {
                    SetDepth(index + 1, after);
                }
            }

            var incoming = BuildIncomingJumpCounts(instructions);
            for (int i = 0; i < count; i++)
            {
                if (depths[i] < 0) continue;
                var ins = instructions[i];
                if (ins.OpCode == OpCode.MarkAnnotationActive && ins.Operand is not string)
                {
                    throw new UnsupportedCompiledFunctionException();
                }

                if (ins.OpCode == OpCode.LoadAnnotationCleared &&
                    !TryGetGuardPattern(instructions, incoming, i, out _, out _))
                {
                    throw new UnsupportedCompiledFunctionException();
                }
            }

            return depths;
        }

        private readonly record struct GuardPattern(
            int GuardIndex,
            int AssertIndex,
            Instruction AssertInstruction,
            int StoreIndex,
            Instruction StoreInstruction,
            bool IsLocal,
            int LocalIndex,
            string TypeName,
            string VariableName);

        private void EmitInstruction(
            Instruction[] instructions,
            int[] incomingJumps,
            int index,
            int depth,
            Instruction instruction,
            CompiledFunction self,
            HashSet<int> skipIndices)
        {
            switch (instruction.OpCode)
            {
                case OpCode.Nop:
                case OpCode.ExecuteDefers:
                    break;

                case OpCode.LoadConst:
                    _il.Emit(OpCodes.Ldarg_S, (byte)4);
                    _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                    _il.Emit(OpCodes.Callvirt, ConstantPoolGetValue);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadLocal:
                    if (self.HasUpValueLocals)
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Call, HLoadLocal);
                    }
                    else
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Ldelem, typeof(VmValue));
                    }

                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.StoreLocal:
                    if (self.HasUpValueLocals)
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Call, HStoreLocal);
                    }
                    else
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Stelem, typeof(VmValue));
                    }

                    break;

                case OpCode.LoadNull:
                    _il.Emit(OpCodes.Ldnull);
                    _il.Emit(OpCodes.Call, FromObjectMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadTrue:
                    _il.Emit(OpCodes.Ldc_I4_1);
                    _il.Emit(OpCodes.Call, FromBoolMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadFalse:
                    _il.Emit(OpCodes.Ldc_I4_0);
                    _il.Emit(OpCodes.Call, FromBoolMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadGlobal:
                    EmitLoadGlobalInline(index, depth);
                    break;

                case OpCode.StoreGlobal:
                    EmitStoreGlobalInline(index, depth - 1);
                    break;

                case OpCode.Pop:
                    break;

                case OpCode.Dup:
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadAnnotationCleared:
                    if (!TryGetGuardPattern(instructions, incomingJumps, index, out var guardPattern, out _))
                    {
                        throw new UnsupportedCompiledFunctionException();
                    }

                    EmitGuardStore(guardPattern, depth, self);
                    skipIndices.Add(index + 1);
                    skipIndices.Add(index + 2);
                    skipIndices.Add(index + 3);
                    break;

                case OpCode.AssertType:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HAssertType);
                    break;

                case OpCode.MarkAnnotationActive:
                    if (instruction.Operand is not string)
                    {
                        throw new UnsupportedCompiledFunctionException();
                    }

                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_3);
                    _il.Emit(OpCodes.Call, HMarkAnnotationActive);
                    break;

                case OpCode.Add:
                    EmitInlineIntArithmetic(VmAdd, depth - 2, depth - 2, depth - 1);
                    break;
                case OpCode.Sub:
                    EmitInlineIntArithmetic(VmSub, depth - 2, depth - 2, depth - 1);
                    break;
                case OpCode.Mul:
                    EmitInlineIntArithmetic(VmMul, depth - 2, depth - 2, depth - 1);
                    break;
                case OpCode.Mod:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 2]);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HMod);
                    EmitRefreshConcurrencyFlag();
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth - 2]);
                    break;

                case OpCode.AddLocals:
                case OpCode.SubLocals:
                case OpCode.MulLocals:
                case OpCode.AddLocalConst:
                case OpCode.SubLocalConst:
                    EmitGenericLocalArithmetic(instruction, depth);
                    break;

                case OpCode.Equal:
                case OpCode.NotEqual:
                case OpCode.Greater:
                case OpCode.Less:
                case OpCode.GreaterEqual:
                case OpCode.LessEqual:
                    EmitComparisonValue(instruction.OpCode, depth - 2, depth - 2, depth - 1);
                    break;

                case OpCode.Jump:
                    _il.Emit(OpCodes.Br, _labels[instruction.IntOperand]);
                    break;

                case OpCode.JumpIfFalse:
                case OpCode.JumpIfTrue:
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, VmToBool);
                    _il.Emit(instruction.OpCode == OpCode.JumpIfTrue ? OpCodes.Brtrue : OpCodes.Brfalse,
                        _labels[instruction.IntOperand]);
                    break;

                case OpCode.BranchIfNotEqual:
                case OpCode.BranchIfEqual:
                case OpCode.BranchIfGreaterEqual:
                case OpCode.BranchIfGreater:
                case OpCode.BranchIfLessEqual:
                case OpCode.BranchIfLess:
                    EmitConditionalBranch(instruction.OpCode, _labels[instruction.IntOperand],
                        depth - 2, depth - 1);
                    break;

                case OpCode.Call:
                    EmitCallInstruction(instructions, index, depth);
                    EmitRefreshConcurrencyFlag();
                    break;

                case OpCode.CallDynamic:
                {
                    int argCount = instruction.IntOperand;
                    int funcSlot = depth - argCount - 1;
                    if (index < _inlineDynamicCallTargets.Length &&
                        _inlineDynamicCallTargets[index] is { } inlineDynamicTarget &&
                        TryEmitGuardedInlineDynamicCall(index, instruction, inlineDynamicTarget, argCount, funcSlot))
                    {
                        EmitRefreshConcurrencyFlag();
                        break;
                    }

                    EmitCompiledDynamicCall(index, instruction, argCount, funcSlot);
                    EmitRefreshConcurrencyFlag();
                    break;
                }

                case OpCode.CallMethod:
                {
                    var operands = (object[])instruction.Operand!;
                    int argCount = (int)operands[0];
                    int receiverSlot = depth - argCount;
                    if (TryEmitGuardedInlineMethod(instructions, index, argCount, receiverSlot))
                    {
                        break;
                    }

                    var method = HCallMethod[argCount - 1];
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldarg_S, (byte)4);
                    for (int k = 0; k < argCount; k++)
                    {
                        _il.Emit(OpCodes.Ldloc, _stackLocals[receiverSlot + k]);
                    }

                    _il.Emit(OpCodes.Call, method);
                    _il.Emit(OpCodes.Stloc, _stackLocals[receiverSlot]);
                    EmitRefreshConcurrencyFlag();
                    break;
                }

                case OpCode.Return:
                    EmitReturn(index, depth);
                    break;

                case OpCode.ReturnVoid:
                    _il.Emit(OpCodes.Ldarg_S, (byte)6);
                    _il.Emit(OpCodes.Initobj, typeof(VmValue));
                    _il.Emit(OpCodes.Ldc_I4_0);
                    _il.Emit(OpCodes.Ret);
                    break;

                case OpCode.NewObject:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Call, HNewObject);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.GetField:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HGetField);
                    EmitRefreshConcurrencyFlag();
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth - 1]);
                    break;

                case OpCode.SetField:
                {
                    string fieldName = (string)instruction.Operand!;
                    if (fieldName.Length > 0 && fieldName[0] == '\u0002')
                    {
                        var skip = _il.DefineLabel();
                        EmitLoadKindAddress(depth - 1);
                        _il.Emit(OpCodes.Ldfld, KindField);
                        _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Object);
                        _il.Emit(OpCodes.Bne_Un, skip);
                        _il.Emit(OpCodes.Ldarg_1);
                        EmitLoadInstruction(index);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Call, HValidateRequired);
                        _il.MarkLabel(skip);
                    }
                    else
                    {
                        _il.Emit(OpCodes.Ldarg_1);
                        EmitLoadInstruction(index);
                        _il.Emit(OpCodes.Ldarg_S, (byte)5);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 2]);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Call, HSetField);
                        EmitRefreshConcurrencyFlag();
                    }

                    break;
                }

                case OpCode.GetIndex:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 2]);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HGetIndex);
                    EmitRefreshConcurrencyFlag();
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth - 2]);
                    break;

                case OpCode.NewList:
                    _il.Emit(OpCodes.Ldc_I4_0);
                    _il.Emit(OpCodes.Newobj, ListCtor);
                    _il.Emit(OpCodes.Call, FromReferenceMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.MakeFunction:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Call, HMakeFunction);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.MakeClosure:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldarg_S, (byte)4);
                    _il.Emit(OpCodes.Ldarg_2);
                    _il.Emit(OpCodes.Ldarg_3);
                    _il.Emit(OpCodes.Call, HMakeClosure);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadThis:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_3);
                    _il.Emit(OpCodes.Ldarg_2);
                    _il.Emit(OpCodes.Call, HLoadThis);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                default:
                    throw new UnsupportedCompiledFunctionException();
            }
        }

    }
}
