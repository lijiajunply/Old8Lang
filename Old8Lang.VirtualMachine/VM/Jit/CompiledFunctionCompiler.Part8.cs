using System.Reflection;
using System.Reflection.Emit;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from CompiledFunctionCompiler.Part2.</summary>
public partial class VirtualMachine
{
private sealed partial class CompiledFunctionCompiler
{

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
