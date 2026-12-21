using System.Diagnostics.CodeAnalysis;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.Optimization;

/// <summary>
/// VM 字节码编译期优化管线：
/// Pass 1: 常量折叠（Constant Folding）
/// Pass 2: 窥孔优化与死代码消除（Peephole &amp; Dead Code Elimination）
/// Pass 3: 超级指令融合（Superinstruction Fusion）
/// Pass 4: 局部变量槽位压缩（Local Slot Compaction）
/// 所有修改指令序列的 Pass 均严格保护跳转目标、Defer 目标与异常表边界，并原子重映射所有偏移。
/// </summary>
public static class BytecodeOptimizer
{
    /// <summary>
    /// 对字节码文件中的全部函数、类方法与扩展方法执行优化。
    /// </summary>
    public static void Optimize(BytecodeFile file)
    {
        var constantPool = file.ConstantPool;

        foreach (var func in file.Functions)
        {
            OptimizeFunction(func, constantPool);
        }

        foreach (var cls in file.Classes)
        {
            foreach (var method in cls.Methods)
            {
                OptimizeFunction(method.Function, constantPool);
            }

            foreach (var staticMethod in cls.StaticMethods)
            {
                OptimizeFunction(staticMethod.Function, constantPool);
            }
        }

        foreach (var ext in file.Extensions)
        {
            foreach (var method in ext.Methods)
            {
                OptimizeFunction(method, constantPool);
            }
        }
    }

    /// <summary>
    /// 对单个函数执行完整的多遍优化。
    /// </summary>
    public static void OptimizeFunction(FunctionMetadata func, ConstantPool constantPool)
    {
        if (func.Instructions.Count == 0)
        {
            return;
        }

        // 迭代运行常量折叠 + 窥孔/死代码消除直至收敛（最多 4 轮防止意外震荡）
        for (int pass = 0; pass < 4; pass++)
        {
            bool changed = false;
            changed |= RunConstantFolding(func, constantPool);
            changed |= RunPeepholeAndDeadCodeElimination(func);
            if (!changed)
            {
                break;
            }
        }

        // 超级指令融合（放在常量折叠和死代码消除之后）
        RunSuperinstructionFusion(func, constantPool);

        // 局部变量槽位压缩
        RunLocalSlotCompaction(func);
    }

    // =========================================================================
    // Pass 1: 常量折叠
    // =========================================================================
    private static bool RunConstantFolding(FunctionMetadata func, ConstantPool constantPool)
    {
        var instructions = func.Instructions;
        int count = instructions.Count;
        if (count < 2)
        {
            return false;
        }

        var protectedTargets = CollectProtectedTargets(func);
        var result = new List<Instruction>(count);
        var oldToNew = new int[count + 1];
        Array.Fill(oldToNew, -1);
        bool changed = false;

        int i = 0;
        while (i < count)
        {
            // 一元常量折叠: LoadConst/LoadTrue/LoadFalse + Neg/Not
            if (i + 1 < count && !protectedTargets.Contains(i + 1))
            {
                var first = instructions[i];
                var second = instructions[i + 1];

                if (second.OpCode == OpCode.Not && first.OpCode is OpCode.LoadTrue or OpCode.LoadFalse)
                {
                    oldToNew[i] = result.Count;
                    var folded = new Instruction(first.OpCode == OpCode.LoadTrue ? OpCode.LoadFalse : OpCode.LoadTrue)
                        .WithDebugInfo(first.SourceFile, first.LineNumber, first.ColumnNumber);
                    result.Add(folded);
                    i += 2;
                    changed = true;
                    continue;
                }

                if (second.OpCode == OpCode.Neg && first.OpCode == OpCode.LoadConst &&
                    TryFoldUnaryNeg(constantPool.GetConstant(first.IntOperand), out var negVal))
                {
                    oldToNew[i] = result.Count;
                    int idx = constantPool.AddConstant(negVal);
                    var folded = new Instruction(OpCode.LoadConst, idx)
                        .WithDebugInfo(first.SourceFile, first.LineNumber, first.ColumnNumber);
                    result.Add(folded);
                    i += 2;
                    changed = true;
                    continue;
                }
            }

            // 二元常量折叠: LoadConst(a), LoadConst(b), BinaryOp
            if (i + 2 < count &&
                !protectedTargets.Contains(i + 1) &&
                !protectedTargets.Contains(i + 2))
            {
                var first = instructions[i];
                var second = instructions[i + 1];
                var third = instructions[i + 2];

                if (TryGetPushLiteral(first, constantPool, out var valA) &&
                    TryGetPushLiteral(second, constantPool, out var valB))
                {
                    if (TryFoldBinaryArithmetic(third.OpCode, valA, valB, out var arithResult))
                    {
                        oldToNew[i] = result.Count;
                        int idx = constantPool.AddConstant(arithResult);
                        result.Add(new Instruction(OpCode.LoadConst, idx)
                            .WithDebugInfo(first.SourceFile, first.LineNumber, first.ColumnNumber));
                        i += 3;
                        changed = true;
                        continue;
                    }

                    if (TryFoldBinaryComparison(third.OpCode, valA, valB, out bool cmpResult))
                    {
                        oldToNew[i] = result.Count;
                        result.Add(new Instruction(cmpResult ? OpCode.LoadTrue : OpCode.LoadFalse)
                            .WithDebugInfo(first.SourceFile, first.LineNumber, first.ColumnNumber));
                        i += 3;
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

        return changed;
    }

    private static bool TryGetPushLiteral(Instruction instr, ConstantPool pool, [NotNullWhen(true)] out object? value)
    {
        switch (instr.OpCode)
        {
            case OpCode.LoadConst:
                var c = pool.GetConstant(instr.IntOperand);
                if (c is int or long or double or string or bool)
                {
                    value = c;
                    return true;
                }
                break;
            case OpCode.LoadTrue:
                value = true;
                return true;
            case OpCode.LoadFalse:
                value = false;
                return true;
        }

        value = null;
        return false;
    }

    private static bool TryFoldUnaryNeg(object? val, [NotNullWhen(true)] out object? result)
    {
        switch (val)
        {
            case int iv when iv != int.MinValue:
                result = -iv;
                return true;
            case long lv when lv != long.MinValue:
                result = -lv;
                return true;
            case double dv:
                result = -dv;
                return true;
            default:
                result = null;
                return false;
        }
    }

    private static bool TryFoldBinaryArithmetic(OpCode op, object a, object b, [NotNullWhen(true)] out object? result)
    {
        result = null;

        switch (op)
        {
            case OpCode.Add:
                if (a is int ia && b is int ib)
                {
                    long r = (long)ia + ib;
                    result = r is >= int.MinValue and <= int.MaxValue ? (object)(int)r : r;
                    return true;
                }
                if (a is double da && b is double db)
                {
                    result = da + db;
                    return true;
                }
                if (a is int ia2 && b is double db2)
                {
                    result = ia2 + db2;
                    return true;
                }
                if (a is double da2 && b is int ib2)
                {
                    result = da2 + ib2;
                    return true;
                }
                if (a is string sa && b is string sb)
                {
                    result = sa + sb;
                    return true;
                }
                return false;

            case OpCode.Sub:
                if (a is int sia && b is int sib)
                {
                    long r = (long)sia - sib;
                    result = r is >= int.MinValue and <= int.MaxValue ? (object)(int)r : r;
                    return true;
                }
                if (a is double sda && b is double sdb)
                {
                    result = sda - sdb;
                    return true;
                }
                if (a is int sia2 && b is double sdb2)
                {
                    result = sia2 - sdb2;
                    return true;
                }
                if (a is double sda2 && b is int sib2)
                {
                    result = sda2 - sib2;
                    return true;
                }
                return false;

            case OpCode.Mul:
                if (a is int mia && b is int mib)
                {
                    long r = (long)mia * mib;
                    result = r is >= int.MinValue and <= int.MaxValue ? (object)(int)r : r;
                    return true;
                }
                if (a is double mda && b is double mdb)
                {
                    result = mda * mdb;
                    return true;
                }
                if (a is int mia2 && b is double mdb2)
                {
                    result = mia2 * mdb2;
                    return true;
                }
                if (a is double mda2 && b is int mib2)
                {
                    result = mda2 * mib2;
                    return true;
                }
                return false;

            case OpCode.Div:
                if (a is int dia && b is int dib && dib != 0 && !(dia == int.MinValue && dib == -1))
                {
                    result = dia / dib;
                    return true;
                }
                if (a is double dda && b is double ddb && ddb != 0.0)
                {
                    result = dda / ddb;
                    return true;
                }
                return false;

            case OpCode.Mod:
                if (a is int ria && b is int rib && rib != 0 && !(ria == int.MinValue && rib == -1))
                {
                    result = ria % rib;
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    private static bool TryFoldBinaryComparison(OpCode op, object a, object b, out bool result)
    {
        result = false;
        if (a is int ia && b is int ib)
        {
            switch (op)
            {
                case OpCode.Equal: result = ia == ib; return true;
                case OpCode.NotEqual: result = ia != ib; return true;
                case OpCode.Less: result = ia < ib; return true;
                case OpCode.LessEqual: result = ia <= ib; return true;
                case OpCode.Greater: result = ia > ib; return true;
                case OpCode.GreaterEqual: result = ia >= ib; return true;
            }
        }
        else if (a is double da && b is double db)
        {
            switch (op)
            {
                case OpCode.Equal: result = da == db; return true;
                case OpCode.NotEqual: result = da != db; return true;
                case OpCode.Less: result = da < db; return true;
                case OpCode.LessEqual: result = da <= db; return true;
                case OpCode.Greater: result = da > db; return true;
                case OpCode.GreaterEqual: result = da >= db; return true;
            }
        }
        else if (a is bool ba && b is bool bb)
        {
            switch (op)
            {
                case OpCode.Equal: result = ba == bb; return true;
                case OpCode.NotEqual: result = ba != bb; return true;
            }
        }
        else if (a is string sa && b is string sb)
        {
            switch (op)
            {
                case OpCode.Equal: result = string.Equals(sa, sb, StringComparison.Ordinal); return true;
                case OpCode.NotEqual: result = !string.Equals(sa, sb, StringComparison.Ordinal); return true;
            }
        }

        return false;
    }

    // =========================================================================
    // Pass 2: 窥孔优化与死代码消除
    // =========================================================================
    private static bool RunPeepholeAndDeadCodeElimination(FunctionMetadata func)
    {
        var instructions = func.Instructions;
        int count = instructions.Count;
        if (count == 0)
        {
            return false;
        }

        bool changed = false;

        // 2a. 跳转链折叠（原地改操作数，不改变长度）
        for (int i = 0; i < count; i++)
        {
            var instr = instructions[i];
            if (!IsJumpOpCode(instr.OpCode))
            {
                continue;
            }

            int target = instr.IntOperand;
            int hops = 0;
            while (target >= 0 && target < count &&
                   instructions[target].OpCode == OpCode.Jump &&
                   instructions[target].IntOperand != target &&
                   hops < 16)
            {
                int next = instructions[target].IntOperand;
                if (func.ExceptionTable.Count > 0 &&
                    FoldWouldBypassFinallyUnwind(func, instructions, i, instr, target, next))
                {
                    break;
                }

                target = next;
                hops++;
            }

            if (target != instr.IntOperand)
            {
                instr.Operand = target;
                changed = true;
            }
        }

        var protectedTargets = CollectProtectedTargets(func);
        var result = new List<Instruction>(count);
        var oldToNew = new int[count + 1];
        Array.Fill(oldToNew, -1);
        bool structuralChanged = false;

        int idx = 0;
        while (idx < count)
        {
            var cur = instructions[idx];

            // Jump(idx + 1) -> 无效跳转到紧邻下一条指令
            if (cur.OpCode == OpCode.Jump && cur.IntOperand == idx + 1)
            {
                idx++;
                structuralChanged = true;
                continue;
            }

            if (idx + 1 < count && !protectedTargets.Contains(idx + 1))
            {
                var next = instructions[idx + 1];

                // 常量条件分支消除
                if (cur.OpCode == OpCode.LoadTrue && next.OpCode == OpCode.JumpIfFalse)
                {
                    idx += 2;
                    structuralChanged = true;
                    continue;
                }

                if (cur.OpCode == OpCode.LoadFalse && next.OpCode == OpCode.JumpIfTrue)
                {
                    idx += 2;
                    structuralChanged = true;
                    continue;
                }

                if ((cur.OpCode == OpCode.LoadFalse && next.OpCode == OpCode.JumpIfFalse) ||
                    (cur.OpCode == OpCode.LoadTrue && next.OpCode == OpCode.JumpIfTrue))
                {
                    oldToNew[idx] = result.Count;
                    result.Add(new Instruction(OpCode.Jump, next.IntOperand)
                        .WithDebugInfo(next.SourceFile, next.LineNumber, next.ColumnNumber));
                    idx += 2;
                    structuralChanged = true;
                    continue;
                }

                // 无副作用纯压栈紧跟 Pop -> 消除
                if (next.OpCode == OpCode.Pop &&
                    cur.OpCode is OpCode.LoadConst or OpCode.LoadLocal or OpCode.LoadNull or OpCode.LoadTrue or OpCode.LoadFalse)
                {
                    idx += 2;
                    structuralChanged = true;
                    continue;
                }
            }

            oldToNew[idx] = result.Count;
            result.Add(cur);
            idx++;

            // 不可达代码消除：无条件转移指令之后，直到下一个受保护目标之间的指令都不可达
            if (cur.OpCode is OpCode.Jump or OpCode.Return or OpCode.ReturnVoid or OpCode.Throw)
            {
                while (idx < count && !protectedTargets.Contains(idx))
                {
                    idx++;
                    structuralChanged = true;
                }
            }
        }

        if (structuralChanged)
        {
            ApplyRewrittenInstructions(func, result, oldToNew);
            changed = true;
        }

        return changed;
    }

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
