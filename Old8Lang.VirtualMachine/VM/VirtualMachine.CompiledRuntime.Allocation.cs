using System.Buffers;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    internal VmValue CompiledLoadThis(Instruction instruction, ClosureEnvironment? closureEnv, VmValue[] locals)
    {
        if (closureEnv is { } env &&
            env.TryGetVmValue("this", out var capturedThis) &&
            !capturedThis.IsNull)
        {
            return capturedThis;
        }

        if (locals.Length > 0)
        {
            var thisVal = CompiledLoadLocal(locals, 0);
            if (!thisVal.IsNull)
            {
                return thisVal;
            }
        }

        throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledNewObject(Instruction instruction, BytecodeFile definingFile)
    {
        if (instruction.InlineCache is NewObjectInlineCache cached &&
            cached.OwnerId == _globalsOwnerId)
        {
            var layout = cached.Layout;
            var instance = AllocateObjectInstanceFromLayout(cached.Class, layout);
            if (layout.RequiresPropertyInitGuard)
            {
                BeginCompiledObjectInitialization(instance);
            }

            return VmValue.FromReference(instance);
        }

        return CompiledNewObjectSlow(instruction, definingFile);
    }
}
