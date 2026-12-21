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
        private void EmitStoreLocalDirect(int localIndex, int valueSlot, CompiledFunction self)
        {
            if (self.HasUpValueLocals)
            {
                _il.Emit(OpCodes.Ldarg_2);
                _il.Emit(OpCodes.Ldc_I4, localIndex);
                _il.Emit(OpCodes.Ldloc, _stackLocals[valueSlot]);
                _il.Emit(OpCodes.Call, HStoreLocal);
            }
            else
            {
                _il.Emit(OpCodes.Ldarg_2);
                _il.Emit(OpCodes.Ldc_I4, localIndex);
                _il.Emit(OpCodes.Ldloc, _stackLocals[valueSlot]);
                _il.Emit(OpCodes.Stelem, typeof(VmValue));
            }
        }

        private bool TryEmitGuardFastTypeCheck(string typeName, int valueSlot, Label slow)
        {
            if (typeName.Equals("int", StringComparison.OrdinalIgnoreCase))
            {
                EmitLoadKindAddress(valueSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                _il.Emit(OpCodes.Bne_Un, slow);
                return true;
            }

            if (typeName.Equals("bool", StringComparison.OrdinalIgnoreCase))
            {
                EmitLoadKindAddress(valueSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Bool);
                _il.Emit(OpCodes.Bne_Un, slow);
                return true;
            }

            if (typeName.Equals("char", StringComparison.OrdinalIgnoreCase))
            {
                EmitLoadKindAddress(valueSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Char);
                _il.Emit(OpCodes.Bne_Un, slow);
                return true;
            }

            if (typeName.Equals("double", StringComparison.OrdinalIgnoreCase))
            {
                var accept = _il.DefineLabel();
                EmitLoadKindAddress(valueSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Double);
                _il.Emit(OpCodes.Beq, accept);
                EmitLoadKindAddress(valueSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                _il.Emit(OpCodes.Bne_Un, slow);
                _il.MarkLabel(accept);
                return true;
            }

            if (typeName.Equals("string", StringComparison.OrdinalIgnoreCase))
            {
                EmitLoadKindAddress(valueSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Object);
                _il.Emit(OpCodes.Bne_Un, slow);
                EmitLoadKindAddress(valueSlot);
                _il.Emit(OpCodes.Ldfld, ObjectRefField);
                _il.Emit(OpCodes.Isinst, typeof(string));
                _il.Emit(OpCodes.Brfalse, slow);
                return true;
            }

            if (typeName.Equals("any", StringComparison.OrdinalIgnoreCase) ||
                typeName.Equals("object", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        private void EmitComparisonValue(OpCode opCode, int destinationSlot, int aSlot, int bSlot)
        {
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldloc, _stackLocals[aSlot]);
            _il.Emit(OpCodes.Ldloc, _stackLocals[bSlot]);
            _il.Emit(OpCodes.Call, ComparisonMethodForOpcode(opCode));
            EmitRefreshConcurrencyFlag();
            if (opCode == OpCode.NotEqual)
            {
                _il.Emit(OpCodes.Ldc_I4_0);
                _il.Emit(OpCodes.Ceq);
            }

            _il.Emit(OpCodes.Call, FromBoolMethod);
            _il.Emit(OpCodes.Stloc, _stackLocals[destinationSlot]);
        }

        private static MethodInfo ComparisonMethodForOpcode(OpCode opCode) => opCode switch
        {
            OpCode.Equal or OpCode.NotEqual => VmEqualsVm,
            OpCode.Greater => VmGreater,
            OpCode.Less => VmLess,
            OpCode.GreaterEqual => VmGreaterEqual,
            OpCode.LessEqual => VmLessEqual,
            _ => throw new UnsupportedCompiledFunctionException()
        };

        private void EmitBothIntCheck(int aSlot, int bSlot, Label slow)
        {
            EmitLoadKindAddress(aSlot);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
            _il.Emit(OpCodes.Bne_Un, slow);
            EmitLoadKindAddress(bSlot);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
            _il.Emit(OpCodes.Bne_Un, slow);
        }

        private void EmitInlineIntArithmetic(MethodInfo fallback, int destinationSlot, int aSlot, int bSlot)
        {
            EmitInlineIntArithmeticLocal(
                _stackLocals[destinationSlot],
                _stackLocals[aSlot],
                _stackLocals[bSlot],
                fallback);
        }

        private void EmitInlineIntArithmeticLocal(
            LocalBuilder destination,
            LocalBuilder a,
            LocalBuilder b,
            MethodInfo fallback)
        {
            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();
            EmitBothIntCheckLocal(a, b, slow);
            _il.Emit(OpCodes.Ldloca, a);
            _il.Emit(OpCodes.Ldfld, RawBitsField);
            _il.Emit(OpCodes.Ldloca, b);
            _il.Emit(OpCodes.Ldfld, RawBitsField);
            if (fallback == VmAdd)
            {
                _il.Emit(OpCodes.Add);
            }
            else if (fallback == VmSub)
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
            _il.Emit(OpCodes.Ldloc, _tempLong);
            _il.Emit(OpCodes.Conv_I4);
            _il.Emit(OpCodes.Call, FromIntMethod);
            _il.Emit(OpCodes.Stloc, destination);
            _il.Emit(OpCodes.Br, done);

            _il.MarkLabel(slow);
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldloc, a);
            _il.Emit(OpCodes.Ldloc, b);
            _il.Emit(OpCodes.Call, fallback);
            EmitRefreshConcurrencyFlag();
            _il.Emit(OpCodes.Stloc, destination);
            _il.MarkLabel(done);
        }

        private void EmitBothIntCheckLocal(LocalBuilder a, LocalBuilder b, Label slow)
        {
            _il.Emit(OpCodes.Ldloca, a);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
            _il.Emit(OpCodes.Bne_Un, slow);
            _il.Emit(OpCodes.Ldloca, b);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
            _il.Emit(OpCodes.Bne_Un, slow);
        }

        private void EmitConditionalBranch(OpCode opCode, Label target, int aSlot, int bSlot)
        {
            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();
            EmitBothIntCheck(aSlot, bSlot, slow);
            EmitLoadAsInt(aSlot);
            EmitLoadAsInt(bSlot);
            switch (opCode)
            {
                case OpCode.BranchIfNotEqual:
                    _il.Emit(OpCodes.Bne_Un, target);
                    break;
                case OpCode.BranchIfEqual:
                    _il.Emit(OpCodes.Beq, target);
                    break;
                case OpCode.BranchIfGreaterEqual:
                    _il.Emit(OpCodes.Bge, target);
                    break;
                case OpCode.BranchIfGreater:
                    _il.Emit(OpCodes.Bgt, target);
                    break;
                case OpCode.BranchIfLessEqual:
                    _il.Emit(OpCodes.Ble, target);
                    break;
                case OpCode.BranchIfLess:
                    _il.Emit(OpCodes.Blt, target);
                    break;
            }

            _il.Emit(OpCodes.Br, done);

            _il.MarkLabel(slow);
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Ldloc, _stackLocals[aSlot]);
            _il.Emit(OpCodes.Ldloc, _stackLocals[bSlot]);
            MethodInfo method;
            bool invert;
            switch (opCode)
            {
                case OpCode.BranchIfNotEqual:
                    method = VmEqualsVm;
                    invert = true;
                    break;
                case OpCode.BranchIfEqual:
                    method = VmEqualsVm;
                    invert = false;
                    break;
                case OpCode.BranchIfGreaterEqual:
                    method = VmLess;
                    invert = true;
                    break;
                case OpCode.BranchIfGreater:
                    method = VmLessEqual;
                    invert = true;
                    break;
                case OpCode.BranchIfLessEqual:
                    method = VmGreater;
                    invert = true;
                    break;
                default:
                    method = VmGreaterEqual;
                    invert = true;
                    break;
            }

            _il.Emit(OpCodes.Call, method);
            EmitRefreshConcurrencyFlag();
            if (invert)
            {
                _il.Emit(OpCodes.Ldc_I4_0);
                _il.Emit(OpCodes.Ceq);
            }

            _il.Emit(OpCodes.Brtrue, target);
            _il.MarkLabel(done);
        }

        private string?[] ComputeApproxCallMethodReceiverClasses(
            FunctionMetadata function,
            Instruction[] instructions,
            int[] depths,
            int maxDepth)
        {
            var result = new string?[instructions.Length];
            var stack = new string?[Math.Max(1, maxDepth + 2)];
            var locals = new string?[Math.Max(0, function.LocalCount)];

            string? Peek(int slot) => slot >= 0 && slot < stack.Length ? stack[slot] : null;

            void Set(int slot, string? value)
            {
                if (slot >= 0 && slot < stack.Length) stack[slot] = value;
            }

            for (int i = 0; i < instructions.Length; i++)
            {
                int depth = depths[i];
                if (depth < 0) continue;
                var ins = instructions[i];
                switch (ins.OpCode)
                {
                    case OpCode.NewObject:
                        Set(depth, ins.Operand as string);
                        break;
                    case OpCode.LoadLocal:
                        Set(depth, ins.IntOperand >= 0 && ins.IntOperand < locals.Length
                            ? locals[ins.IntOperand]
                            : null);
                        break;
                    case OpCode.StoreLocal:
                        if (ins.IntOperand >= 0 && ins.IntOperand < locals.Length)
                        {
                            locals[ins.IntOperand] = depth > 0 ? Peek(depth - 1) : null;
                        }

                        break;
                    case OpCode.Dup:
                        if (depth > 0) Set(depth, Peek(depth - 1));
                        break;
                    case OpCode.AssertType:
                        break;
                    case OpCode.Pop:
                        break;
                    case OpCode.LoadConst:
                    case OpCode.LoadNull:
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    case OpCode.LoadGlobal:
                    case OpCode.LoadThis:
                    case OpCode.MakeFunction:
                    case OpCode.MakeClosure:
                    case OpCode.NewList:
                    case OpCode.LoadAnnotationCleared:
                    case OpCode.AddLocals:
                    case OpCode.SubLocals:
                    case OpCode.MulLocals:
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                        Set(depth, null);
                        break;
                    case OpCode.StoreGlobal:
                    case OpCode.MarkAnnotationActive:
                    case OpCode.ExecuteDefers:
                    case OpCode.Nop:
                    case OpCode.Jump:
                    case OpCode.JumpIfFalse:
                    case OpCode.JumpIfTrue:
                    case OpCode.JumpIfFalseStrict:
                        break;
                    case OpCode.GetField:
                        Set(depth - 1, null);
                        break;
                    case OpCode.SetField:
                        break;
                    case OpCode.Add:
                    case OpCode.Sub:
                    case OpCode.Mul:
                    case OpCode.Mod:
                    case OpCode.Equal:
                    case OpCode.NotEqual:
                    case OpCode.Greater:
                    case OpCode.Less:
                    case OpCode.GreaterEqual:
                    case OpCode.LessEqual:
                        Set(depth - 2, null);
                        break;
                    case OpCode.GetIndex:
                        Set(depth - 2, null);
                        break;
                    case OpCode.Call:
                    {
                        var operands = (object[])ins.Operand!;
                        int argCount = (int)operands[0];
                        Set(depth - argCount, null);
                        break;
                    }
                    case OpCode.CallDynamic:
                        Set(depth - ins.IntOperand - 1, null);
                        break;
                    case OpCode.CallMethod:
                    {
                        var operands = (object[])ins.Operand!;
                        int argCount = (int)operands[0];
                        int receiverSlot = depth - argCount;
                        result[i] = Peek(receiverSlot);
                        Set(receiverSlot, null);
                        break;
                    }
                    case OpCode.BranchIfNotEqual:
                    case OpCode.BranchIfEqual:
                    case OpCode.BranchIfGreaterEqual:
                    case OpCode.BranchIfGreater:
                    case OpCode.BranchIfLessEqual:
                    case OpCode.BranchIfLess:
                        break;
                }
            }

            return result;
        }

        private bool CanInlineFunction(FunctionMetadata function, bool skipReceiver, ClassMetadata? declaringClass = null)
        {
            if (function.IsAsync || function.IsGenerator || function.IsDecorated ||
                _vm.FunctionMayHaveClosureEnvironment(function))
            {
                return false;
            }

            if (function.ExceptionTable.Count > 0 ||
                function.ParamsParameterIndex >= 0 ||
                function.GenericTypeMapping is { Count: > 0 } ||
                function.LocalCount != function.Parameters.Count ||
                function.LocalCount < 0 || function.LocalCount > 16)
            {
                return false;
            }

            foreach (var defaultValue in function.DefaultValues)
            {
                if (defaultValue is not null) return false;
            }

            if (!function.TryGetPositionalFastCallTypeKinds(function.Parameters.Count, out var kinds))
            {
                return false;
            }

            for (int i = skipReceiver ? 1 : 0; i < kinds.Length; i++)
            {
                if (kinds[i] is FunctionMetadata.FastParameterTypeKind.Other
                    or FunctionMetadata.FastParameterTypeKind.String)
                {
                    return false;
                }
            }

            var instructions = function.GetInstructionArray();
            if (instructions.Length == 0 || instructions.Length > 48)
            {
                return false;
            }

            foreach (var ins in instructions)
            {
                switch (ins.OpCode)
                {
                    case OpCode.Nop:
                    case OpCode.ExecuteDefers:
                    case OpCode.LoadConst:
                    case OpCode.LoadNull:
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    case OpCode.LoadThis:
                    case OpCode.LoadGlobal:
                    case OpCode.Add:
                    case OpCode.Sub:
                    case OpCode.Mul:
                    case OpCode.Mod:
                    case OpCode.Pop:
                    case OpCode.Dup:
                    case OpCode.Return:
                    case OpCode.ReturnVoid:
                        break;
                    case OpCode.LoadLocal:
                    case OpCode.StoreLocal:
                        if (ins.IntOperand < 0 || ins.IntOperand >= function.LocalCount)
                            return false;
                        break;
                    case OpCode.AddLocals:
                    case OpCode.SubLocals:
                    case OpCode.MulLocals:
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                        int dst = (ins.IntOperand >> 16) & 0xFFFF;
                        if (dst >= function.LocalCount) return false;
                        if (ins.OpCode is OpCode.AddLocals or OpCode.SubLocals or OpCode.MulLocals &&
                            (ins.IntOperand & 0xFFFF) >= function.LocalCount)
                            return false;
                        break;
                    case OpCode.GetField:
                    case OpCode.SetField:
                        if (ins.Operand is not string fieldName || fieldName.Length == 0)
                            return false;
                        if (!IsInlineFieldAccessAllowed(fieldName, declaringClass))
                            return false;
                        break;
                    case OpCode.MakeClosure:
                        if (ins.Operand is not object[] makeOperands || makeOperands.Length < 5 ||
                            makeOperands[0] is not int funcIndex || funcIndex < 0 ||
                            funcIndex >= _vm._bytecodeFile.Functions.Count ||
                            makeOperands[1] is not int captureCount || captureCount != 1 ||
                            makeOperands[2] is not int captureKind || captureKind != 0 ||
                            makeOperands[3] is not int captureOperand ||
                            captureOperand < 0 || captureOperand >= function.LocalCount ||
                            makeOperands[4] is not string)
                        {
                            return false;
                        }
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

    }
}
