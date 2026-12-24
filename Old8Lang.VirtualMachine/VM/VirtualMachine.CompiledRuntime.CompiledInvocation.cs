using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.CompiledRuntime.</summary>
public partial class VirtualMachine
{

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled1(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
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

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled2(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled3(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled4(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled5(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled6(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
                if (localCount > 5) rented[5] = a5;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled7(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
                if (localCount > 5) rented[5] = a5;
                if (localCount > 6) rented[6] = a6;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 6, a6, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled8(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6,
        VmValue a7)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
                if (localCount > 5) rented[5] = a5;
                if (localCount > 6) rented[6] = a6;
                if (localCount > 7) rented[7] = a7;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 6, a6, callInstruction, definingFile, rented);
                ValidateCompiledArgument(kinds, function, 7, a7, callInstruction, definingFile, rented);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }
}
