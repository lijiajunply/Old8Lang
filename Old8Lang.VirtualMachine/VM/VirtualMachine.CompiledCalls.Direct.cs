using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect0(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled0(target, instruction, definingFile, pool, null, true, false)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 0);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled0(current, instruction, definingFile, pool, null, true, false)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect1(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled1(target, instruction, definingFile, pool, null, true, false, a0)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 1, a0);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled1(current, instruction, definingFile, pool, null, true, false, a0)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 1, a0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect2(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0,
        VmValue a1)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled2(target, instruction, definingFile, pool, null, true, false, a0, a1)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 2, a0, a1);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled2(current, instruction, definingFile, pool, null, true, false, a0, a1)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 2, a0, a1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect3(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0,
        VmValue a1,
        VmValue a2)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled3(target, instruction, definingFile, pool, null, true, false, a0, a1, a2)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 3, a0, a1, a2);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled3(current, instruction, definingFile, pool, null, true, false, a0, a1, a2)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 3, a0, a1, a2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect4(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled4(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 4, a0, a1, a2, a3);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled4(current, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 4, a0, a1, a2, a3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect5(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled5(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 5, a0, a1, a2, a3, a4);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled5(current, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 5, a0, a1, a2, a3, a4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect6(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled6(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 6, a0, a1, a2, a3, a4, a5);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled6(current, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 6, a0, a1, a2, a3, a4, a5);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect7(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled7(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5, a6)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 7, a0, a1, a2, a3, a4, a5, a6);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled7(current, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5, a6)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 7, a0, a1, a2, a3, a4, a5, a6);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect8(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        bool eagerTarget,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6,
        VmValue a7)
    {
        if (eagerTarget)
        {
            return !_toolingEnabled && !isConcurrent
                ? InvokeCompiled8(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5, a6, a7)
                : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 8, a0, a1, a2, a3, a4, a5, a6, a7);
        }

        return ResolveDirectTarget(target, isConcurrent, false) is { } current
            ? InvokeCompiled8(current, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5, a6, a7)
            : InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 8, a0, a1, a2, a3, a4, a5, a6, a7);
    }
}
