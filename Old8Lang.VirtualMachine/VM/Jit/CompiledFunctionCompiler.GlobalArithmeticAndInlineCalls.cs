using System.Linq.Expressions;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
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

            var slow = Expression.Label("fusedGlobalSlow");
            var done = Expression.Label("fusedGlobalDone");
            var slot = _stackLocals[depth];
            Expression rawBits = Expression.Field(slot, RawBitsField);
            Expression longOp = arithmetic.OpCode == OpCode.Add
                ? Expression.Add(rawBits, Expression.Constant((long)constant))
                : Expression.Subtract(rawBits, Expression.Constant((long)constant));

            Emit(Expression.Block(
                BuildLoadGlobalInline(index, depth),
                Expression.IfThen(
                    Expression.NotEqual(Expression.Field(slot, KindField), IntKindConst),
                    Expression.Goto(slow)),
                Expression.Assign(_tempLong, longOp),
                Expression.IfThen(
                    Expression.OrElse(
                        Expression.GreaterThan(_tempLong, IntMaxLongConst),
                        Expression.LessThan(_tempLong, IntMinLongConst)),
                    Expression.Goto(slow)),
                Expression.Assign(slot, Expression.Call(FromIntMethod, Expression.Convert(_tempLong, typeof(int)))),
                BuildStoreGlobalInline(guard.StoreIndex, depth),
                Expression.Goto(done),
                Expression.Label(slow),
                Expression.Assign(_stackLocals[depth + 1], Expression.Call(FromIntMethod, Expression.Constant(constant))),
                BuildInlineIntArithmetic(
                    arithmetic.OpCode == OpCode.Add ? VmAdd : VmSub,
                    depth,
                    depth,
                    depth + 1,
                    BuildLoadInstruction(index + 2)),
                BuildGuardStore(guard, depth + 1, self),
                Expression.Label(done)));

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

        private Expression? BuildGuardParameterKindCondition(int argSlot, FunctionMetadata.FastParameterTypeKind kind)
        {
            if (kind is FunctionMetadata.FastParameterTypeKind.None
                or FunctionMetadata.FastParameterTypeKind.Any
                or FunctionMetadata.FastParameterTypeKind.Object)
            {
                return null;
            }

            var kindExpr = Expression.Field(_stackLocals[argSlot], KindField);
            if (kind == FunctionMetadata.FastParameterTypeKind.Double)
            {
                return Expression.OrElse(
                    Expression.Equal(kindExpr, DoubleKindConst),
                    Expression.Equal(kindExpr, IntKindConst));
            }

            ConstantExpression expected = kind switch
            {
                FunctionMetadata.FastParameterTypeKind.Int => IntKindConst,
                FunctionMetadata.FastParameterTypeKind.Bool => BoolKindConst,
                FunctionMetadata.FastParameterTypeKind.Char => CharKindConst,
                _ => ObjectKindConst
            };
            return Expression.Equal(kindExpr, expected);
        }

        private Expression BuildCompiledDynamicCall(int index, Instruction instruction, int argCount, int funcSlot)
        {
            _ = instruction;
            var method = HCallDynamic[argCount];
            var callArgs = new Expression[4 + argCount];
            callArgs[0] = BuildLoadInstruction(index);
            callArgs[1] = _definingFileParam;
            callArgs[2] = _constantPoolParam;
            for (int k = 0; k <= argCount; k++)
            {
                callArgs[3 + k] = _stackLocals[funcSlot + k];
            }

            return Expression.Assign(_stackLocals[funcSlot], Expression.Call(_vmParam, method, callArgs));
        }

        private bool TryEmitGuardedInlineDynamicCall(
            int index,
            Instruction instruction,
            FunctionMetadata target,
            int argCount,
            int funcSlot)
        {
            if (!TryChargeInline(target))
            {
                return false;
            }

            // 守卫：被调值必须是该目标函数元数据（无捕获环境的裸函数）。
            Expression guardCond = Expression.AndAlso(
                Expression.Equal(Expression.Field(_stackLocals[funcSlot], KindField), ObjectKindConst),
                Expression.ReferenceEqual(
                    Expression.Field(_stackLocals[funcSlot], ObjectRefField),
                    Expression.Constant(target, typeof(object))));

            for (int i = 0; i < argCount; i++)
            {
                if (BuildGuardParameterKindCondition(funcSlot + 1 + i, target.GetFastParameterTypeKind(i)) is { } paramCond)
                {
                    guardCond = Expression.AndAlso(guardCond, paramCond);
                }
            }

            var done = Expression.Label("inlineDynDone");
            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = funcSlot + 1 + i;
            }

            var inlineStmts = new List<Expression>();
            bool terminated = BuildInlineFunctionCore(
                target,
                instruction,
                sourceSlots,
                funcSlot,
                skipReceiver: false,
                done,
                inlineStmts);
            if (!terminated)
            {
                inlineStmts.Add(BuildVoidResultToStackSlot(funcSlot));
                inlineStmts.Add(Expression.Goto(done));
            }

            inlineStmts.Add(Expression.Label(done));

            Emit(Expression.IfThenElse(
                guardCond,
                Expression.Block(inlineStmts),
                BuildCompiledDynamicCall(index, instruction, argCount, funcSlot)));
            return true;
        }

        /// <summary>生成一次调用语句；返回调用后是否需要刷新并发标志。</summary>
        private bool EmitCallInstruction(Instruction[] instructions, int index, int depth)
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
                    return false;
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

                var pureEager = _session is null && !directTarget.RequiresCallStackCheck;
                var callArgs = new Expression[(pureEager ? 5 : 6) + argCount];
                callArgs[0] = BuildLoadInstruction(index);
                callArgs[1] = _definingFileParam;
                callArgs[2] = _constantPoolParam;
                callArgs[3] = BuildDirectTarget(directTarget);
                callArgs[4] = _isConcurrentLocal;
                if (!pureEager)
                {
                    callArgs[5] = Expression.Constant(_session is null);
                }
                for (int k = 0; k < argCount; k++)
                {
                    callArgs[(pureEager ? 5 : 6) + k] = _stackLocals[funcSlot + k];
                }

                Emit(Expression.Assign(
                    _stackLocals[funcSlot],
                    Expression.Call(_vmParam, (pureEager ? HInvokeDirectPure : HInvokeDirect)[argCount], callArgs)));
                return MayChangeConcurrency(directTargetFunction);
            }

            if (argCount > 4)
            {
                throw new UnsupportedCompiledFunctionException();
            }

            var byNameArgs = new Expression[6 + argCount];
            byNameArgs[0] = BuildLoadInstruction(index);
            byNameArgs[1] = _selfParam;
            byNameArgs[2] = _definingFileParam;
            byNameArgs[3] = _constantPoolParam;
            byNameArgs[4] = _closureEnvParam;
            byNameArgs[5] = _localsParam;
            for (int k = 0; k < argCount; k++)
            {
                byNameArgs[6 + k] = _stackLocals[funcSlot + k];
            }

            Emit(Expression.Assign(_stackLocals[funcSlot], Expression.Call(_vmParam, HInvokeByName[argCount], byNameArgs)));
            return true;
        }

        /// <summary>
        /// 参数仅为数值/布尔/字符且只含局部变量、比较、跳转与算术的函数取不到用户对象，
        /// 执行期间不会开启并发全局；调用后可省掉一次易失读。其余函数保守返回 true。
        /// </summary>
        private bool MayChangeConcurrency(FunctionMetadata function)
        {
            // 目前只有主文件函数会被编译；其他文件的常量池不同，不能按主文件索引读取。
            if (!_vm.IsFunctionInMainBytecodeFile(function))
            {
                return true;
            }

            if (!function.TryGetPositionalFastCallTypeKinds(function.Parameters.Count, out var kinds) ||
                Array.Exists(kinds, static kind => kind is not (
                    FunctionMetadata.FastParameterTypeKind.Int or FunctionMetadata.FastParameterTypeKind.Double or
                    FunctionMetadata.FastParameterTypeKind.Bool or FunctionMetadata.FastParameterTypeKind.Char)))
            {
                return true;
            }

            foreach (var instruction in function.GetInstructionArray())
            {
                if (instruction.OpCode == OpCode.LoadConst &&
                    _vm._bytecodeFile.ConstantPool.GetConstant(instruction.IntOperand) is object[] or string[])
                {
                    // 数组常量可能与重载运算等交互，保守按可执行用户代码处理。
                    return true;
                }

                switch (instruction.OpCode)
                {
                    case OpCode.Nop:
                    case OpCode.LoadConst:
                    case OpCode.LoadLocal:
                    case OpCode.StoreLocal:
                    case OpCode.LoadNull:
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    case OpCode.Pop:
                    case OpCode.Dup:
                    case OpCode.LoadAnnotationCleared:
                    case OpCode.AssertType:
                    case OpCode.Add:
                    case OpCode.Sub:
                    case OpCode.Mul:
                    case OpCode.Mod:
                    case OpCode.Neg:
                    case OpCode.AddLocals:
                    case OpCode.SubLocals:
                    case OpCode.MulLocals:
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                    case OpCode.Equal:
                    case OpCode.NotEqual:
                    case OpCode.Greater:
                    case OpCode.Less:
                    case OpCode.GreaterEqual:
                    case OpCode.LessEqual:
                    case OpCode.Jump:
                    case OpCode.JumpIfFalse:
                    case OpCode.JumpIfTrue:
                    case OpCode.JumpIfFalseStrict:
                    case OpCode.BranchIfNotEqual:
                    case OpCode.BranchIfEqual:
                    case OpCode.BranchIfGreaterEqual:
                    case OpCode.BranchIfGreater:
                    case OpCode.BranchIfLessEqual:
                    case OpCode.BranchIfLess:
                    case OpCode.ExecuteDefers:
                    case OpCode.Return:
                    case OpCode.ReturnVoid:
                        break;
                    default:
                        return true;
                }
            }

            return false;
        }

        /// <summary>可共享构建从 self 读取目标，使方法体不嵌入本虚拟机的分层状态。</summary>
        private Expression BuildDirectTarget(CompiledFunction target)
        {
            if (_session is not { SharesTier1: true })
            {
                return Expression.Constant(target, typeof(CompiledFunction));
            }

            var slot = _directTargets.IndexOf(target);
            if (slot < 0)
            {
                slot = _directTargets.Count;
                _directTargets.Add(target);
            }

            return Expression.ArrayIndex(
                Expression.Field(_selfParam, nameof(CompiledFunction.DirectTargets)), Expression.Constant(slot));
        }

        private void EmitReturn(int index, int depth)
        {
            var returnType = _currentFunction!.ReturnType;
            bool hasReturnCheck = !string.IsNullOrEmpty(returnType) &&
                                  !returnType.Equals("void", StringComparison.OrdinalIgnoreCase) &&
                                  !returnType.Equals("any", StringComparison.OrdinalIgnoreCase) &&
                                  !returnType.Equals("object", StringComparison.OrdinalIgnoreCase);
            bool isFastInt = hasReturnCheck && returnType.Equals("int", StringComparison.OrdinalIgnoreCase);

            if (isFastInt)
            {
                Emit(Expression.IfThen(
                    Expression.NotEqual(Expression.Field(_stackLocals[depth - 1], KindField), IntKindConst),
                    BuildValidateReturnCall(index, depth - 1)));
            }
            else if (hasReturnCheck)
            {
                Emit(BuildValidateReturnCall(index, depth - 1));
            }

            Emit(ReturnTrueExpr(_stackLocals[depth - 1]));
        }
    }
}
