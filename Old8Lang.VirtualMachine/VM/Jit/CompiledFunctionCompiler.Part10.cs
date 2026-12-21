using System.Reflection;
using System.Reflection.Emit;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from CompiledFunctionCompiler.</summary>
public partial class VirtualMachine
{
private sealed partial class CompiledFunctionCompiler
{

        private CompiledFunctionBody CompileBody(
            FunctionMetadata function,
            Instruction[] instructions,
            CompiledFunction target)
        {
            int count = instructions.Length;
            var depth = ComputeStackDepths(instructions);
            int maxDepth = 0;
            for (int i = 0; i < count; i++)
            {
                if (depth[i] > maxDepth) maxDepth = depth[i];
            }

            if (maxDepth > 128)
            {
                throw new UnsupportedCompiledFunctionException();
            }

            var incomingJumps = BuildIncomingJumpCounts(instructions);
            _staticRefs = [];
            _currentFunction = function;
            _currentInstructions = instructions;
            _currentHasLoop = false;
            for (int i = 0; i < instructions.Length; i++)
            {
                var candidate = instructions[i];
                if (IsJumpOpcode(candidate.OpCode) && candidate.IntOperand >= 0 &&
                    candidate.IntOperand <= i)
                {
                    _currentHasLoop = true;
                    break;
                }
            }

            _globalSlotCacheLocals = new Dictionary<string, LocalBuilder>(StringComparer.Ordinal);
            _currentMayHaveClosureEnv = _vm.FunctionMayHaveClosureEnvironment(function);
            _approxCallMethodReceiverClass =
                ComputeApproxCallMethodReceiverClasses(function, instructions, depth, maxDepth);
            _inlineDynamicCallTargets =
                ComputeInlineDynamicCallTargets(instructions, depth);

            var dm = new DynamicMethod(
                $"$o8_compiled_{function.Name}_{count}",
                typeof(bool),
                [
                    typeof(CompiledFunction),
                    typeof(VirtualMachine),
                    typeof(VmValue[]),
                    typeof(ClosureEnvironment),
                    typeof(ConstantPool),
                    typeof(BytecodeFile),
                    typeof(VmValue).MakeByRefType()
                ],
                typeof(VirtualMachine).Module,
                skipVisibility: true);

            _il = dm.GetILGenerator();
            _stackLocals = new LocalBuilder[Math.Max(1, maxDepth)];
            for (int i = 0; i < _stackLocals.Length; i++)
            {
                _stackLocals[i] = _il.DeclareLocal(typeof(VmValue));
            }

            _tempLong = _il.DeclareLocal(typeof(long));
            _instructionsLocal = _il.DeclareLocal(typeof(Instruction[]));
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldfld, CompiledInstructionsField);
            _il.Emit(OpCodes.Stloc, _instructionsLocal);
            _hasClosureEnvLocal = _il.DeclareLocal(typeof(bool));
            if (_currentMayHaveClosureEnv)
            {
                var noClosureEnv = _il.DefineLabel();
                var closureEnvReady = _il.DefineLabel();
                _il.Emit(OpCodes.Ldarg_3);
                _il.Emit(OpCodes.Brfalse, noClosureEnv);
                _il.Emit(OpCodes.Ldarg_3);
                _il.Emit(OpCodes.Callvirt, ClosureEnvIsEmptyGetter);
                _il.Emit(OpCodes.Ldc_I4_0);
                _il.Emit(OpCodes.Ceq);
                _il.Emit(OpCodes.Stloc, _hasClosureEnvLocal);
                _il.Emit(OpCodes.Br, closureEnvReady);
                _il.MarkLabel(noClosureEnv);
                _il.Emit(OpCodes.Ldc_I4_0);
                _il.Emit(OpCodes.Stloc, _hasClosureEnvLocal);
                _il.MarkLabel(closureEnvReady);
            }
            _ownerIdLocal = _il.DeclareLocal(typeof(long));
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldfld, GlobalsOwnerIdField);
            _il.Emit(OpCodes.Stloc, _ownerIdLocal);
            _globalsStateLocal = _il.DeclareLocal(typeof(GlobalTableState));
            _isConcurrentLocal = _il.DeclareLocal(typeof(bool));
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldfld, GlobalsStateField);
            _il.Emit(OpCodes.Stloc, _globalsStateLocal);
            EmitRefreshConcurrencyFlag();
            _tempVmField = null;
            _tempVmBField = null;
            _labels = new Label[count];
            for (int i = 0; i < count; i++)
            {
                _labels[i] = _il.DefineLabel();
            }

            var skipIndices = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                if (depth[i] < 0 || skipIndices.Contains(i))
                {
                    continue;
                }

                _il.MarkLabel(_labels[i]);
                var instruction = instructions[i];
                int d = depth[i];

                if (IsFusableArithmetic(instruction.OpCode) &&
                    i + 4 < count &&
                    incomingJumps[i + 1] == 0 &&
                    TryGetGuardPattern(instructions, incomingJumps, i + 1, out var fusedGuard, out _) &&
                    GuardMatchesArithmetic(instruction, instructions[i + 1], fusedGuard))
                {
                    EmitFusedArithmeticWriteBack(instructions, i, fusedGuard, d, target);
                    for (int k = i + 1; k <= i + 4; k++)
                    {
                        skipIndices.Add(k);
                    }

                    continue;
                }

                if (TryEmitFusedGlobalArithmeticWriteBack(
                        instructions, incomingJumps, i, d, target, skipIndices))
                {
                    continue;
                }

                EmitInstruction(instructions, incomingJumps, i, d, instruction, target, skipIndices);
            }

            _il.Emit(OpCodes.Ldarg_S, (byte)6);
            _il.Emit(OpCodes.Initobj, typeof(VmValue));
            _il.Emit(OpCodes.Ldc_I4_0);
            _il.Emit(OpCodes.Ret);

            target.StaticRefs = [.. _staticRefs];
            return (CompiledFunctionBody)dm.CreateDelegate(typeof(CompiledFunctionBody));
        }
}
}
