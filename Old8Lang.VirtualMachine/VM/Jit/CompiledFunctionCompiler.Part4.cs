using System.Reflection;
using System.Reflection.Emit;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private sealed partial class CompiledFunctionCompiler
    {
        private FunctionMetadata? _currentFunction;
        private Instruction[] _currentInstructions = [];
        private bool _currentHasLoop;
        private bool _currentMayHaveClosureEnv;
        private Dictionary<string, LocalBuilder> _globalSlotCacheLocals = new(StringComparer.Ordinal);
        private FunctionMetadata?[] _inlineDynamicCallTargets = [];
        private Dictionary<string, FunctionMetadata>? _dynamicGlobalFunctionCandidates;

        private void EmitValidateReturnCall(int index, int valueSlot)
        {
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldfld, CompiledFunctionField);
            _il.Emit(OpCodes.Ldloc, _stackLocals[valueSlot]);
            _il.Emit(OpCodes.Call, HValidateReturn);
        }

        private void EmitFusedArithmeticWriteBack(
            Instruction[] instructions,
            int arithmeticIndex,
            GuardPattern guard,
            int depth,
            CompiledFunction self)
        {
            var arithmetic = instructions[arithmeticIndex];
            int dst = (arithmetic.IntOperand >> 16) & 0xFFFF;
            int srcOrConst = arithmetic.IntOperand & 0xFFFF;
            bool isConst = arithmetic.OpCode is OpCode.AddLocalConst or OpCode.SubLocalConst;
            MethodInfo opMethod = arithmetic.OpCode is OpCode.AddLocalConst or OpCode.AddLocals
                ? VmAdd
                : arithmetic.OpCode is OpCode.SubLocalConst or OpCode.SubLocals
                    ? VmSub
                    : VmMul;

            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();

            // 局部目标必须是直接 Int（UpValue 不是 Int 会走慢路径）
            _il.Emit(OpCodes.Ldarg_2);
            _il.Emit(OpCodes.Ldc_I4, dst);
            _il.Emit(OpCodes.Ldelem, typeof(VmValue));
            _il.Emit(OpCodes.Stloc, TempVm);
            EmitKindCheckLocal(TempVm, VmValueKind.Int, slow);

            if (isConst)
            {
                _il.Emit(OpCodes.Ldarg_S, (byte)4);
                _il.Emit(OpCodes.Ldc_I4, srcOrConst);
                _il.Emit(OpCodes.Callvirt, ConstantPoolGetValue);
                _il.Emit(OpCodes.Stloc, TempVmB);
                EmitKindCheckLocal(TempVmB, VmValueKind.Int, slow);
            }
            else
            {
                _il.Emit(OpCodes.Ldarg_2);
                _il.Emit(OpCodes.Ldc_I4, srcOrConst);
                _il.Emit(OpCodes.Ldelem, typeof(VmValue));
                _il.Emit(OpCodes.Stloc, TempVmB);
                EmitKindCheckLocal(TempVmB, VmValueKind.Int, slow);
            }

            _il.Emit(OpCodes.Ldloca, TempVm);
            _il.Emit(OpCodes.Ldfld, RawBitsField);
            _il.Emit(OpCodes.Ldloca, TempVmB);
            _il.Emit(OpCodes.Ldfld, RawBitsField);
            if (opMethod == VmAdd)
            {
                _il.Emit(OpCodes.Add);
            }
            else if (opMethod == VmSub)
            {
                _il.Emit(OpCodes.Sub);
            }
            else
            {
                _il.Emit(OpCodes.Mul);
            }

            _il.Emit(OpCodes.Stloc, _tempLong);
            _il.Emit(OpCodes.Ldloc, _tempLong);
            _il.Emit(OpCodes.Ldc_I8, (long)int.MaxValue);
            _il.Emit(OpCodes.Bgt, slow);
            _il.Emit(OpCodes.Ldloc, _tempLong);
            _il.Emit(OpCodes.Ldc_I8, (long)int.MinValue);
            _il.Emit(OpCodes.Blt, slow);

            _il.Emit(OpCodes.Ldarg_2);
            _il.Emit(OpCodes.Ldc_I4, dst);
            _il.Emit(OpCodes.Ldloc, _tempLong);
            _il.Emit(OpCodes.Conv_I4);
            _il.Emit(OpCodes.Call, FromIntMethod);
            _il.Emit(OpCodes.Stelem, typeof(VmValue));
            _il.Emit(OpCodes.Br, done);

            _il.MarkLabel(slow);
            EmitGenericLocalArithmetic(arithmetic, depth);
            EmitGuardStore(guard, depth + 1, self);
            _il.MarkLabel(done);
        }

        private void EmitKindCheckLocal(LocalBuilder local, VmValueKind kind, Label fail)
        {
            _il.Emit(OpCodes.Ldloca, local);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)kind);
            _il.Emit(OpCodes.Bne_Un, fail);
        }

        private void EmitLoadKindAddress(int slot)
        {
            _il.Emit(OpCodes.Ldloca, _stackLocals[slot]);
        }

        private void EmitLoadAsInt(int slot)
        {
            _il.Emit(OpCodes.Ldloca, _stackLocals[slot]);
            _il.Emit(OpCodes.Ldfld, RawBitsField);
            _il.Emit(OpCodes.Conv_I4);
        }

        private void EmitGenericLocalArithmetic(Instruction instruction, int destinationDepth)
        {
            int dst = (instruction.IntOperand >> 16) & 0xFFFF;
            int srcOrConst = instruction.IntOperand & 0xFFFF;
            bool isConst = instruction.OpCode is OpCode.AddLocalConst or OpCode.SubLocalConst;
            MethodInfo opMethod = instruction.OpCode is OpCode.AddLocalConst or OpCode.AddLocals
                ? VmAdd
                : instruction.OpCode is OpCode.SubLocalConst or OpCode.SubLocals
                    ? VmSub
                    : VmMul;

            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldarg_2);
            _il.Emit(OpCodes.Ldc_I4, dst);
            _il.Emit(OpCodes.Call, HLoadLocal);
            if (isConst)
            {
                _il.Emit(OpCodes.Ldarg_S, (byte)4);
                _il.Emit(OpCodes.Ldc_I4, srcOrConst);
                _il.Emit(OpCodes.Callvirt, ConstantPoolGetValue);
            }
            else
            {
                _il.Emit(OpCodes.Ldarg_2);
                _il.Emit(OpCodes.Ldc_I4, srcOrConst);
                _il.Emit(OpCodes.Call, HLoadLocal);
            }

            _il.Emit(OpCodes.Call, opMethod);
            _il.Emit(OpCodes.Stloc, _stackLocals[destinationDepth]);
        }

        private void EmitRefreshConcurrencyFlag()
        {
            _il.Emit(OpCodes.Ldloc, _globalsStateLocal);
            _il.Emit(OpCodes.Volatile);
            _il.Emit(OpCodes.Ldfld, GlobalTableStateIsConcurrentField);
            _il.Emit(OpCodes.Stloc, _isConcurrentLocal);
        }

        private void EmitGlobalSlotRead(LocalBuilder slotLocal, LocalBuilder destination)
        {
            var fast = _il.DefineLabel();
            var done = _il.DefineLabel();
            _il.Emit(OpCodes.Ldloc, _isConcurrentLocal);
            _il.Emit(OpCodes.Brfalse, fast);
            _il.Emit(OpCodes.Ldloc, slotLocal);
            _il.Emit(OpCodes.Call, GlobalSlotGetValue);
            _il.Emit(OpCodes.Stloc, destination);
            _il.Emit(OpCodes.Br, done);
            _il.MarkLabel(fast);
            _il.Emit(OpCodes.Ldloc, slotLocal);
            _il.Emit(OpCodes.Ldfld, GlobalSlotValueField);
            _il.Emit(OpCodes.Stloc, destination);
            _il.MarkLabel(done);
        }

        private void EmitGlobalSlotWrite(LocalBuilder slotLocal, LocalBuilder valueLocal)
        {
            var fast = _il.DefineLabel();
            var done = _il.DefineLabel();
            _il.Emit(OpCodes.Ldloc, _isConcurrentLocal);
            _il.Emit(OpCodes.Brfalse, fast);
            _il.Emit(OpCodes.Ldloc, slotLocal);
            _il.Emit(OpCodes.Ldloc, valueLocal);
            _il.Emit(OpCodes.Call, GlobalSlotSetValue);
            _il.Emit(OpCodes.Br, done);
            _il.MarkLabel(fast);
            _il.Emit(OpCodes.Ldloc, slotLocal);
            _il.Emit(OpCodes.Ldloc, valueLocal);
            _il.Emit(OpCodes.Stfld, GlobalSlotValueField);
            _il.MarkLabel(done);
        }

        private LocalBuilder GetGlobalSlotCacheLocal(string name)
        {
            if (!_globalSlotCacheLocals.TryGetValue(name, out var local))
            {
                local = _il.DeclareLocal(typeof(GlobalSlot));
                _globalSlotCacheLocals[name] = local;
            }

            return local;
        }

        private void EmitCacheResolvedGlobalSlotIfValid(int index, LocalBuilder cacheLocal)
        {
            var skip = _il.DefineLabel();
            var temp = _il.DeclareLocal(typeof(GlobalSlot));
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldfld, CachedGlobalSlotField);
            _il.Emit(OpCodes.Stloc, temp);
            _il.Emit(OpCodes.Ldloc, temp);
            _il.Emit(OpCodes.Brfalse, skip);
            _il.Emit(OpCodes.Ldloc, temp);
            _il.Emit(OpCodes.Ldfld, GlobalSlotOwnerField);
            _il.Emit(OpCodes.Ldloc, _ownerIdLocal);
            _il.Emit(OpCodes.Bne_Un, skip);
            _il.Emit(OpCodes.Ldloc, temp);
            _il.Emit(OpCodes.Stloc, cacheLocal);
            _il.MarkLabel(skip);
        }

        private void EmitLoadGlobalInline(int index, int destinationSlot)
        {
            var slow = _il.DefineLabel();
            var globalPath = _il.DefineLabel();
            var done = _il.DefineLabel();

            // 由 MakeClosure 目标结构分析判断函数是否可能拿到非空闭包环境（结果不依赖未序列化字段）。
            if (_currentMayHaveClosureEnv)
            {
                _il.Emit(OpCodes.Ldloc, _hasClosureEnvLocal);
                _il.Emit(OpCodes.Brfalse, globalPath);

                // 闭包捕获变量快速路径：命中指令缓存的槽位提示时零字典查找、零装箱。
                var hintLocal = _il.DeclareLocal(typeof(int));
                var capturedValueLocal = _il.DeclareLocal(typeof(VmValue));
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Ldfld, InstructionCachedClosureSlotField);
                _il.Emit(OpCodes.Stloc, hintLocal);
                _il.Emit(OpCodes.Ldloc, hintLocal);
                _il.Emit(OpCodes.Ldc_I4_0);
                _il.Emit(OpCodes.Blt, slow);
                _il.Emit(OpCodes.Ldarg_3);
                _il.Emit(OpCodes.Ldloc, hintLocal);
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Callvirt, InstructionOperandGetter);
                _il.Emit(OpCodes.Castclass, typeof(string));
                _il.Emit(OpCodes.Ldloca, capturedValueLocal);
                _il.Emit(OpCodes.Callvirt, ClosureTryGetLocalVmValueByHint);
                _il.Emit(OpCodes.Brfalse, slow);
                _il.Emit(OpCodes.Ldloc, capturedValueLocal);
                _il.Emit(OpCodes.Stloc, _stackLocals[destinationSlot]);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(globalPath);
            bool useCache = _currentHasLoop;
            LocalBuilder? cacheLocal = null;
            if (useCache)
            {
                string name = (string)_currentInstructions[index].Operand!;
                cacheLocal = GetGlobalSlotCacheLocal(name);
                var cacheHit = _il.DefineLabel();
                _il.Emit(OpCodes.Ldloc, cacheLocal);
                _il.Emit(OpCodes.Brtrue, cacheHit);

                var resolveSlot = _il.DeclareLocal(typeof(GlobalSlot));
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Ldfld, CachedGlobalSlotField);
                _il.Emit(OpCodes.Stloc, resolveSlot);
                _il.Emit(OpCodes.Ldloc, resolveSlot);
                _il.Emit(OpCodes.Brfalse, slow);
                _il.Emit(OpCodes.Ldloc, resolveSlot);
                _il.Emit(OpCodes.Ldfld, GlobalSlotOwnerField);
                _il.Emit(OpCodes.Ldloc, _ownerIdLocal);
                _il.Emit(OpCodes.Bne_Un, slow);
                _il.Emit(OpCodes.Ldloc, resolveSlot);
                _il.Emit(OpCodes.Stloc, cacheLocal);

                _il.MarkLabel(cacheHit);
                EmitGlobalSlotRead(cacheLocal, _stackLocals[destinationSlot]);
                _il.Emit(OpCodes.Br, done);
            }
            else
            {
                var slotLocal = _il.DeclareLocal(typeof(GlobalSlot));
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Ldfld, CachedGlobalSlotField);
                _il.Emit(OpCodes.Stloc, slotLocal);
                _il.Emit(OpCodes.Ldloc, slotLocal);
                _il.Emit(OpCodes.Brfalse, slow);
                _il.Emit(OpCodes.Ldloc, slotLocal);
                _il.Emit(OpCodes.Ldfld, GlobalSlotOwnerField);
                _il.Emit(OpCodes.Ldloc, _ownerIdLocal);
                _il.Emit(OpCodes.Bne_Un, slow);
                EmitGlobalSlotRead(slotLocal, _stackLocals[destinationSlot]);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(slow);
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_3);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Call, HLoadGlobal);
            _il.Emit(OpCodes.Stloc, _stackLocals[destinationSlot]);
            if (useCache && cacheLocal is not null)
            {
                EmitCacheResolvedGlobalSlotIfValid(index, cacheLocal);
            }

            _il.MarkLabel(done);
        }

        private void EmitStoreGlobalInline(int index, int valueSlot)
        {
            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();

            // 只有可能拿到闭包环境的函数才需要运行期分支：捕获变量必须写回共享单元而不是全局槽。
            if (_currentMayHaveClosureEnv)
            {
                _il.Emit(OpCodes.Ldloc, _hasClosureEnvLocal);
                _il.Emit(OpCodes.Brtrue, slow);
            }

            bool useCache = _currentHasLoop;
            LocalBuilder? cacheLocal = null;
            if (useCache)
            {
                string name = (string)_currentInstructions[index].Operand!;
                cacheLocal = GetGlobalSlotCacheLocal(name);
                var cacheHit = _il.DefineLabel();
                _il.Emit(OpCodes.Ldloc, cacheLocal);
                _il.Emit(OpCodes.Brtrue, cacheHit);

                var resolveSlot = _il.DeclareLocal(typeof(GlobalSlot));
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Ldfld, CachedGlobalSlotField);
                _il.Emit(OpCodes.Stloc, resolveSlot);
                _il.Emit(OpCodes.Ldloc, resolveSlot);
                _il.Emit(OpCodes.Brfalse, slow);
                _il.Emit(OpCodes.Ldloc, resolveSlot);
                _il.Emit(OpCodes.Ldfld, GlobalSlotOwnerField);
                _il.Emit(OpCodes.Ldloc, _ownerIdLocal);
                _il.Emit(OpCodes.Bne_Un, slow);
                _il.Emit(OpCodes.Ldloc, resolveSlot);
                _il.Emit(OpCodes.Stloc, cacheLocal);

                _il.MarkLabel(cacheHit);
                EmitGlobalSlotWrite(cacheLocal, _stackLocals[valueSlot]);
            }
            else
            {
                var slotLocal = _il.DeclareLocal(typeof(GlobalSlot));
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Ldfld, CachedGlobalSlotField);
                _il.Emit(OpCodes.Stloc, slotLocal);
                _il.Emit(OpCodes.Ldloc, slotLocal);
                _il.Emit(OpCodes.Brfalse, slow);
                _il.Emit(OpCodes.Ldloc, slotLocal);
                _il.Emit(OpCodes.Ldfld, GlobalSlotOwnerField);
                _il.Emit(OpCodes.Ldloc, _ownerIdLocal);
                _il.Emit(OpCodes.Bne_Un, slow);
                EmitGlobalSlotWrite(slotLocal, _stackLocals[valueSlot]);
            }

            // 本文件全局重新赋值后，原先的模块导入别名不再成立。
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldfld, ImportedGlobalAliasesField);
            _il.Emit(OpCodes.Callvirt, AliasesCountGetter);
            _il.Emit(OpCodes.Brfalse, done);
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Callvirt, InstructionOperandGetter);
            _il.Emit(OpCodes.Castclass, typeof(string));
            _il.Emit(OpCodes.Call, ClearImportedAlias);
            _il.Emit(OpCodes.Br, done);

            _il.MarkLabel(slow);
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_3);
            _il.Emit(OpCodes.Ldloc, _stackLocals[valueSlot]);
            _il.Emit(OpCodes.Call, HStoreGlobal);
            if (useCache && cacheLocal is not null)
            {
                EmitCacheResolvedGlobalSlotIfValid(index, cacheLocal);
            }

            _il.MarkLabel(done);
        }

        private void EmitGuardStore(GuardPattern guard, int depthBeforeGuard, CompiledFunction self)
        {
            int valueSlot = depthBeforeGuard - 1;
            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();

            bool hasFastCheck = TryEmitGuardFastTypeCheck(guard.TypeName, valueSlot, slow);
            if (hasFastCheck)
            {
                if (guard.IsLocal)
                {
                    EmitStoreLocalDirect(guard.LocalIndex, valueSlot, self);
                }
                else
                {
                    EmitStoreGlobalInline(guard.StoreIndex, valueSlot);
                }

                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(slow);
            if (guard.IsLocal)
            {
                _il.Emit(OpCodes.Ldarg_1);
                EmitLoadInstruction(guard.AssertIndex);
                _il.Emit(OpCodes.Ldc_I4, guard.LocalIndex);
                _il.Emit(OpCodes.Ldloc, _stackLocals[valueSlot]);
                _il.Emit(OpCodes.Ldarg_S, (byte)5);
                _il.Emit(OpCodes.Ldarg_2);
                _il.Emit(OpCodes.Call, HGuardedStoreLocal);
            }
            else
            {
                _il.Emit(OpCodes.Ldarg_1);
                EmitLoadInstruction(guard.StoreIndex);
                EmitLoadInstruction(guard.AssertIndex);
                _il.Emit(OpCodes.Ldarg_3);
                _il.Emit(OpCodes.Ldloc, _stackLocals[valueSlot]);
                _il.Emit(OpCodes.Ldarg_S, (byte)5);
                _il.Emit(OpCodes.Call, HGuardedStoreGlobal);
            }

            _il.MarkLabel(done);
        }

    }
}
