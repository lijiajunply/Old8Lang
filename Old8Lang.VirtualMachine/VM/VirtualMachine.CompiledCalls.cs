using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private bool TryResolveCompiledCallable(
        Instruction instruction,
        ClosureEnvironment? closureEnv,
        string funcName,
        out FunctionMetadata? function,
        out ClosureEnvironment? targetEnvironment,
        out ConstantPool? targetClosurePool)
    {
        function = null;
        targetEnvironment = null;
        targetClosurePool = null;

        if (closureEnv is { IsEmpty: false })
        {
            int hint = instruction.CachedClosureSlotIndex;
            VmValue? captured = null;
            if (hint >= 0 && closureEnv.TryGetLocalVmValueByHint(hint, funcName, out var hinted))
            {
                captured = hinted;
            }
            else if (closureEnv.TryGetLocalIndex(funcName, out var localIndex))
            {
                instruction.CachedClosureSlotIndex = localIndex;
                captured = closureEnv.GetLocalVmValue(localIndex);
            }

            if (captured is { } capturedValue && capturedValue.Kind == VmValueKind.Object)
            {
                if (capturedValue.AsObject is FunctionMetadata capturedFunction)
                {
                    function = capturedFunction;
                    return true;
                }

                if (capturedValue.AsObject is ClosureValue capturedClosure)
                {
                    function = capturedClosure.Function;
                    targetEnvironment = capturedClosure.CapturedVariables;
                    targetClosurePool = capturedClosure.ConstantPool;
                    return true;
                }
            }
        }

        if (TryGetGlobalVmValue(funcName, out var globalValue) &&
            globalValue.Kind == VmValueKind.Object)
        {
            if (globalValue.AsObject is FunctionMetadata globalFunction)
            {
                function = globalFunction;
                return true;
            }

            if (globalValue.AsObject is ClosureValue globalClosure)
            {
                function = globalClosure.Function;
                targetEnvironment = globalClosure.CapturedVariables;
                targetClosurePool = globalClosure.ConstantPool;
                return true;
            }
        }

        return false;
    }

    private VmValue InvokeCallByNameFallback(
        Instruction instruction,
        CompiledFunction self,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        VmValue[] locals,
        int argumentCount,
        VmValue a0 = default,
        VmValue a1 = default,
        VmValue a2 = default,
        VmValue a3 = default)
    {
        var frame = new CallFrame(self.Function, locals, self.Function.LocalCount, usesPooledLocals: false)
        {
            ClosureEnvironment = closureEnv,
            ConstantPool = pool,
            DefiningFile = definingFile
        };
        var stack = Stack;
        int baseline = stack.Count;
        try
        {
            if (argumentCount > 0) stack.Push(a0);
            if (argumentCount > 1) stack.Push(a1);
            if (argumentCount > 2) stack.Push(a2);
            if (argumentCount > 3) stack.Push(a3);
            ExecuteCallInstruction(instruction, frame);
            return stack.Pop();
        }
        finally
        {
            while (stack.Count > baseline)
            {
                stack.PopDiscard();
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private bool TryResolveCallByNameTarget(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        int argumentCount,
        out CompiledFunction? target,
        out ClosureEnvironment? targetEnvironment,
        out ConstantPool resolvedPool)
    {
        target = null;
        targetEnvironment = null;
        resolvedPool = pool;

        if (instruction.Operand is not object[] operands || operands.Length < 2 || operands[1] is not string funcName)
        {
            return false;
        }

        if (!TryResolveCompiledCallable(instruction, closureEnv, funcName,
                out var function, out targetEnvironment, out var targetClosurePool) ||
            function is null || function.IsAsync || function.IsGenerator ||
            !CanSkipNormalizeForPositionalCall(function, argumentCount) ||
            argumentCount != function.Parameters.Count)
        {
            return false;
        }

        target = GetCompiledFunctionCached(function);
        if (target is null || target.FastParameterKinds is null)
        {
            target = null;
            return false;
        }

        resolvedPool = targetClosurePool ?? pool;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeByName0(
        Instruction instruction,
        CompiledFunction self,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        VmValue[] locals)
    {
        if (TryResolveCallByNameTarget(instruction, definingFile, pool, closureEnv, 0,
                out var target, out var targetEnv, out var targetPool))
        {
            return InvokeCompiled0(target!, instruction, definingFile, targetPool, targetEnv, true, false);
        }

        return InvokeCallByNameFallback(instruction, self, definingFile, pool, closureEnv, locals, 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeByName1(
        Instruction instruction,
        CompiledFunction self,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        VmValue[] locals,
        VmValue a0)
    {
        if (TryResolveCallByNameTarget(instruction, definingFile, pool, closureEnv, 1,
                out var target, out var targetEnv, out var targetPool))
        {
            return InvokeCompiled1(target!, instruction, definingFile, targetPool, targetEnv, true, false, a0);
        }

        return InvokeCallByNameFallback(instruction, self, definingFile, pool, closureEnv, locals, 1, a0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeByName2(
        Instruction instruction,
        CompiledFunction self,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        VmValue[] locals,
        VmValue a0,
        VmValue a1)
    {
        if (TryResolveCallByNameTarget(instruction, definingFile, pool, closureEnv, 2,
                out var target, out var targetEnv, out var targetPool))
        {
            return InvokeCompiled2(target!, instruction, definingFile, targetPool, targetEnv, true, false, a0, a1);
        }

        return InvokeCallByNameFallback(instruction, self, definingFile, pool, closureEnv, locals, 2, a0, a1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeByName3(
        Instruction instruction,
        CompiledFunction self,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        VmValue[] locals,
        VmValue a0,
        VmValue a1,
        VmValue a2)
    {
        if (TryResolveCallByNameTarget(instruction, definingFile, pool, closureEnv, 3,
                out var target, out var targetEnv, out var targetPool))
        {
            return InvokeCompiled3(target!, instruction, definingFile, targetPool, targetEnv, true, false, a0, a1, a2);
        }

        return InvokeCallByNameFallback(instruction, self, definingFile, pool, closureEnv, locals, 3, a0, a1, a2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeByName4(
        Instruction instruction,
        CompiledFunction self,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        VmValue[] locals,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3)
    {
        if (TryResolveCallByNameTarget(instruction, definingFile, pool, closureEnv, 4,
                out var target, out var targetEnv, out var targetPool))
        {
            return InvokeCompiled4(target!, instruction, definingFile, targetPool, targetEnv, true, false, a0, a1, a2, a3);
        }

        return InvokeCallByNameFallback(instruction, self, definingFile, pool, closureEnv, locals, 4, a0, a1, a2, a3);
    }

    private VmValue InvokeDynamicFallback(
        Instruction instruction,
        int argumentCount,
        VmValue functionValue,
        VmValue a0 = default,
        VmValue a1 = default,
        VmValue a2 = default,
        VmValue a3 = default)
    {
        var stack = Stack;
        int baseline = stack.Count;
        try
        {
            stack.Push(functionValue);
            if (argumentCount > 0) stack.Push(a0);
            if (argumentCount > 1) stack.Push(a1);
            if (argumentCount > 2) stack.Push(a2);
            if (argumentCount > 3) stack.Push(a3);
            ExecuteCallDynamicInstruction(instruction);
            return stack.Pop();
        }
        finally
        {
            while (stack.Count > baseline)
            {
                stack.PopDiscard();
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private bool TryResolveDynamicTarget(
        VmValue functionValue,
        int argumentCount,
        out CompiledFunction? target,
        out ClosureEnvironment? targetEnvironment,
        out ConstantPool? targetClosurePool)
    {
        target = null;
        targetEnvironment = null;
        targetClosurePool = null;
        if (functionValue.Kind != VmValueKind.Object)
        {
            return false;
        }

        FunctionMetadata? function;
        if (functionValue.AsObject is ClosureValue closure)
        {
            function = closure.Function;
            targetEnvironment = closure.CapturedVariables;
            targetClosurePool = closure.ConstantPool;
        }
        else if (functionValue.AsObject is FunctionMetadata metadata)
        {
            function = metadata;
        }
        else
        {
            return false;
        }

        if (function.IsAsync || function.IsGenerator ||
            !CanSkipNormalizeForPositionalCall(function, argumentCount))
        {
            return false;
        }

        target = GetCompiledFunctionCached(function);
        return target is not null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallDynamic0(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue functionValue)
    {
        if (TryResolveDynamicTarget(functionValue, 0, out var target, out var env, out var closurePool))
        {
            return InvokeCompiled0(target!, instruction, definingFile, closurePool ?? pool, env, false, false);
        }

        return InvokeDynamicFallback(instruction, 0, functionValue);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallDynamic1(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue functionValue,
        VmValue a0)
    {
        if (TryResolveDynamicTarget(functionValue, 1, out var target, out var env, out var closurePool))
        {
            return InvokeCompiled1(target!, instruction, definingFile, closurePool ?? pool, env, false, false, a0);
        }

        return InvokeDynamicFallback(instruction, 1, functionValue, a0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallDynamic2(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue functionValue,
        VmValue a0,
        VmValue a1)
    {
        if (TryResolveDynamicTarget(functionValue, 2, out var target, out var env, out var closurePool))
        {
            return InvokeCompiled2(target!, instruction, definingFile, closurePool ?? pool, env, false, false, a0, a1);
        }

        return InvokeDynamicFallback(instruction, 2, functionValue, a0, a1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallDynamic3(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue functionValue,
        VmValue a0,
        VmValue a1,
        VmValue a2)
    {
        if (TryResolveDynamicTarget(functionValue, 3, out var target, out var env, out var closurePool))
        {
            return InvokeCompiled3(target!, instruction, definingFile, closurePool ?? pool, env, false, false, a0, a1, a2);
        }

        return InvokeDynamicFallback(instruction, 3, functionValue, a0, a1, a2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallDynamic4(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue functionValue,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3)
    {
        if (TryResolveDynamicTarget(functionValue, 4, out var target, out var env, out var closurePool))
        {
            return InvokeCompiled4(target!, instruction, definingFile, closurePool ?? pool, env, false, false, a0, a1, a2, a3);
        }

        return InvokeDynamicFallback(instruction, 4, functionValue, a0, a1, a2, a3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect0(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target) =>
        InvokeCompiled0(target, instruction, definingFile, pool, null, true, false);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect1(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0) =>
        InvokeCompiled1(target, instruction, definingFile, pool, null, true, false, a0);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect2(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0,
        VmValue a1) =>
        InvokeCompiled2(target, instruction, definingFile, pool, null, true, false, a0, a1);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect3(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0,
        VmValue a1,
        VmValue a2) =>
        InvokeCompiled3(target, instruction, definingFile, pool, null, true, false, a0, a1, a2);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect4(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3) =>
        InvokeCompiled4(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect5(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4) =>
        InvokeCompiled5(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect6(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5) =>
        InvokeCompiled6(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect7(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6) =>
        InvokeCompiled7(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5, a6);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledInvokeDirect8(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        CompiledFunction target,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6,
        VmValue a7) =>
        InvokeCompiled8(target, instruction, definingFile, pool, null, true, false, a0, a1, a2, a3, a4, a5, a6, a7);

    private VmValue InvokeMethodFallback(
        Instruction instruction,
        int argumentCount,
        VmValue receiver,
        VmValue a0 = default,
        VmValue a1 = default,
        VmValue a2 = default)
    {
        var stack = Stack;
        int baseline = stack.Count;
        try
        {
            stack.Push(receiver);
            if (argumentCount > 1) stack.Push(a0);
            if (argumentCount > 2) stack.Push(a1);
            if (argumentCount > 3) stack.Push(a2);
            ExecuteExceptionOperation(instruction, null!);
            return stack.Pop();
        }
        finally
        {
            while (stack.Count > baseline)
            {
                stack.PopDiscard();
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private bool TryGetCompiledMethodTarget(
        Instruction instruction,
        VmValue receiver,
        int argumentCount,
        ConstantPool pool,
        out CompiledFunction? target,
        out ConstantPool targetPool)
    {
        target = null;
        targetPool = pool;
        if (instruction.Operand is not object[] operands || operands.Length != 2)
        {
            return false;
        }

        if (receiver.Kind != VmValueKind.Object ||
            receiver.AsObject is not BytecodeObjectInstance bytecodeObject ||
            bytecodeObject.Metadata is not { } metadata ||
            instruction.InlineCache is not MethodCallInlineCache methodCache)
        {
            return false;
        }

        var entry = LookupMethodCallInlineCache(methodCache, metadata);
        if (entry is not { CanFastPositional: true } ||
            entry.ExpectedArgCount != argumentCount ||
            entry.FastParamKinds is null)
        {
            return false;
        }

        target = GetCompiledFunctionCached(entry.Method.Function);
        if (target is null || target.FastParameterKinds is null)
        {
            target = null;
            return false;
        }

        targetPool = entry.ModuleConstantPool ?? pool;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallMethod1(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue receiver)
    {
        if (instruction.Operand is object[] { Length: 2 } operands &&
            operands[1] is string methodName &&
            receiver.Kind == VmValueKind.Object)
        {
            var receiverObject = receiver.AsObject;
            if (receiverObject is List<object?> list)
            {
                if (methodName == "Count" || methodName == "Length")
                    return VmValue.FromInt(list.Count);
                if (methodName == "IsEmpty")
                    return VmValue.FromBool(list.Count == 0);
            }
            else if (receiverObject is string text && methodName == "Length")
            {
                return VmValue.FromInt(text.Length);
            }
            else if (receiverObject is Dictionary<object, object?> dictionary &&
                     (methodName == "Count" || methodName == "Length"))
            {
                return VmValue.FromInt(dictionary.Count);
            }
            else if (TryGetCompiledMethodTarget(instruction, receiver, 1, pool,
                         out var target, out var targetPool))
            {
                return InvokeCompiled1(target!, instruction, definingFile, targetPool, null, true, true, receiver);
            }
        }

        return InvokeMethodFallback(instruction, 1, receiver);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallMethod2(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue receiver,
        VmValue a0)
    {
        if (instruction.Operand is object[] { Length: 2 } operands &&
            operands[1] is string methodName &&
            receiver.Kind == VmValueKind.Object)
        {
            var receiverObject = receiver.AsObject;
            if (receiverObject is List<object?> list && (methodName == "Add" || methodName == "add"))
            {
                list.Add(a0.ToObject());
                return a0;
            }

            if (receiverObject is Dictionary<object, object?> dictionary && methodName == "ContainsKey")
            {
                var key = a0.ToObject();
                return VmValue.FromBool(key is not null && dictionary.ContainsKey(key));
            }

            if (TryGetCompiledMethodTarget(instruction, receiver, 2, pool,
                    out var target, out var targetPool))
            {
                return InvokeCompiled2(target!, instruction, definingFile, targetPool, null, true, true, receiver, a0);
            }
        }

        return InvokeMethodFallback(instruction, 2, receiver, a0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallMethod3(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue receiver,
        VmValue a0,
        VmValue a1)
    {
        if (TryGetCompiledMethodTarget(instruction, receiver, 3, pool,
                out var target, out var targetPool))
        {
            return InvokeCompiled3(target!, instruction, definingFile, targetPool, null, true, true, receiver, a0, a1);
        }

        return InvokeMethodFallback(instruction, 3, receiver, a0, a1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledCallMethod4(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue receiver,
        VmValue a0,
        VmValue a1,
        VmValue a2)
    {
        if (TryGetCompiledMethodTarget(instruction, receiver, 4, pool,
                out var target, out var targetPool))
        {
            return InvokeCompiled4(target!, instruction, definingFile, targetPool, null, true, true, receiver, a0, a1, a2);
        }

        return InvokeMethodFallback(instruction, 4, receiver, a0, a1, a2);
    }
}
