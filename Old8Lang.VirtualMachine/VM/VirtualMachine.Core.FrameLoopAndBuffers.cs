using System.Runtime.ExceptionServices;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;
using System.Runtime.CompilerServices;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
    /// <summary>
    /// 已取分支的目标；目标不晚于源指令时消耗一次回跳额度，恰好用尽时标记函数达标。
    /// 额度停在 0，超长循环不会让它回绕成正数。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TakeBranch(int target, int nextIp, ref int backEdgeQuota, FunctionTierState? observedTier)
    {
        return target < nextIp && backEdgeQuota > 0 && --backEdgeQuota == 0
            ? OnBackEdgesExhausted(target, observedTier)
            : target;
    }

    private void ExecuteFrameLoop(CallFrame frame, VmStack stack, FunctionTierState? observedTier)
    {
        var function = frame.Function;
        var instructionArray = function.GetInstructionArray();
        var instructionCount = instructionArray.Length;
        // 求值栈是 ThreadLocal 属性，逐指令访问要走一次线程本地查找。
        // 同一次 ExecuteFrameLoop 内当前线程与常量池不会变化，把它们提到循环外，
        // 同时将 try/catch 外提到热 while 循环之外、使用 Instruction[] 与局部寄存器 ip，
        // 让 RyuJIT 在热循环内保持寄存器分配并消除逐指令的堆字段写入与 List 索引器开销。
        // 未被观察的帧额度为 0，不计数。
        var grantedBackEdges = observedTier?.RemainingBackEdges(_jitPolicy.BackEdgeThreshold) ?? 0;
        var backEdgeQuota = grantedBackEdges;
        var locals = frame.Locals;
        var definingFile = frame.DefiningFile ?? ResolveFunctionBytecodeFile(function, frame.ConstantPool);
        var constantPool = frame.ConstantPool ?? definingFile.ConstantPool;
        var closureEnv = frame.ClosureEnvironment is { IsEmpty: false } env ? env : null;
        while (frame.IP < instructionCount)
        {
            int ip = frame.IP;
            try
            {
                while ((uint)ip < (uint)instructionCount)
                {
                    var instruction = instructionArray[ip++];

                    if (_toolingEnabled)
                    {
                        frame.IP = ip;
                        ProbeInstruction(instruction, frame);
                        ip = frame.IP;
                    }

                    // 极热指令内联分发：省掉 ExecuteInstruction 的一层 switch 与一次方法调用。
                    // 语义与各分派方法完全一致，未覆盖的指令仍走 ExecuteInstruction。
                    switch (instruction.OpCode)
                {
                    case OpCode.LoadConst:
                        stack.Push(constantPool.GetConstantValue(instruction.IntOperand));
                        continue;

                    case OpCode.LoadLocal:
                    {
                        var localValue = locals[instruction.IntOperand];
                        stack.Push(localValue.Kind == VmValueKind.UpValue ? localValue.AsUpValue.Value : localValue);
                        continue;
                    }

                    case OpCode.StoreLocal:
                    {
                        int localIndex = instruction.IntOperand;
                        var localValue = stack.Pop();
                        if (locals[localIndex].Kind == VmValueKind.UpValue)
                        {
                            locals[localIndex].AsUpValue.Value = localValue;
                        }
                        else
                        {
                            locals[localIndex] = localValue;
                        }

                        continue;
                    }

                    case OpCode.RefreshLocalBinding:
                    {
                        int localIndex = instruction.IntOperand;
                        if (locals[localIndex].Kind == VmValueKind.UpValue)
                        {
                            locals[localIndex] = VmValue.FromUpValue(new UpValueCell(locals[localIndex].AsUpValue.Value));
                        }

                        continue;
                    }

                    case OpCode.LoadGlobal:
                    {
                        var varName = (string)instruction.Operand!;
                        // 闭包环境优先：捕获了同名变量的帧必须读闭包里的值，不能走槽位缓存。
                        if (closureEnv != null)
                        {
                            int hint = instruction.CachedClosureSlotIndex;
                            if (hint >= 0 && closureEnv.TryGetLocalVmValueByHint(hint, varName, out var hintedVal))
                            {
                                stack.Push(hintedVal);
                                continue;
                            }

                            if (closureEnv.TryGetLocalIndex(varName, out var foundIdx))
                            {
                                instruction.CachedClosureSlotIndex = foundIdx;
                                stack.Push(closureEnv.GetLocalVmValue(foundIdx));
                                continue;
                            }

                            stack.Push(ResolveGlobalVmValue(closureEnv, varName, instruction));
                            continue;
                        }

                        var slot = instruction.CachedGlobalSlot;
                        if (slot == null || slot.Owner != _globalsOwnerId)
                        {
                            if (!_globals.ContainsKey(varName) &&
                                TryResolveDefiningFileClass(frame, varName, out var localClass))
                            {
                                stack.PushObject(localClass);
                                continue;
                            }

                            slot = ResolveGlobalSlot(varName, instruction);
                            instruction.CachedGlobalSlot = slot;
                        }

                        stack.Push(slot.GetValue());
                        continue;
                    }

                    case OpCode.StoreGlobal:
                    {
                        var varName = (string)instruction.Operand!;
                        var globalValue = stack.Pop();
                        if (closureEnv == null)
                        {
                            var slot = instruction.CachedGlobalSlot;
                            if (slot == null || slot.Owner != _globalsOwnerId)
                            {
                                slot = GetOrCreateGlobalSlot(varName);
                                instruction.CachedGlobalSlot = slot;
                            }

                            slot.SetValue(globalValue);
                            slot.LastStoreLine = instruction.LineNumber ?? 0;
                            slot.LastStoreColumn = instruction.ColumnNumber ?? 0;
                            slot.LastStoreFromNested = !IsMainExecutionFrame(frame);
                            // 本文件顶层重新赋值后，原先的模块导入别名不再成立
                            ClearImportedGlobalAlias(varName);
                            continue;
                        }

                        int hint = instruction.CachedClosureSlotIndex;
                        if (hint >= 0 && closureEnv.TrySetLocalVmValueByHint(hint, varName, globalValue))
                        {
                            continue;
                        }

                        if (closureEnv.TryGetLocalIndex(varName, out var foundIdx))
                        {
                            instruction.CachedClosureSlotIndex = foundIdx;
                            closureEnv.GetLocalCell(foundIdx).Value = globalValue;
                            continue;
                        }

                        // 被父级闭包捕获的名字写进共享单元；否则写全局表。
                        if (!closureEnv.TrySetVmValue(varName, globalValue))
                        {
                            SetGlobalVmValueAt(varName, globalValue, instruction, !IsMainExecutionFrame(frame));
                        }

                        continue;
                    }

                    case OpCode.LoadNull:
                        stack.PushNull();
                        continue;

                    case OpCode.LoadTrue:
                        stack.PushBool(true);
                        continue;

                    case OpCode.LoadFalse:
                        stack.PushBool(false);
                        continue;

                    case OpCode.Pop:
                        stack.PopDiscard();
                        continue;

                    case OpCode.Dup:
                        stack.Dup();
                        continue;

                    case OpCode.Add:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            long sum = (long)a.AsInt + b.AsInt;
                            if (sum is > int.MaxValue or < int.MinValue)
                                throw new OverflowError(GetPosition(instruction), "整数加法");
                            stack.Push(VmValue.FromInt((int)sum));
                        }
                        else
                        {
                            stack.Push(Add(a, b, instruction));
                        }
                        continue;
                    }

                    case OpCode.Sub:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Sub(a, b, instruction));
                        continue;
                    }

                    case OpCode.Mul:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Mul(a, b, instruction));
                        continue;
                    }

                    case OpCode.Mod:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Mod(a, b, instruction));
                        continue;
                    }

                    case OpCode.Div:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.Push(Div(a, b, instruction));
                        continue;
                    }

                    case OpCode.Neg:
                    {
                        var a = stack.Pop();
                        stack.Push(Neg(a, instruction));
                        continue;
                    }

                    case OpCode.IncLocal:
                    {
                        int localIdx = instruction.IntOperand;
                        var cur = locals[localIdx];
                        if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MaxValue)
                        {
                            locals[localIdx] = VmValue.FromInt(cur.AsInt + 1);
                        }
                        else if (cur.Kind == VmValueKind.UpValue)
                        {
                            var uv = cur.AsUpValue;
                            var uvVal = uv.Value;
                            uv.Value = uvVal.Kind == VmValueKind.Int && uvVal.AsInt != int.MaxValue
                                ? VmValue.FromInt(uvVal.AsInt + 1)
                                : Add(uvVal, VmValue.FromInt(1), instruction);
                        }
                        else
                        {
                            locals[localIdx] = Add(cur, VmValue.FromInt(1), instruction);
                        }
                        continue;
                    }

                    case OpCode.DecLocal:
                    {
                        int localIdx = instruction.IntOperand;
                        var cur = locals[localIdx];
                        if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MinValue)
                        {
                            locals[localIdx] = VmValue.FromInt(cur.AsInt - 1);
                        }
                        else if (cur.Kind == VmValueKind.UpValue)
                        {
                            var uv = cur.AsUpValue;
                            var uvVal = uv.Value;
                            uv.Value = uvVal.Kind == VmValueKind.Int && uvVal.AsInt != int.MinValue
                                ? VmValue.FromInt(uvVal.AsInt - 1)
                                : Sub(uvVal, VmValue.FromInt(1), instruction);
                        }
                        else
                        {
                            locals[localIdx] = Sub(cur, VmValue.FromInt(1), instruction);
                        }
                        continue;
                    }

                    case OpCode.AddLocalConst:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var lv = locals[(packed >> 16) & 0xFFFF];
                        if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                        var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                        stack.Push(Add(lv, cv, instruction));
                        continue;
                    }

                    case OpCode.SubLocalConst:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var lv = locals[(packed >> 16) & 0xFFFF];
                        if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                        var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                        stack.Push(Sub(lv, cv, instruction));
                        continue;
                    }

                    case OpCode.AddLocals:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var la = locals[(packed >> 16) & 0xFFFF];
                        if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                        var lb = locals[packed & 0xFFFF];
                        if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                        stack.Push(Add(la, lb, instruction));
                        continue;
                    }

                    case OpCode.SubLocals:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var la = locals[(packed >> 16) & 0xFFFF];
                        if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                        var lb = locals[packed & 0xFFFF];
                        if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                        stack.Push(Sub(la, lb, instruction));
                        continue;
                    }

                    case OpCode.MulLocals:
                    {
                        if (!_toolingEnabled)
                        {
                            var hint = GetOrBuildIntegerWriteBackFusionHint(function, instructionArray, ip - 1, instruction);
                            if (hint is IntegerWriteBackFusionHint fusion &&
                                TryExecuteIntegerWriteBackFusion(fusion, locals, constantPool, ref ip))
                            {
                                continue;
                            }
                        }

                        int packed = instruction.IntOperand;
                        var la = locals[(packed >> 16) & 0xFFFF];
                        if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                        var lb = locals[packed & 0xFFFF];
                        if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                        stack.Push(Mul(la, lb, instruction));
                        continue;
                    }

                    case OpCode.LoadLocalAddStore:
                    {
                        int packed = instruction.IntOperand;
                        int dst = (packed >> 16) & 0xFFFF;
                        int src = packed & 0xFFFF;
                        var dstVal = locals[dst];
                        var srcVal = locals[src];
                        if (dstVal.Kind == VmValueKind.Int && srcVal.Kind == VmValueKind.Int)
                        {
                            long sum = (long)dstVal.AsInt + srcVal.AsInt;
                            if (sum is > int.MaxValue or < int.MinValue)
                                throw new OverflowError(GetPosition(instruction), "整数加法");
                            locals[dst] = VmValue.FromInt((int)sum);
                            continue;
                        }
                        if (srcVal.Kind == VmValueKind.UpValue) srcVal = srcVal.AsUpValue.Value;
                        if (dstVal.Kind == VmValueKind.UpValue)
                        {
                            dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, srcVal, instruction);
                        }
                        else
                        {
                            locals[dst] = Add(dstVal, srcVal, instruction);
                        }
                        continue;
                    }

                    case OpCode.AddLocalConstStore:
                    {
                        int packed = instruction.IntOperand;
                        int dst = (packed >> 16) & 0xFFFF;
                        var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                        var dstVal = locals[dst];
                        if (dstVal.Kind == VmValueKind.Int && cv.Kind == VmValueKind.Int)
                        {
                            long sum = (long)dstVal.AsInt + cv.AsInt;
                            if (sum is > int.MaxValue or < int.MinValue)
                                throw new OverflowError(GetPosition(instruction), "整数加法");
                            locals[dst] = VmValue.FromInt((int)sum);
                            continue;
                        }
                        if (dstVal.Kind == VmValueKind.UpValue)
                        {
                            dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, cv, instruction);
                        }
                        else
                        {
                            locals[dst] = Add(dstVal, cv, instruction);
                        }
                        continue;
                    }

                    case OpCode.BranchIfNotEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt != b.AsInt) ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        else if (!Equals(a, b))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        continue;
                    }

                    case OpCode.BranchIfEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt == b.AsInt) ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        else if (Equals(a, b))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        continue;
                    }

                    case OpCode.BranchIfGreaterEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt >= b.AsInt) ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        else if (!Less(a, b))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        continue;
                    }

                    case OpCode.BranchIfGreater:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt > b.AsInt) ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        else if (!LessEqual(a, b))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        continue;
                    }

                    case OpCode.BranchIfLessEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt <= b.AsInt) ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        else if (!Greater(a, b))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        continue;
                    }

                    case OpCode.BranchIfLess:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        if (a.Kind == VmValueKind.Int && b.Kind == VmValueKind.Int)
                        {
                            if (a.AsInt < b.AsInt) ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        else if (!GreaterEqual(a, b))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }
                        continue;
                    }

                    case OpCode.Equal:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(Equals(a, b));
                        continue;
                    }

                    case OpCode.NotEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(!Equals(a, b));
                        continue;
                    }

                    case OpCode.Less:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(Less(a, b));
                        continue;
                    }

                    case OpCode.LessEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(LessEqual(a, b));
                        continue;
                    }

                    case OpCode.Greater:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(Greater(a, b));
                        continue;
                    }

                    case OpCode.GreaterEqual:
                    {
                        var b = stack.Pop();
                        var a = stack.Pop();
                        stack.PushBool(GreaterEqual(a, b));
                        continue;
                    }

                    case OpCode.Jump:
                    {
                        int jumpTarget = instruction.IntOperand;
                        // break/continue 被编译成 Jump：跳出 try/catch 区域前必须派发同级 finally
                        if (function.ExceptionTable.Count > 0 && (uint)(ip - 1) < (uint)instructionCount)
                        {
                            var finallyCache = GetJumpFinallyUnwindCache(function, instruction, ip - 1);
                            if (finallyCache.Entries.Length > 0 && JumpLeavesFinallyRegion(finallyCache, jumpTarget))
                            {
                                frame.IP = ip;
                                var outcome = ExecuteFinallysForJump(
                                    frame, function, finallyCache, ref jumpTarget, out var pending);
                                if (outcome == JumpUnwindOutcome.Return)
                                {
                                    if (pending.HasValue)
                                    {
                                        stack.Push(pending.Value);
                                    }

                                    frame.LeftReturnValue = pending.HasValue;
                                    frame.IP = instructionCount;
                                    ip = frame.IP;
                                    continue;
                                }

                                if (outcome == JumpUnwindOutcome.Transferred)
                                {
                                    // finally 内的 throw 已被本帧 catch 捕获，frame.IP 已指向 catch 块
                                    ip = frame.IP;
                                    continue;
                                }
                            }
                        }

                        ip = TakeBranch(jumpTarget, ip, ref backEdgeQuota, observedTier);
                        continue;
                    }

                    case OpCode.JumpIfFalse:
                    {
                        if (!ToBool(stack.Pop()))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }

                        continue;
                    }

                    case OpCode.JumpIfFalseStrict:
                    {
                        // if / elif 等语言级条件：非布尔值抛 TYPE_ERROR
                        if (!ToStrictConditionBool(stack.Pop(), GetPosition(instruction)))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }

                        continue;
                    }

                    case OpCode.JumpIfTrue:
                    {
                        if (ToBool(stack.Pop()))
                        {
                            ip = TakeBranch(instruction.IntOperand, ip, ref backEdgeQuota, observedTier);
                        }

                        continue;
                    }

                    case OpCode.Throw:
                    {
                        frame.IP = ip;
                        var exceptionValue = stack.Pop();
                        NoteThrowPosition(exceptionValue, instruction);
                        MaybePauseOnException(exceptionValue, frame, instruction);
                        if (TryHandleExceptionInline(exceptionValue, frame, function))
                        {
                            // 已交给本帧 catch，探测阶段执行过的 finally 不再由慢路径消费
                            frame.InlineExecutedFinallyStarts = null;
                            ip = frame.IP;
                            continue;
                        }

                        throw CreateVmException(exceptionValue);
                    }

                    case OpCode.Return:
                    {
                        // 返回值已在栈上；声明了非 void 返回类型时走预解析的快速类型检查。
                        if (function.TryGetFastReturnTypeKind(out var retKind))
                        {
                            var returnValue = CoerceDoubleVmValue(function.ReturnType,
                                stack.Count > 0 ? stack.Peek() : VmValue.Null);
                            if (stack.Count > 0 && !returnValue.Equals(stack.Peek()))
                            {
                                stack.PopDiscard();
                                stack.Push(returnValue);
                            }
                            bool matched = retKind != FunctionMetadata.FastParameterTypeKind.Other &&
                                           FastTypeMatches(retKind, returnValue);
                            if (!matched && !CheckTypeMatchInContext(function.ReturnType, returnValue,
                                    instruction.SourceFile, definingFile))
                            {
                                var actualType = GetValueTypeName(returnValue);
                                throw new TypeError(
                                    GetPosition(instruction),
                                    function.ReturnType,
                                    actualType,
                                    $"函数 '{function.Name}' 返回值类型不匹配"
                                );
                            }

                            if (retKind == FunctionMetadata.FastParameterTypeKind.Other)
                            {
                                TypeAliasRuntime.ValidateValueAt(function.ReturnType,
                                    StructuralPatternRuntime.ToLangValue(returnValue.ToObject()),
                                    GetPosition(instruction), $"函数 '{function.Name}' 返回值");
                                if (returnValue.Kind == VmValueKind.Object)
                                {
                                    NativeNullableListTypeStore.RegisterValidated(
                                        returnValue.ObjectRef, function.ReturnType);
                                    Old8Lang.Execution.NativeListElementAnnotationStore.RegisterValidated(
                                        returnValue.ObjectRef, function.ReturnType);
                                }
                            }

                            if (stack.Count > 0 &&
                                TryAttachFunctionSignature(returnValue, function.ReturnType, out var annotatedReturn))
                            {
                                stack.PopDiscard();
                                stack.Push(annotatedReturn);
                            }
                        }

                        // 热路径不逐指令回写 frame.IP，异常表仍按 ip 定位，先同步再展开 finally。
                        // 待返回值先弹出由 pending 携带：finally 内 return/throw 不会把值残留在共享栈上。
                        frame.IP = ip;
                        var pending = new PendingReturnState { HasValue = true, Value = stack.Pop() };
                        if (function.ExceptionTable.Count > 0 &&
                            !ExecuteFinallyBlocksForReturn(frame, function, ref pending))
                        {
                            // finally 内 throw 已被本帧 catch 捕获，继续在 catch 处执行
                            ip = frame.IP;
                            continue;
                        }

                        if (pending.HasValue)
                        {
                            stack.Push(pending.Value);
                        }

                        frame.LeftReturnValue = pending.HasValue;
                        frame.IP = instructionCount;
                        return;
                    }

                    case OpCode.ReturnVoid:
                    {
                        frame.IP = ip;
                        var pending = new PendingReturnState { HasValue = false, Value = VmValue.Null };
                        if (function.ExceptionTable.Count > 0 &&
                            !ExecuteFinallyBlocksForReturn(frame, function, ref pending))
                        {
                            ip = frame.IP;
                            continue;
                        }

                        if (pending.HasValue)
                        {
                            stack.Push(pending.Value);
                        }

                        frame.LeftReturnValue = pending.HasValue;
                        frame.IP = instructionCount;
                        return;
                    }

                    case OpCode.LoadThis:
                    {
                        // lambda 的 Arguments[0] 是第一个形参；实例必须先查捕获环境。
                        if (frame.ClosureEnvironment is { } thisEnv &&
                            thisEnv.TryGetVmValue("this", out var capturedThisValue) &&
                            !capturedThisValue.IsNull)
                        {
                            stack.Push(capturedThisValue);
                            continue;
                        }

                        if (frame.Arguments is { Length: > 0 } argsArr && argsArr[0] != null)
                        {
                            stack.PushObject(argsArr[0]);
                            continue;
                        }
                        if (locals.Length > 0)
                        {
                            var thisVal = locals[0];
                            if (thisVal.Kind == VmValueKind.UpValue) thisVal = thisVal.AsUpValue.Value;
                            if (!thisVal.IsNull)
                            {
                                stack.Push(thisVal);
                                continue;
                            }
                        }
                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.GetField:
                    {
                        if (instruction.InlineCache is FieldAccessInlineCache fieldCache &&
                            stack.Count > 0 &&
                            stack.Peek().Kind == VmValueKind.Object &&
                            stack.Peek().ObjectRef is BytecodeObjectInstance bObj &&
                            bObj.Metadata is { } bMeta)
                        {
                            var entry = fieldCache.Lookup(bMeta, _globalsOwnerId);
                            if (entry is { IsStatic: false, Access: AccessModifier.Public })
                            {
                                if (entry.SlotIndex >= 0 && bObj.SlotCount > 0 && !bObj.HasFieldsDictionary)
                                {
                                    stack.PopDiscard();
                                    stack.Push(bObj.GetSlotUnchecked(entry.SlotIndex));
                                    continue;
                                }

                                string fieldName = (string)instruction.Operand!;
                                if (bObj.TryGetFieldVmValue(fieldName, out var fieldVal))
                                {
                                    stack.PopDiscard();
                                    stack.Push(fieldVal);
                                    continue;
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.SetField:
                    {
                        if (instruction.InlineCache is FieldAccessInlineCache setFieldCache &&
                            stack.Count >= 2 &&
                            stack.PeekAt(1).Kind == VmValueKind.Object &&
                            stack.PeekAt(1).ObjectRef is BytecodeObjectInstance sbObj &&
                            sbObj.Metadata is { } sbMeta)
                        {
                            var entry = setFieldCache.Lookup(sbMeta, _globalsOwnerId);
                            if (entry is { IsStatic: false, Access: AccessModifier.Public } &&
                                entry.FastTypeKind != FunctionMetadata.FastParameterTypeKind.Other)
                            {
                                var valToSet = stack.Peek();
                                if (entry.FastTypeKind == FunctionMetadata.FastParameterTypeKind.None ||
                                    FastTypeMatches(entry.FastTypeKind, valToSet))
                                {
                                    var storedValue = entry.FastTypeKind == FunctionMetadata.FastParameterTypeKind.Double
                                        ? CoerceDoubleVmValue(entry.FieldTypeName, valToSet)
                                        : valToSet;
                                    if (entry.SlotIndex >= 0 && sbObj.SlotCount > 0)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        if (!sbObj.HasFieldsDictionary)
                                        {
                                            sbObj.SetSlotUnchecked(entry.SlotIndex, storedValue);
                                        }
                                        else
                                        {
                                            sbObj.SetFieldSlotValue(entry.SlotIndex, (string)instruction.Operand!, storedValue);
                                        }
                                        continue;
                                    }

                                    string fieldName = (string)instruction.Operand!;
                                    if (sbObj.TrySetFieldVmValue(fieldName, storedValue))
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        continue;
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.IsType:
                    {
                        var targetTypeName = (string)instruction.Operand!;
                        var valToCheck = stack.Pop();
                        stack.PushBool(CheckTypeMatchInContext(targetTypeName, valToCheck,
                            instruction.SourceFile, definingFile));
                        continue;
                    }

                    case OpCode.NewObject:
                    {
                        if (instruction.InlineCache is NewObjectInlineCache newObjCache &&
                            newObjCache.OwnerId == _globalsOwnerId)
                        {
                            var createdInstance = AllocateObjectInstanceFromLayout(newObjCache.Class, newObjCache.Layout);
                            if (newObjCache.Layout.RequiresPropertyInitGuard)
                                frame.BeginObjectInitialization(ip - 1, createdInstance);
                            stack.PushRef(createdInstance);
                            continue;
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.MakeClosure:
                    {
                        if (instruction.InlineCache is MakeClosureTemplateCache template &&
                            template.OwnerId == _globalsOwnerId)
                        {
                            var captureOperands = template.LocalCaptureOperands;
                            ClosureEnvironment cachedClosureEnv;
                            if (captureOperands.Length == 0)
                            {
                                cachedClosureEnv = frame.ClosureEnvironment == null
                                    ? ClosureEnvironment.Empty
                                    : new ClosureEnvironment([], [], null, frame.ClosureEnvironment);
                            }
                            else if (captureOperands.Length == 1)
                            {
                                var singleCell = UpValueCell.Box(ref locals[captureOperands[0]]);
                                cachedClosureEnv = new ClosureEnvironment(
                                    template.LocalCapturedNames,
                                    singleCell,
                                    frame.ClosureEnvironment);
                            }
                            else
                            {
                                var cells = new UpValueCell[captureOperands.Length];
                                for (int i = 0; i < captureOperands.Length; i++)
                                {
                                    cells[i] = UpValueCell.Box(ref locals[captureOperands[i]]);
                                }

                                cachedClosureEnv = new ClosureEnvironment(
                                    template.LocalCapturedNames,
                                    cells,
                                    template.FrozenIndex,
                                    frame.ClosureEnvironment);
                            }

                            var closure = new ClosureValue(template.Function, cachedClosureEnv, constantPool);
                            frame.RememberLocalClosure(template.Function, closure);
                            stack.PushRef(closure);
                            continue;
                        }

                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.Call:
                    {
                        frame.IP = ip;
                        if (closureEnv == null &&
                            instruction.InlineCache is GlobalCallInlineCache callCache &&
                            callCache.OwnerId == _globalsOwnerId)
                        {
                            var targetVal = callCache.GetTarget();
                            if (targetVal.Kind == VmValueKind.Object)
                            {
                                if (targetVal.ObjectRef is FunctionMetadata cachedFn &&
                                    !cachedFn.IsAsync &&
                                    !cachedFn.IsGenerator &&
                                    cachedFn.TryGetPositionalFastCallTypeKinds(callCache.ArgCount, out var fnKinds))
                                {
                                    TryInvokeResolvedFunctionPositionalFastFromStack(
                                        cachedFn, callCache.ArgCount, fnKinds, null, null, instruction,
                                        stack: stack);
                                    continue;
                                }

                                if (targetVal.ObjectRef is ClosureValue cachedCl &&
                                    !cachedCl.Function.IsAsync &&
                                    !cachedCl.Function.IsGenerator &&
                                    cachedCl.Function.TryGetPositionalFastCallTypeKinds(callCache.ArgCount, out var clKinds))
                                {
                                    TryInvokeResolvedFunctionPositionalFastFromStack(
                                        cachedCl.Function, callCache.ArgCount, clKinds,
                                        cachedCl.CapturedVariables, cachedCl.ConstantPool, instruction,
                                        stack: stack);
                                    continue;
                                }
                            }
                        }

                        if (closureEnv == null &&
                            instruction.InlineCache is ClassConstructorInlineCache ctorCache &&
                            ctorCache.OwnerId == _globalsOwnerId &&
                            ctorCache.Class.IsBusinessExceptionClass == false)
                        {
                            InvokeClassConstructorFastFromStack(ctorCache, instruction, stack);
                            continue;
                        }

                        ExecuteCallInstruction(instruction, frame);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.CallDynamic:
                    {
                        frame.IP = ip;
                        int dynArgCount = instruction.IntOperand;
                        if (stack.Count > dynArgCount)
                        {
                            var peekFunc = stack.PeekAt(dynArgCount);
                            if (peekFunc.Kind == VmValueKind.Object)
                            {
                                // 附着了声明签名的函数值要按签名校验实参，留给慢路径处理。
                                if (peekFunc.ObjectRef is ClosureValue fastClosure &&
                                    CanUseDynamicFastPath(fastClosure.Function, dynArgCount, out var fastClosureKinds))
                                {
                                    var funcMeta = fastClosure.Function;
                                    var stackBaseline = Math.Max(0, stack.Count - dynArgCount - 1);
                                    var fastLocals = RentLocalsBuffer(funcMeta.LocalCount);
                                    var fastFrame = RentCallFrame(funcMeta, fastLocals, funcMeta.LocalCount, usesPooledLocals: funcMeta.LocalCount > 0);
                                    var fastPool = ResolveConstantPool(funcMeta, fastClosure.ConstantPool);
                                    fastFrame.ClosureEnvironment = fastClosure.CapturedVariables;
                                    fastFrame.ConstantPool = fastPool;
                                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(funcMeta, fastPool);

                                    try
                                    {
                                        BindPositionalFastArguments(funcMeta, fastClosureKinds, dynArgCount,
                                            instruction, stack, fastFrame.Locals);
                                    }
                                    catch
                                    {
                                        ReturnLocalsBuffer(fastFrame);
                                        ReturnCallFrame(fastFrame);
                                        while (stack.Count > stackBaseline)
                                            stack.PopDiscard();
                                        throw;
                                    }

                                    stack.PopDiscard();
                                    ExecuteFrame(fastFrame, stack);
                                    continue;
                                }

                                if (peekFunc.ObjectRef is FunctionMetadata fastFunc &&
                                    CanUseDynamicFastPath(fastFunc, dynArgCount, out var fastFuncKinds))
                                {
                                    var stackBaseline = Math.Max(0, stack.Count - dynArgCount - 1);
                                    var fastLocals = RentLocalsBuffer(fastFunc.LocalCount);
                                    var fastFrame = RentCallFrame(fastFunc, fastLocals, fastFunc.LocalCount, usesPooledLocals: fastFunc.LocalCount > 0);
                                    var fastPool = ResolveConstantPool(fastFunc, null);
                                    fastFrame.ConstantPool = fastPool;
                                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(fastFunc, fastPool);

                                    try
                                    {
                                        BindPositionalFastArguments(fastFunc, fastFuncKinds, dynArgCount,
                                            instruction, stack, fastFrame.Locals);
                                    }
                                    catch
                                    {
                                        ReturnLocalsBuffer(fastFrame);
                                        ReturnCallFrame(fastFrame);
                                        while (stack.Count > stackBaseline)
                                            stack.PopDiscard();
                                        throw;
                                    }

                                    stack.PopDiscard();
                                    ExecuteFrame(fastFrame, stack);
                                    continue;
                                }
                            }
                        }

                        ExecuteCallDynamicInstruction(instruction);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.CallMethod:
                    {
                        frame.IP = ip;
                        if (instruction.Operand is object[] callOperands && callOperands.Length == 2)
                        {
                            int argCount = (int)callOperands[0];
                            if (stack.Count >= argCount)
                            {
                                var receiverVal = stack.PeekAt(argCount - 1);
                                if (receiverVal.Kind == VmValueKind.Object)
                                {
                                    var receiverObj = receiverVal.ObjectRef;
                                    if (receiverObj is BytecodeObjectInstance cachedObj &&
                                        instruction.InlineCache is MethodCallInlineCache methodCache &&
                                        cachedObj.Metadata is { } cachedClassMeta)
                                    {
                                        var cachedEntry = LookupMethodCallInlineCache(methodCache, cachedClassMeta);
                                        if (cachedEntry is { CanFastPositional: true } &&
                                            cachedEntry.ExpectedArgCount == argCount &&
                                            TryInvokeResolvedFunctionPositionalFastFromStack(
                                                cachedEntry.Method.Function,
                                                argCount,
                                                cachedEntry.FastParamKinds!,
                                                null,
                                                cachedEntry.ModuleConstantPool,
                                                instruction,
                                                skipReceiverTypeCheck: true,
                                                stack: stack,
                                                moduleGlobals: cachedEntry.DefiningModule?.Globals))
                                        {
                                            continue;
                                        }
                                    }
                                    else if (receiverObj is List<object?> listObj)
                                    {
                                        var mName = (string)callOperands[1];
                                        if (argCount == 2 && (mName == "Add" || mName == "add"))
                                        {
                                            var itemVal = stack.Pop();
                                            stack.PopDiscard();
                                            var item = ValidateNativeListElementForAdd(listObj, itemVal, instruction);
                                            // 与解释器 ListLangValue.Add 的锁语义保持一致：并发模式下
                                            // List<T> 的 _size 读改写在多线程 Add 时会丢失元素。
                                            if (_globalsState.IsConcurrent)
                                            {
                                                lock (listObj)
                                                {
                                                    listObj.Add(item);
                                                }
                                            }
                                            else
                                            {
                                                listObj.Add(item);
                                            }

                                            stack.Push(itemVal);
                                            continue;
                                        }

                                        if (argCount == 1 && (mName == "Count" || mName == "Length"))
                                        {
                                            stack.PopDiscard();
                                            stack.PushInt(listObj.Count);
                                            continue;
                                        }

                                        if (argCount == 1 && mName == "IsEmpty")
                                        {
                                            stack.PopDiscard();
                                            stack.PushBool(listObj.Count == 0);
                                            continue;
                                        }
                                    }
                                    else if (receiverObj is string strObj)
                                    {
                                        var mName = (string)callOperands[1];
                                        if (argCount == 1 && mName == "Length")
                                        {
                                            stack.PopDiscard();
                                            stack.PushInt(strObj.Length);
                                            continue;
                                        }
                                    }
                                    else if (receiverObj is Dictionary<object, object?> dictObj)
                                    {
                                        var mName = (string)callOperands[1];
                                        if (argCount == 1 && (mName == "Count" || mName == "Length"))
                                        {
                                            stack.PopDiscard();
                                            stack.PushInt(dictObj.Count);
                                            continue;
                                        }

                                        if (argCount == 2 && mName == "ContainsKey")
                                        {
                                            var keyObj = stack.PopObject();
                                            stack.PopDiscard();
                                            stack.PushBool(keyObj != null && dictObj.ContainsKey(keyObj));
                                            continue;
                                        }
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        MarkConcurrentForTaskCallback(instruction, stack);
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }

                    case OpCode.GetIndex:
                    {
                        if (stack.Count >= 2)
                        {
                            var idxVal = stack.Peek();
                            var colVal = stack.PeekAt(1);
                            if (colVal.Kind == VmValueKind.Object)
                            {
                                var colObj = colVal.ObjectRef;
                                if (colObj is List<object?> list && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += list.Count;
                                    if ((uint)idx < (uint)list.Count)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushObject(list[idx]);
                                        continue;
                                    }
                                }
                                else if (colObj is object?[] arr && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += arr.Length;
                                    if ((uint)idx < (uint)arr.Length)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushObject(arr[idx]);
                                        continue;
                                    }
                                }
                                else if (colObj is Dictionary<object, object?> dict)
                                {
                                    var keyObj = idxVal.ToObject();
                                    if (keyObj != null && dict.TryGetValue(keyObj, out var dictVal))
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushObject(dictVal);
                                        continue;
                                    }
                                }
                                else if (colObj is string str && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += str.Length;
                                    if ((uint)idx < (uint)str.Length)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PushChar(str[idx]);
                                        continue;
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteContainerOperation(instruction);
                        ip = frame.IP;
                        continue;
                    }

                    case OpCode.SetIndex:
                    {
                        if (stack.Count >= 3)
                        {
                            var valToSet = stack.Peek();
                            var idxVal = stack.PeekAt(1);
                            var colVal = stack.PeekAt(2);
                            if (colVal.Kind == VmValueKind.Object)
                            {
                                var colObj = colVal.ObjectRef;
                                if (colObj is List<object?> list && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += list.Count;
                                    if ((uint)idx < (uint)list.Count)
                                    {
                                        var item = valToSet.ToObject();
                                        if (NativeListElementAnnotationStore
                                                .GetElementAnnotation(list) is { } elementAnnotation)
                                        {
                                            if (!CheckTypeMatch(elementAnnotation, item))
                                                throw new TypeError(GetPosition(instruction), elementAnnotation,
                                                    GetValueTypeName(valToSet),
                                                    $"列表元素类型不匹配（期望 {elementAnnotation}）");
                                            item = CoerceDoubleObjectValue(elementAnnotation, item);
                                        }
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        // 与 Add 快路径一致：并发模式下 List<T> 下标写入
                                        // 与扩容/清空交错会破坏内部数组。
                                        if (_globalsState.IsConcurrent)
                                        {
                                            lock (list)
                                            {
                                                list[idx] = item;
                                            }
                                        }
                                        else
                                        {
                                            list[idx] = item;
                                        }

                                        continue;
                                    }
                                }
                                else if (colObj is object?[] arr && idxVal.Kind == VmValueKind.Int)
                                {
                                    int idx = idxVal.AsInt;
                                    if (idx < 0) idx += arr.Length;
                                    if ((uint)idx < (uint)arr.Length)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        arr[idx] = valToSet.ToObject();
                                        continue;
                                    }
                                }
                                else if (colObj is Dictionary<object, object?> dict)
                                {
                                    var keyObj = idxVal.ToObject();
                                    if (keyObj != null)
                                    {
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        stack.PopDiscard();
                                        var item = valToSet.ToObject();
                                        if (_globalsState.IsConcurrent)
                                        {
                                            lock (dict)
                                            {
                                                dict[keyObj] = item;
                                            }
                                        }
                                        else
                                        {
                                            dict[keyObj] = item;
                                        }

                                        continue;
                                    }
                                }
                            }
                        }

                        frame.IP = ip;
                        ExecuteContainerOperation(instruction);
                        ip = frame.IP;
                        continue;
                    }

                    default:
                        frame.IP = ip;
                        ExecuteInstruction(instruction, frame);
                        ip = frame.IP;
                        break;
                    }
                }

                frame.IP = ip;
            }
            catch (Exception ex) when (ex is not RecursionError ||
                                       HasRecursionLanguageCatch(function, (frame.InlineFinallyExceptionIP ?? ip) - 1))
            {
                var state = GetThreadState();
                if (ex is not RecursionError && state.RecursionUnwind is not null && state.RecursionCleanupDepth == 0)
                {
                    state.RecursionUnwind = null;
                }
                if (frame.InlineFinallyExceptionIP is { } inlineExceptionIP)
                {
                    frame.InlineFinallyExceptionIP = null;
                    frame.IP = inlineExceptionIP;
                }
                else
                {
                    frame.IP = ip;
                }
                var instructionIndex = Math.Clamp(ip - 1, 0, instructionCount - 1);
                var instruction = instructionArray[instructionIndex];
                // 整数除/模零在 C# 侧是原生异常（无位置信息），换成语言错误并带上源码位置
                if (ex is DivideByZeroException)
                {
                    ex = new ZeroDivisionError(GetPosition(instruction));
                }

                // 求值栈下溢：底层只会抛出 "Stack empty." 这类信息，完全不指向真实原因。
                // 典型成因是把没有返回值的调用当作值使用（例如 "r <- f()" 而 f 无返回值），
                // 此时调用没有向栈上压入任何值，后续消费该值的指令就会读到空栈。
                // 这里补上失败的指令与所在函数，便于定位。
                if (ex is InvalidOperationException { Message: "Stack empty." })
                {
                    throw new StateError(GetPosition(instruction),
                        $"求值栈为空：指令 {instruction.OpCode} 需要从栈上取值，但栈是空的" +
                        $"（所在函数 '{function.Name}'，指令位置 {instructionIndex}）。" +
                        "常见原因是把没有返回值的调用当作值使用（例如 `r <- f()` 而 f 没有 return），" +
                        "或某个表达式没有产出值，请检查该处调用是否有返回值。");
                }

                // 异常处理：查找异常表中匹配的处理器
                if (!HandleException(ref ex, frame, function))
                {
                    // 如果没有找到匹配的处理器，重新抛出异常（可能已被清理异常取代）
                    ExceptionDispatchInfo.Capture(ex).Throw();
                }
            }
            finally
            {
                MergeBackEdges(observedTier, ref grantedBackEdges, backEdgeQuota);
                var state = GetThreadState();
                if (state.RecursionUnwind is not null && frame.InlineFinallyExceptionIP is null)
                {
                    frame.IP = ip;
                }
            }

            if (frame.IP < 0 && TryFinishInCompiledLoop(frame, stack, observedTier!))
            {
                return;
            }
        }
    }

} 
