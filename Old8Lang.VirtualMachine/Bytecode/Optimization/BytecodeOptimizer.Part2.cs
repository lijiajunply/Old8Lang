using System.Diagnostics.CodeAnalysis;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.Optimization;

/// <summary>Partial implementation split from BytecodeOptimizer.</summary>
public static partial class BytecodeOptimizer
{

    // =========================================================================
    // Pass 3: 超级指令融合
    // =========================================================================
    private static void RunSuperinstructionFusion(FunctionMetadata func, ConstantPool constantPool)
    {
        var instructions = func.Instructions;
        int count = instructions.Count;
        if (count < 2)
        {
            return;
        }

        var protectedTargets = CollectProtectedTargets(func);
        var result = new List<Instruction>(count);
        var oldToNew = new int[count + 1];
        Array.Fill(oldToNew, -1);
        bool changed = false;

        int i = 0;
        while (i < count)
        {
            // 4 指令融合：
            //   LoadLocal(x), LoadConst(c), Add/Sub, StoreLocal(x) -> IncLocal / DecLocal / AddLocalConstStore
            //   LoadLocal(dst), LoadLocal(src), Add, StoreLocal(dst) -> LoadLocalAddStore
            if (i + 3 < count &&
                !protectedTargets.Contains(i + 1) &&
                !protectedTargets.Contains(i + 2) &&
                !protectedTargets.Contains(i + 3))
            {
                var i0 = instructions[i];
                var i1 = instructions[i + 1];
                var i2 = instructions[i + 2];
                var i3 = instructions[i + 3];

                if (i0.OpCode == OpCode.LoadLocal &&
                    i3.OpCode == OpCode.StoreLocal &&
                    i0.IntOperand == i3.IntOperand)
                {
                    int localIdx = i0.IntOperand;

                    if (i1.OpCode == OpCode.LoadConst && (i2.OpCode is OpCode.Add or OpCode.Sub))
                    {
                        var constVal = constantPool.GetConstant(i1.IntOperand);
                        if (constVal is int iv && iv == 1)
                        {
                            oldToNew[i] = result.Count;
                            var fusedOp = i2.OpCode == OpCode.Add ? OpCode.IncLocal : OpCode.DecLocal;
                            result.Add(new Instruction(fusedOp, localIdx)
                                .WithDebugInfo(i0.SourceFile, i0.LineNumber, i0.ColumnNumber));
                            i += 4;
                            changed = true;
                            continue;
                        }

                        if (i2.OpCode == OpCode.Add &&
                            localIdx >= 0 && localIdx <= 0xFFFF &&
                            i1.IntOperand >= 0 && i1.IntOperand <= 0xFFFF)
                        {
                            oldToNew[i] = result.Count;
                            int packed = (localIdx << 16) | (i1.IntOperand & 0xFFFF);
                            result.Add(new Instruction(OpCode.AddLocalConstStore, packed)
                                .WithDebugInfo(i0.SourceFile, i0.LineNumber, i0.ColumnNumber));
                            i += 4;
                            changed = true;
                            continue;
                        }
                    }

                    if (i1.OpCode == OpCode.LoadLocal &&
                        i2.OpCode == OpCode.Add &&
                        localIdx >= 0 && localIdx <= 0xFFFF &&
                        i1.IntOperand >= 0 && i1.IntOperand <= 0xFFFF)
                    {
                        oldToNew[i] = result.Count;
                        int packed = (localIdx << 16) | (i1.IntOperand & 0xFFFF);
                        result.Add(new Instruction(OpCode.LoadLocalAddStore, packed)
                            .WithDebugInfo(i0.SourceFile, i0.LineNumber, i0.ColumnNumber));
                        i += 4;
                        changed = true;
                        continue;
                    }
                }
            }

            // 3 指令融合：
            //   LoadLocal(a), LoadLocal(b), Add/Sub/Mul -> AddLocals / SubLocals / MulLocals
            //   LoadLocal(a), LoadConst(c), Add/Sub -> AddLocalConst / SubLocalConst
            if (i + 2 < count &&
                !protectedTargets.Contains(i + 1) &&
                !protectedTargets.Contains(i + 2))
            {
                var i0 = instructions[i];
                var i1 = instructions[i + 1];
                var i2 = instructions[i + 2];

                if (i0.OpCode == OpCode.LoadLocal && i0.IntOperand >= 0 && i0.IntOperand <= 0xFFFF)
                {
                    if (i1.OpCode == OpCode.LoadLocal && i1.IntOperand >= 0 && i1.IntOperand <= 0xFFFF &&
                        i2.OpCode is OpCode.Add or OpCode.Sub or OpCode.Mul)
                    {
                        var fusedOp = i2.OpCode switch
                        {
                            OpCode.Add => OpCode.AddLocals,
                            OpCode.Sub => OpCode.SubLocals,
                            _ => OpCode.MulLocals
                        };
                        oldToNew[i] = result.Count;
                        int packed = (i0.IntOperand << 16) | (i1.IntOperand & 0xFFFF);
                        result.Add(new Instruction(fusedOp, packed)
                            .WithDebugInfo(i0.SourceFile, i0.LineNumber, i0.ColumnNumber));
                        i += 3;
                        changed = true;
                        continue;
                    }

                    if (i1.OpCode == OpCode.LoadConst && i1.IntOperand >= 0 && i1.IntOperand <= 0xFFFF &&
                        i2.OpCode is OpCode.Add or OpCode.Sub)
                    {
                        var fusedOp = i2.OpCode == OpCode.Add ? OpCode.AddLocalConst : OpCode.SubLocalConst;
                        oldToNew[i] = result.Count;
                        int packed = (i0.IntOperand << 16) | (i1.IntOperand & 0xFFFF);
                        result.Add(new Instruction(fusedOp, packed)
                            .WithDebugInfo(i0.SourceFile, i0.LineNumber, i0.ColumnNumber));
                        i += 3;
                        changed = true;
                        continue;
                    }
                }
            }

            // 2 指令融合：比较 + JumpIfFalse -> BranchIf*
            if (i + 1 < count && !protectedTargets.Contains(i + 1))
            {
                var i0 = instructions[i];
                var i1 = instructions[i + 1];

                if (i1.OpCode == OpCode.JumpIfFalse)
                {
                    OpCode? fusedBranch = i0.OpCode switch
                    {
                        OpCode.Equal => OpCode.BranchIfNotEqual,
                        OpCode.NotEqual => OpCode.BranchIfEqual,
                        OpCode.Less => OpCode.BranchIfGreaterEqual,
                        OpCode.LessEqual => OpCode.BranchIfGreater,
                        OpCode.Greater => OpCode.BranchIfLessEqual,
                        OpCode.GreaterEqual => OpCode.BranchIfLess,
                        _ => null
                    };

                    if (fusedBranch.HasValue)
                    {
                        oldToNew[i] = result.Count;
                        result.Add(new Instruction(fusedBranch.Value, i1.IntOperand)
                            .WithDebugInfo(i0.SourceFile, i0.LineNumber, i0.ColumnNumber));
                        i += 2;
                        changed = true;
                        continue;
                    }
                }
            }

            oldToNew[i] = result.Count;
            result.Add(instructions[i]);
            i++;
        }

        if (changed)
        {
            ApplyRewrittenInstructions(func, result, oldToNew);
        }
    }

    // =========================================================================
    // Pass 4: 局部变量槽位压缩（仅在安全无闭包/异常绑定条件下运行）
    // =========================================================================
    private static void RunLocalSlotCompaction(FunctionMetadata func)
    {
        if (func.LocalCount <= func.Parameters.Count ||
            func.IsGenerator ||
            func.IsAsync ||
            func.NeedsClosureEnvironment ||
            func.ExceptionTable.Count > 0)
        {
            return;
        }

        var instructions = func.Instructions;
        foreach (var instr in instructions)
        {
            if (instr.OpCode is OpCode.MakeClosure or OpCode.RefreshLocalBinding or OpCode.Defer)
            {
                return;
            }
        }

        int paramCount = func.Parameters.Count;
        var usedSlots = new HashSet<int>();
        for (int p = 0; p < paramCount; p++)
        {
            usedSlots.Add(p);
        }

        foreach (var instr in instructions)
        {
            switch (instr.OpCode)
            {
                case OpCode.LoadLocal:
                case OpCode.StoreLocal:
                case OpCode.IncLocal:
                case OpCode.DecLocal:
                case OpCode.DeleteLocal:
                    usedSlots.Add(instr.IntOperand);
                    break;
                case OpCode.LoadAnnotationCleared:
                case OpCode.MarkAnnotationCleared:
                case OpCode.MarkAnnotationActive:
                    // 字符串操作数指向全局/捕获绑定，不占局部槽位
                    if (instr.Operand is int annotationSlot)
                        usedSlots.Add(annotationSlot);
                    break;
                case OpCode.AddLocalConst:
                case OpCode.SubLocalConst:
                case OpCode.AddLocalConstStore:
                    usedSlots.Add((instr.IntOperand >> 16) & 0xFFFF);
                    break;
                case OpCode.AddLocals:
                case OpCode.SubLocals:
                case OpCode.MulLocals:
                case OpCode.LoadLocalAddStore:
                    usedSlots.Add((instr.IntOperand >> 16) & 0xFFFF);
                    usedSlots.Add(instr.IntOperand & 0xFFFF);
                    break;
            }
        }

        if (usedSlots.Count >= func.LocalCount)
        {
            return;
        }

        // 建立旧槽位 -> 新紧凑槽位的映射（参数槽保持不变）
        var remap = new Dictionary<int, int>();
        int nextSlot = paramCount;
        for (int s = 0; s < paramCount; s++)
        {
            remap[s] = s;
        }

        var sortedNonParams = usedSlots.Where(s => s >= paramCount).OrderBy(s => s).ToList();
        foreach (var oldSlot in sortedNonParams)
        {
            remap[oldSlot] = nextSlot++;
        }

        if (nextSlot >= func.LocalCount)
        {
            return;
        }

        foreach (var instr in instructions)
        {
            switch (instr.OpCode)
            {
                case OpCode.LoadLocal:
                case OpCode.StoreLocal:
                case OpCode.IncLocal:
                case OpCode.DecLocal:
                case OpCode.DeleteLocal:
                    instr.Operand = remap[instr.IntOperand];
                    break;
                case OpCode.LoadAnnotationCleared:
                case OpCode.MarkAnnotationCleared:
                case OpCode.MarkAnnotationActive:
                    if (instr.Operand is int annotationSlot)
                        instr.Operand = remap[annotationSlot];
                    break;
                case OpCode.AddLocalConst:
                case OpCode.SubLocalConst:
                case OpCode.AddLocalConstStore:
                {
                    int localIdx = (instr.IntOperand >> 16) & 0xFFFF;
                    int constIdx = instr.IntOperand & 0xFFFF;
                    instr.Operand = (remap[localIdx] << 16) | constIdx;
                    break;
                }
                case OpCode.AddLocals:
                case OpCode.SubLocals:
                case OpCode.MulLocals:
                case OpCode.LoadLocalAddStore:
                {
                    int a = (instr.IntOperand >> 16) & 0xFFFF;
                    int b = instr.IntOperand & 0xFFFF;
                    instr.Operand = (remap[a] << 16) | remap[b];
                    break;
                }
            }
        }

        // 同步更新调试用局部名映射
        if (func.LocalVariableNames.Count > 0)
        {
            var newNames = new Dictionary<int, string>();
            foreach (var kvp in func.LocalVariableNames)
            {
                if (remap.TryGetValue(kvp.Key, out int newSlot))
                {
                    newNames[newSlot] = kvp.Value;
                }
            }

            func.LocalVariableNames.Clear();
            foreach (var kvp in newNames)
            {
                func.LocalVariableNames[kvp.Key] = kvp.Value;
            }
        }

        func.LocalCount = nextSlot;
    }

    // =========================================================================
    // 辅助：受保护目标收集与跳转/异常表原子重映射
    // =========================================================================
    private static bool IsJumpOpCode(OpCode op) => op is
        OpCode.Jump or
        OpCode.JumpIfFalse or
        OpCode.JumpIfFalseStrict or
        OpCode.JumpIfTrue or
        OpCode.BranchIfNotEqual or
        OpCode.BranchIfEqual or
        OpCode.BranchIfGreaterEqual or
        OpCode.BranchIfGreater or
        OpCode.BranchIfLessEqual or
        OpCode.BranchIfLess;

    /// <summary>
    /// 判断把分支直接折叠到 <paramref name="nextTarget"/> 是否会绕过中间 <see cref="OpCode.Jump"/>
    /// 的 finally 展开，或改变原跳转应执行的 finally 顺序。
    /// </summary>
    private static bool FoldWouldBypassFinallyUnwind(
        FunctionMetadata func,
        IReadOnlyList<Instruction> instructions,
        int sourceIndex,
        Instruction sourceInstr,
        int intermediateJumpIndex,
        int nextTarget)
    {
        // 中间 Jump 自身离开保护区时会派发 finally，折叠后会绕过它
        if (CollectJumpFinallyStarts(func, intermediateJumpIndex, nextTarget).Count > 0)
        {
            return true;
        }

        // 原指令本身是 Jump 时，折叠前后的展开义务必须一致
        if (sourceInstr.OpCode == OpCode.Jump)
        {
            var original = CollectJumpFinallyStarts(func, sourceIndex, intermediateJumpIndex);
            var folded = CollectJumpFinallyStarts(func, sourceIndex, nextTarget);
            if (!original.SequenceEqual(folded))
            {
                return true;
            }
        }

        return false;
    }

    private static List<int> CollectJumpFinallyStarts(FunctionMetadata func, int fromIp, int target)
    {
        var result = new List<int>();
        // 优化期间不能调用 GetExceptionDispatchCandidates：它按编译前指令偏移缓存分发表，
        // 重写指令后会留下失真缓存。这里直接按异常表计算同一口径。
        foreach (var entry in func.ExceptionTable)
        {
            if ((!entry.IsInTryBlock(fromIp) && !entry.IsInCatchBlock(fromIp)) ||
                entry.FinallyStart < 0)
            {
                continue;
            }

            if (target < entry.TryStart || target >= entry.FinallyEnd)
            {
                result.Add(entry.FinallyStart);
            }
        }

        return result;
    }

    private static HashSet<int> CollectProtectedTargets(FunctionMetadata func)
    {
        var targets = new HashSet<int>();
        foreach (var instr in func.Instructions)
        {
            if (IsJumpOpCode(instr.OpCode) || instr.OpCode == OpCode.Defer)
            {
                targets.Add(instr.IntOperand);
            }
        }

        foreach (var entry in func.ExceptionTable)
        {
            if (entry.TryStart >= 0) targets.Add(entry.TryStart);
            if (entry.TryEnd >= 0) targets.Add(entry.TryEnd);
            if (entry.CatchStart >= 0) targets.Add(entry.CatchStart);
            if (entry.CatchEnd >= 0) targets.Add(entry.CatchEnd);
            if (entry.FinallyStart >= 0) targets.Add(entry.FinallyStart);
            if (entry.FinallyEnd >= 0) targets.Add(entry.FinallyEnd);
        }

        return targets;
    }

    private static void ApplyRewrittenInstructions(FunctionMetadata func, List<Instruction> newInstructions, int[] oldToNew)
    {
        // 从后往前填补被删除指令的映射到下一条存活指令，哨兵位映射到 newInstructions.Count
        oldToNew[^1] = newInstructions.Count;
        for (int i = oldToNew.Length - 2; i >= 0; i--)
        {
            if (oldToNew[i] < 0)
            {
                oldToNew[i] = oldToNew[i + 1];
            }
        }

        // 重映射跳转与 Defer 偏移
        foreach (var instr in newInstructions)
        {
            if (IsJumpOpCode(instr.OpCode) || instr.OpCode == OpCode.Defer)
            {
                int oldTarget = instr.IntOperand;
                if (oldTarget >= 0 && oldTarget < oldToNew.Length)
                {
                    instr.Operand = oldToNew[oldTarget];
                }
            }
        }

        // 重映射异常表
        foreach (var entry in func.ExceptionTable)
        {
            if (entry.TryStart >= 0 && entry.TryStart < oldToNew.Length)
                entry.TryStart = oldToNew[entry.TryStart];
            if (entry.TryEnd >= 0 && entry.TryEnd < oldToNew.Length)
                entry.TryEnd = oldToNew[entry.TryEnd];
            if (entry.CatchStart >= 0 && entry.CatchStart < oldToNew.Length)
                entry.CatchStart = oldToNew[entry.CatchStart];
            if (entry.CatchEnd >= 0 && entry.CatchEnd < oldToNew.Length)
                entry.CatchEnd = oldToNew[entry.CatchEnd];
            if (entry.FinallyStart >= 0 && entry.FinallyStart < oldToNew.Length)
                entry.FinallyStart = oldToNew[entry.FinallyStart];
            if (entry.FinallyEnd >= 0 && entry.FinallyEnd < oldToNew.Length)
                entry.FinallyEnd = oldToNew[entry.FinallyEnd];
        }

        func.Instructions = newInstructions;
    }
}
