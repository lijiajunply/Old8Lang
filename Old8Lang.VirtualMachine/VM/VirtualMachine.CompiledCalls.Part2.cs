using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.CompiledCalls.</summary>
public partial class VirtualMachine
{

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
                if (methodName is "Count" or "Length")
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
