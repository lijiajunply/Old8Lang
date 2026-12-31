using System.Linq.Expressions;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode.Core;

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
                    Emit(Expression.Assign(
                        _stackLocals[depth],
                        Expression.Call(_constantPoolParam, ConstantPoolGetValue, Expression.Constant(instruction.IntOperand))));
                    break;

                case OpCode.LoadLocal:
                {
                    Expression value = self.HasUpValueLocals
                        ? Expression.Call(HLoadLocal, _localsParam, Expression.Constant(instruction.IntOperand))
                        : Expression.ArrayIndex(_localsParam, Expression.Constant(instruction.IntOperand));
                    Emit(Expression.Assign(_stackLocals[depth], value));
                    break;
                }

                case OpCode.StoreLocal:
                    Emit(BuildStoreLocalDirect(instruction.IntOperand, depth - 1, self));
                    break;

                case OpCode.LoadNull:
                    Emit(Expression.Assign(_stackLocals[depth], Expression.Call(FromObjectMethod, NullObject)));
                    break;

                case OpCode.LoadTrue:
                    Emit(Expression.Assign(_stackLocals[depth], Expression.Call(FromBoolMethod, TrueConst)));
                    break;

                case OpCode.LoadFalse:
                    Emit(Expression.Assign(_stackLocals[depth], Expression.Call(FromBoolMethod, FalseConst)));
                    break;

                case OpCode.LoadGlobal:
                    Emit(BuildLoadGlobalInline(index, depth));
                    break;

                case OpCode.StoreGlobal:
                    Emit(BuildStoreGlobalInline(index, depth - 1));
                    break;

                case OpCode.Pop:
                    break;

                case OpCode.Dup:
                    Emit(Expression.Assign(_stackLocals[depth], _stackLocals[depth - 1]));
                    break;

                case OpCode.LoadAnnotationCleared:
                    if (!TryGetGuardPattern(instructions, incomingJumps, index, out var guardPattern, out _))
                    {
                        throw new UnsupportedCompiledFunctionException();
                    }

                    Emit(BuildGuardStore(guardPattern, depth, self));
                    skipIndices.Add(index + 1);
                    skipIndices.Add(index + 2);
                    skipIndices.Add(index + 3);
                    break;

                case OpCode.AssertType:
                    Emit(Expression.Assign(
                        _stackLocals[depth - 1],
                        Expression.Call(
                            _vmParam,
                            HAssertType,
                            BuildLoadInstruction(index),
                            _definingFileParam,
                            _stackLocals[depth - 1])));
                    break;

                case OpCode.MarkAnnotationActive:
                    if (instruction.Operand is string)
                    {
                        Emit(Expression.Call(
                            _vmParam,
                            HMarkAnnotationActive,
                            BuildLoadInstruction(index),
                            _closureEnvParam));
                    }
                    else if (instruction.Operand is int)
                    {
                        Emit(Expression.Call(
                            _vmParam,
                            HMarkAnnotationActiveLocal,
                            BuildLoadInstruction(index),
                            _localsParam));
                    }
                    else
                    {
                        throw new UnsupportedCompiledFunctionException();
                    }
                    break;

                case OpCode.Add:
                    Emit(BuildInlineIntArithmetic(VmAdd, depth - 2, depth - 2, depth - 1, BuildLoadInstruction(index)));
                    break;
                case OpCode.Sub:
                    Emit(BuildInlineIntArithmetic(VmSub, depth - 2, depth - 2, depth - 1, BuildLoadInstruction(index)));
                    break;
                case OpCode.Mul:
                    Emit(BuildInlineIntArithmetic(VmMul, depth - 2, depth - 2, depth - 1, BuildLoadInstruction(index)));
                    break;
                case OpCode.Mod:
                    Emit(BuildInlineIntMod(BuildLoadInstruction(index), depth - 2, depth - 2, depth - 1));
                    break;

                case OpCode.AddLocals:
                case OpCode.SubLocals:
                case OpCode.MulLocals:
                case OpCode.AddLocalConst:
                case OpCode.SubLocalConst:
                    Emit(BuildGenericLocalArithmetic(instruction, depth));
                    break;

                case OpCode.Equal:
                case OpCode.NotEqual:
                case OpCode.Greater:
                case OpCode.Less:
                case OpCode.GreaterEqual:
                case OpCode.LessEqual:
                    Emit(BuildComparisonValue(instruction.OpCode, depth - 2, depth - 2, depth - 1));
                    break;

                case OpCode.Jump:
                    Emit(Expression.Goto(_labels[instruction.IntOperand]));
                    break;

                case OpCode.JumpIfFalse:
                case OpCode.JumpIfTrue:
                {
                    Expression cond = Expression.Call(VmToBool, _stackLocals[depth - 1]);
                    if (instruction.OpCode == OpCode.JumpIfFalse)
                    {
                        cond = Expression.Not(cond);
                    }

                    Emit(Expression.IfThen(cond, Expression.Goto(_labels[instruction.IntOperand])));
                    break;
                }

                case OpCode.BranchIfNotEqual:
                case OpCode.BranchIfEqual:
                case OpCode.BranchIfGreaterEqual:
                case OpCode.BranchIfGreater:
                case OpCode.BranchIfLessEqual:
                case OpCode.BranchIfLess:
                    Emit(BuildConditionalBranch(
                        instruction.OpCode,
                        _labels[instruction.IntOperand],
                        depth - 2,
                        depth - 1));
                    break;

                case OpCode.Call:
                    if (EmitCallInstruction(instructions, index, depth))
                    {
                        Emit(BuildRefreshConcurrencyFlag());
                    }
                    break;

                case OpCode.CallDynamic:
                {
                    int argCount = instruction.IntOperand;
                    int funcSlot = depth - argCount - 1;
                    if (index < _inlineDynamicCallTargets.Length &&
                        _inlineDynamicCallTargets[index] is { } inlineDynamicTarget &&
                        TryEmitGuardedInlineDynamicCall(index, instruction, inlineDynamicTarget, argCount, funcSlot))
                    {
                        Emit(BuildRefreshConcurrencyFlag());
                        break;
                    }

                    Emit(BuildCompiledDynamicCall(index, instruction, argCount, funcSlot));
                    Emit(BuildRefreshConcurrencyFlag());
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

                    if (_session?.CreateFeedback(instruction, _vm._globalsOwnerId) is { } feedback)
                    {
                        // 在函数入口取进局部变量：停用采样后，每次调用只剩一次字段读取和判断。
                        var site = DeclareLocal(typeof(CallSiteFeedback), $"site{index}");
                        _statements.Insert(0, Expression.Assign(site, Expression.Constant(feedback)));
                        Emit(Expression.IfThen(
                            Expression.Field(site, nameof(CallSiteFeedback.Active)),
                            Expression.Call(
                                site, nameof(CallSiteFeedback.Observe), Type.EmptyTypes, _stackLocals[receiverSlot])));
                    }

                    if (argCount > 1 && IsTaskCallbackMethod((string)operands[1]))
                    {
                        Emit(Expression.Call(
                            _vmParam, nameof(MarkConcurrentForTaskCallback), Type.EmptyTypes, _stackLocals[receiverSlot]));
                    }

                    EmitDispatchProfile(instruction, argCount, receiverSlot, Emit);
                    var method = HCallMethod[argCount - 1];
                    var callArgs = new Expression[3 + argCount];
                    callArgs[0] = BuildLoadInstruction(index);
                    callArgs[1] = _definingFileParam;
                    callArgs[2] = _constantPoolParam;
                    for (int k = 0; k < argCount; k++)
                    {
                        callArgs[3 + k] = _stackLocals[receiverSlot + k];
                    }

                    Emit(Expression.Assign(
                        _stackLocals[receiverSlot],
                        Expression.Call(_vmParam, method, callArgs)));
                    Emit(BuildRefreshConcurrencyFlag());
                    break;
                }

                case OpCode.Return:
                    EmitReturn(index, depth);
                    break;

                case OpCode.ReturnVoid:
                    Emit(ReturnFalseExpr());
                    break;

                case OpCode.NewObject:
                    Emit(Expression.Assign(
                        _stackLocals[depth],
                        Expression.Call(
                            _vmParam,
                            HNewObject,
                            BuildLoadInstruction(index),
                            _definingFileParam)));
                    break;

                case OpCode.GetField:
                    Emit(Expression.Assign(
                        _stackLocals[depth - 1],
                        Expression.Call(
                            _vmParam,
                            HGetField,
                            BuildLoadInstruction(index),
                            _definingFileParam,
                            _stackLocals[depth - 1])));
                    Emit(BuildRefreshConcurrencyFlag());
                    break;

                case OpCode.SetField:
                {
                    string fieldName = (string)instruction.Operand!;
                    if (fieldName.Length > 0 && fieldName[0] == '\u0002')
                    {
                        Emit(Expression.IfThen(
                            Expression.Equal(Expression.Field(_stackLocals[depth - 1], KindField), ObjectKindConst),
                            Expression.Call(
                                _vmParam,
                                HValidateRequired,
                                BuildLoadInstruction(index),
                                _stackLocals[depth - 1])));
                    }
                    else
                    {
                        Emit(Expression.Call(
                            _vmParam,
                            HSetField,
                            BuildLoadInstruction(index),
                            _definingFileParam,
                            _stackLocals[depth - 2],
                            _stackLocals[depth - 1]));
                        Emit(BuildRefreshConcurrencyFlag());
                    }

                    break;
                }

                case OpCode.GetIndex:
                    Emit(Expression.Assign(
                        _stackLocals[depth - 2],
                        Expression.Call(
                            _vmParam,
                            HGetIndex,
                            BuildLoadInstruction(index),
                            _definingFileParam,
                            _stackLocals[depth - 2],
                            _stackLocals[depth - 1])));
                    Emit(BuildRefreshConcurrencyFlag());
                    break;

                case OpCode.NewList:
                    Emit(Expression.Assign(
                        _stackLocals[depth],
                        Expression.Call(FromReferenceMethod, Expression.New(ListCtor, ZeroIntConst))));
                    break;

                case OpCode.MakeFunction:
                    Emit(Expression.Assign(
                        _stackLocals[depth],
                        Expression.Call(
                            _vmParam,
                            HMakeFunction,
                            BuildLoadInstruction(index),
                            _definingFileParam)));
                    break;

                case OpCode.MakeClosure:
                    Emit(Expression.Assign(
                        _stackLocals[depth],
                        Expression.Call(
                            _vmParam,
                            HMakeClosure,
                            BuildLoadInstruction(index),
                            _definingFileParam,
                            _constantPoolParam,
                            _localsParam,
                            _closureEnvParam)));
                    break;

                case OpCode.LoadThis:
                    Emit(Expression.Assign(
                        _stackLocals[depth],
                        Expression.Call(
                            _vmParam,
                            HLoadThis,
                            BuildLoadInstruction(index),
                            _closureEnvParam,
                            _localsParam)));
                    break;

                default:
                    throw new UnsupportedCompiledFunctionException();
            }
        }
    }
}
