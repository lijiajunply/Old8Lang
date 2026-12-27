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
        BytecodeOptimizationPasses.RunSuperinstructionFusion(func, constantPool);

        // 局部变量槽位压缩
        BytecodeOptimizationPasses.RunLocalSlotCompaction(func);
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

        var protectedTargets = BytecodeOptimizationPasses.CollectProtectedTargets(func);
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
            BytecodeOptimizationPasses.ApplyRewrittenInstructions(func, result, oldToNew);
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
                    if (r is < int.MinValue or > int.MaxValue)
                        return false; // 保留到运行期按 C4 抛 OVERFLOW_ERROR
                    result = (int)r;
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
                    if (r is < int.MinValue or > int.MaxValue)
                        return false; // 保留到运行期按 C4 抛 OVERFLOW_ERROR
                    result = (int)r;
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
                    if (r is < int.MinValue or > int.MaxValue)
                        return false; // 保留到运行期按 C4 抛 OVERFLOW_ERROR
                    result = (int)r;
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
            if (!BytecodeOptimizationPasses.IsJumpOpCode(instr.OpCode))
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
                    BytecodeOptimizationPasses.FoldWouldBypassFinallyUnwind(func, instructions, i, instr, target, next))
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

        var protectedTargets = BytecodeOptimizationPasses.CollectProtectedTargets(func);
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
            BytecodeOptimizationPasses.ApplyRewrittenInstructions(func, result, oldToNew);
            changed = true;
        }

        return changed;
    }
}

