using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure0(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 0);
        }

        return InvokeCompiledPure0(instruction, definingFile, pool, target);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure1(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 1, a0);
        }

        return InvokeCompiledPure1(instruction, definingFile, pool, target, a0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure2(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0, VmValue a1)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 2, a0, a1);
        }

        return InvokeCompiledPure2(instruction, definingFile, pool, target, a0, a1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure3(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0, VmValue a1, VmValue a2)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 3, a0, a1, a2);
        }

        return InvokeCompiledPure3(instruction, definingFile, pool, target, a0, a1, a2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure4(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 4, a0, a1, a2, a3);
        }

        return InvokeCompiledPure4(instruction, definingFile, pool, target, a0, a1, a2, a3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure5(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 5, a0, a1, a2, a3, a4);
        }

        return InvokeCompiledPure5(instruction, definingFile, pool, target, a0, a1, a2, a3, a4);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure6(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4, VmValue a5)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 6, a0, a1, a2, a3, a4, a5);
        }

        return InvokeCompiledPure6(instruction, definingFile, pool, target, a0, a1, a2, a3, a4, a5);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure7(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4, VmValue a5, VmValue a6)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 7, a0, a1, a2, a3, a4, a5, a6);
        }

        return InvokeCompiledPure7(instruction, definingFile, pool, target, a0, a1, a2, a3, a4, a5, a6);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirectPure8(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        bool isConcurrent,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4, VmValue a5, VmValue a6, VmValue a7)
    {
        if (_toolingEnabled || isConcurrent)
        {
            return InvokeDirectThroughFrame(instruction, definingFile, pool, target.Function, 8, a0, a1, a2, a3, a4, a5, a6, a7);
        }

        return InvokeCompiledPure8(instruction, definingFile, pool, target, a0, a1, a2, a3, a4, a5, a6, a7);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure0(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure1(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure2(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0, VmValue a1)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                rented[1] = a1;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure3(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0, VmValue a1, VmValue a2)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                rented[1] = a1;
                rented[2] = a2;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure4(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                rented[1] = a1;
                rented[2] = a2;
                rented[3] = a3;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure5(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                rented[1] = a1;
                rented[2] = a2;
                rented[3] = a3;
                rented[4] = a4;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure6(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4, VmValue a5)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                rented[1] = a1;
                rented[2] = a2;
                rented[3] = a3;
                rented[4] = a4;
                rented[5] = a5;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure7(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4, VmValue a5, VmValue a6)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                rented[1] = a1;
                rented[2] = a2;
                rented[3] = a3;
                rented[4] = a4;
                rented[5] = a5;
                rented[6] = a6;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 6, a6, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPure8(
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0, VmValue a1, VmValue a2, VmValue a3, VmValue a4, VmValue a5, VmValue a6, VmValue a7)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                rented[1] = a1;
                rented[2] = a2;
                rented[3] = a3;
                rented[4] = a4;
                rented[5] = a5;
                rented[6] = a6;
                rented[7] = a7;
            }
            if (target.FastParameterKinds is { } kinds)
            {
                ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 6, a6, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 7, a7, callInstruction, definingFile, rented);
            }
            _delegateExecutions++;
            bool hasValue = target.Body(target, this, rented, null, pool, definingFile, out var result);
            return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }
}
