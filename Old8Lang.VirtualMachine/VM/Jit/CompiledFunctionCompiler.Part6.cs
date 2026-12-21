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
        private bool IsInlineFieldAccessAllowed(string fieldName, ClassMetadata? ownerClass)
        {
            if (fieldName.Length == 0)
            {
                return false;
            }

            if (fieldName[0] is '\u0001' or '\u0002' or '\u0003' ||
                fieldName.StartsWith(Old8Lang.AST.PropertyRuntime.FieldPrefix, StringComparison.Ordinal) ||
                fieldName.StartsWith(Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            if (ownerClass is null)
            {
                // 无法确认字段访问权限与声明上下文，内联后 CallStack 不再包含原方法帧，
                // 可能绕过 private/protected 校验，保守回落到普通调用。
                return false;
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            var current = ownerClass;
            while (current is not null && visited.Add(current.Name))
            {
                foreach (var field in current.Fields)
                {
                    if (field.Name == fieldName)
                    {
                        return field.AccessModifier == AccessModifier.Public;
                    }
                }

                foreach (var method in current.Methods)
                {
                    if (method.Name == Old8Lang.AST.PropertyRuntime.GetterName(fieldName) ||
                        method.Name == Old8Lang.AST.PropertyRuntime.SetterName(fieldName) ||
                        method.Name == Old8Lang.AST.PropertyRuntime.InitSetterName(fieldName))
                    {
                        return false;
                    }
                }

                if (string.IsNullOrEmpty(current.BaseClassName))
                {
                    break;
                }

                current = _vm.FindClassMetadata(current.BaseClassName);
            }

            return false;
        }

        private bool TryResolveInlineMethod(
            string className,
            string methodName,
            int totalArgCount,
            out FunctionMetadata? function)
        {
            function = null;
            ClassMetadata? cls = null;
            foreach (var candidate in _vm._bytecodeFile.Classes)
            {
                if (candidate.Name == className)
                {
                    cls = candidate;
                    break;
                }
            }

            if (cls is null || !string.IsNullOrEmpty(cls.BaseClassName) ||
                cls.IsAbstract || cls.IsInterface || cls.IsMixin || cls.Mixins.Count > 0)
            {
                return false;
            }

            MethodMetadata? found = null;
            foreach (var method in cls.Methods)
            {
                if (method.Name != methodName ||
                    !AcceptsArity(method.Function, totalArgCount - 1, 1))
                {
                    continue;
                }

                if (found is not null)
                {
                    return false;
                }

                found = method;
            }

            if (found is null || found.AccessModifier != AccessModifier.Public ||
                found.IsStatic || found.IsAbstract ||
                !CanInlineFunction(found.Function, skipReceiver: true, declaringClass: cls))
            {
                return false;
            }

            function = found.Function;
            return true;
        }

        private int AddStaticRef(object value)
        {
            int index = _staticRefs.Count;
            _staticRefs.Add(value);
            return index;
        }

        private void EmitLoadStaticRef(object value, Type type)
        {
            int index = AddStaticRef(value);
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldfld, CompiledStaticRefsField);
            _il.Emit(OpCodes.Ldc_I4, index);
            _il.Emit(OpCodes.Ldelem_Ref);
            if (type != typeof(object))
            {
                _il.Emit(OpCodes.Castclass, type);
            }
        }

        private void EmitVoidResultToStackSlot(int slot)
        {
            _il.Emit(OpCodes.Call, HGetVoidValue);
            _il.Emit(OpCodes.Stloc, _stackLocals[slot]);
        }

        private void EmitInlineParamValidation(
            FunctionMetadata function,
            LocalBuilder inlineLocal,
            int paramIndex,
            Instruction callInstruction,
            bool skipReceiver)
        {
            if (skipReceiver && paramIndex == 0)
            {
                return;
            }

            var kind = function.GetFastParameterTypeKind(paramIndex);
            if (kind is FunctionMetadata.FastParameterTypeKind.None
                or FunctionMetadata.FastParameterTypeKind.Any
                or FunctionMetadata.FastParameterTypeKind.Object)
            {
                return;
            }

            Label ok = _il.DefineLabel();
            switch (kind)
            {
                case FunctionMetadata.FastParameterTypeKind.Int:
                    _il.Emit(OpCodes.Ldloca, inlineLocal);
                    _il.Emit(OpCodes.Ldfld, KindField);
                    _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                    _il.Emit(OpCodes.Beq, ok);
                    break;
                case FunctionMetadata.FastParameterTypeKind.Bool:
                    _il.Emit(OpCodes.Ldloca, inlineLocal);
                    _il.Emit(OpCodes.Ldfld, KindField);
                    _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Bool);
                    _il.Emit(OpCodes.Beq, ok);
                    break;
                case FunctionMetadata.FastParameterTypeKind.Char:
                    _il.Emit(OpCodes.Ldloca, inlineLocal);
                    _il.Emit(OpCodes.Ldfld, KindField);
                    _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Char);
                    _il.Emit(OpCodes.Beq, ok);
                    break;
                case FunctionMetadata.FastParameterTypeKind.Double:
                    _il.Emit(OpCodes.Ldloca, inlineLocal);
                    _il.Emit(OpCodes.Ldfld, KindField);
                    _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Double);
                    _il.Emit(OpCodes.Beq, ok);
                    _il.Emit(OpCodes.Ldloca, inlineLocal);
                    _il.Emit(OpCodes.Ldfld, KindField);
                    _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                    _il.Emit(OpCodes.Beq, ok);
                    break;
                default:
                    return;
            }

            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadStaticRef(callInstruction, typeof(Instruction));
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            EmitLoadStaticRef(function, typeof(FunctionMetadata));
            _il.Emit(OpCodes.Ldc_I4, paramIndex);
            _il.Emit(OpCodes.Ldloc, inlineLocal);
            _il.Emit(OpCodes.Call, HThrowParamMismatch);
            _il.MarkLabel(ok);
        }

        private void EmitInlineReturnValueCheck(
            FunctionMetadata function,
            LocalBuilder calleeInstructionsLocal,
            int instructionIndex,
            LocalBuilder value)
        {
            var returnType = function.ReturnType;
            if (string.IsNullOrEmpty(returnType) ||
                returnType.Equals("void", StringComparison.OrdinalIgnoreCase) ||
                returnType.Equals("any", StringComparison.OrdinalIgnoreCase) ||
                returnType.Equals("object", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (returnType.Equals("int", StringComparison.OrdinalIgnoreCase))
            {
                Label ok = _il.DefineLabel();
                _il.Emit(OpCodes.Ldloca, value);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                _il.Emit(OpCodes.Beq, ok);
                _il.Emit(OpCodes.Ldarg_1);
                EmitInlineInstruction(calleeInstructionsLocal, instructionIndex);
                _il.Emit(OpCodes.Ldarg_S, (byte)5);
                EmitLoadStaticRef(function, typeof(FunctionMetadata));
                _il.Emit(OpCodes.Ldloc, value);
                _il.Emit(OpCodes.Call, HValidateReturn);
                _il.MarkLabel(ok);
                return;
            }

            _il.Emit(OpCodes.Ldarg_1);
            EmitInlineInstruction(calleeInstructionsLocal, instructionIndex);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            EmitLoadStaticRef(function, typeof(FunctionMetadata));
            _il.Emit(OpCodes.Ldloc, value);
            _il.Emit(OpCodes.Call, HValidateReturn);
        }

        private void EmitCacheResolvedInlineGlobalSlotIfValid(
            LocalBuilder calleeInstructionsLocal,
            int instructionIndex,
            LocalBuilder cacheLocal)
        {
            var skip = _il.DefineLabel();
            var temp = _il.DeclareLocal(typeof(GlobalSlot));
            EmitInlineInstruction(calleeInstructionsLocal, instructionIndex);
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

        private void EmitInlineGlobalLoad(
            LocalBuilder calleeInstructionsLocal,
            int instructionIndex,
            string variableName,
            LocalBuilder destination)
        {
            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();
            bool useCache = _currentHasLoop && !string.IsNullOrEmpty(variableName);
            LocalBuilder? cacheLocal = null;
            if (useCache)
            {
                cacheLocal = GetGlobalSlotCacheLocal(variableName);
                var cacheHit = _il.DefineLabel();
                _il.Emit(OpCodes.Ldloc, cacheLocal);
                _il.Emit(OpCodes.Brtrue, cacheHit);

                var resolveSlot = _il.DeclareLocal(typeof(GlobalSlot));
                EmitInlineInstruction(calleeInstructionsLocal, instructionIndex);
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
                EmitGlobalSlotRead(cacheLocal, destination);
                _il.Emit(OpCodes.Br, done);
            }
            else
            {
                var slotLocal = _il.DeclareLocal(typeof(GlobalSlot));
                EmitInlineInstruction(calleeInstructionsLocal, instructionIndex);
                _il.Emit(OpCodes.Ldfld, CachedGlobalSlotField);
                _il.Emit(OpCodes.Stloc, slotLocal);
                _il.Emit(OpCodes.Ldloc, slotLocal);
                _il.Emit(OpCodes.Brfalse, slow);
                _il.Emit(OpCodes.Ldloc, slotLocal);
                _il.Emit(OpCodes.Ldfld, GlobalSlotOwnerField);
                _il.Emit(OpCodes.Ldloc, _ownerIdLocal);
                _il.Emit(OpCodes.Bne_Un, slow);
                EmitGlobalSlotRead(slotLocal, destination);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(slow);
            _il.Emit(OpCodes.Ldarg_1);
            EmitInlineInstruction(calleeInstructionsLocal, instructionIndex);
            _il.Emit(OpCodes.Ldnull);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Call, HLoadGlobal);
            _il.Emit(OpCodes.Stloc, destination);
            if (cacheLocal is not null)
            {
                EmitCacheResolvedInlineGlobalSlotIfValid(calleeInstructionsLocal, instructionIndex, cacheLocal);
            }

            _il.MarkLabel(done);
        }

        private void EmitInlineInstruction(LocalBuilder calleeInstructionsLocal, int instructionIndex)
        {
            _il.Emit(OpCodes.Ldloc, calleeInstructionsLocal);
            _il.Emit(OpCodes.Ldc_I4, instructionIndex);
            _il.Emit(OpCodes.Ldelem_Ref);
        }

        private bool EmitInlineFunctionCore(
            FunctionMetadata targetFunction,
            Instruction callInstruction,
            int[] sourceStackSlots,
            int resultSlot,
            bool skipReceiver,
            Label doneLabel)
        {
            var calleeInstructions = targetFunction.GetInstructionArray();
            int localCount = targetFunction.LocalCount;
            var inlineLocals = new LocalBuilder[localCount];
            for (int i = 0; i < localCount; i++)
            {
                inlineLocals[i] = _il.DeclareLocal(typeof(VmValue));
            }

            var calleeInstructionsLocal = _il.DeclareLocal(typeof(Instruction[]));
            EmitLoadStaticRef(calleeInstructions, typeof(Instruction[]));
            _il.Emit(OpCodes.Stloc, calleeInstructionsLocal);

            for (int i = 0; i < targetFunction.Parameters.Count; i++)
            {
                _il.Emit(OpCodes.Ldloc, _stackLocals[sourceStackSlots[i]]);
                _il.Emit(OpCodes.Stloc, inlineLocals[i]);
                EmitInlineParamValidation(targetFunction, inlineLocals[i], i, callInstruction, skipReceiver);
            }

            var evalSlots = new List<LocalBuilder>();
            int evalDepth = 0;
            LocalBuilder EvalSlot(int index)
            {
                while (evalSlots.Count <= index)
                {
                    evalSlots.Add(_il.DeclareLocal(typeof(VmValue)));
                }

                return evalSlots[index];
            }
            LocalBuilder PushEval() => EvalSlot(evalDepth++);
            LocalBuilder PopEval() => EvalSlot(--evalDepth);
            LocalBuilder PeekEval() => EvalSlot(evalDepth - 1);
            var inlineConstTemp = _il.DeclareLocal(typeof(VmValue));

            bool terminated = false;
            for (int ciIndex = 0; ciIndex < calleeInstructions.Length; ciIndex++)
            {
                var ci = calleeInstructions[ciIndex];
                switch (ci.OpCode)
                {
                    case OpCode.Nop:
                    case OpCode.ExecuteDefers:
                        break;
                    case OpCode.LoadConst:
                    {
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldarg_S, (byte)4);
                        _il.Emit(OpCodes.Ldc_I4, ci.IntOperand);
                        _il.Emit(OpCodes.Callvirt, ConstantPoolGetValue);
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.LoadLocal:
                    {
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldloc, inlineLocals[ci.IntOperand]);
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.StoreLocal:
                    {
                        var value = PopEval();
                        _il.Emit(OpCodes.Ldloc, value);
                        _il.Emit(OpCodes.Stloc, inlineLocals[ci.IntOperand]);
                        break;
                    }
                    case OpCode.LoadThis:
                    {
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldloc, inlineLocals[0]);
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.LoadGlobal:
                    {
                        var dest = PushEval();
                        EmitInlineGlobalLoad(calleeInstructionsLocal, ciIndex, ci.Operand as string ?? "", dest);
                        break;
                    }
                    case OpCode.LoadNull:
                    {
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldnull);
                        _il.Emit(OpCodes.Call, FromObjectMethod);
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    {
                        var dest = PushEval();
                        _il.Emit(ci.OpCode == OpCode.LoadTrue ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                        _il.Emit(OpCodes.Call, FromBoolMethod);
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.Pop:
                        if (evalDepth > 0) PopEval();
                        break;
                    case OpCode.Dup:
                    {
                        var source = PeekEval();
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldloc, source);
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.Add:
                    case OpCode.Sub:
                    case OpCode.Mul:
                    {
                        var b = PopEval();
                        var a = PopEval();
                        var dest = PushEval();
                        var op = ci.OpCode == OpCode.Add ? VmAdd : ci.OpCode == OpCode.Sub ? VmSub : VmMul;
                        EmitInlineIntArithmeticLocal(dest, a, b, op);
                        break;
                    }
                    case OpCode.Mod:
                    {
                        var b = PopEval();
                        var a = PopEval();
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldarg_1);
                        EmitInlineInstruction(calleeInstructionsLocal, ciIndex);
                        _il.Emit(OpCodes.Ldloc, a);
                        _il.Emit(OpCodes.Ldloc, b);
                        _il.Emit(OpCodes.Call, HMod);
                        EmitRefreshConcurrencyFlag();
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.AddLocals:
                    case OpCode.SubLocals:
                    case OpCode.MulLocals:
                    {
                        int dst = (ci.IntOperand >> 16) & 0xFFFF;
                        int src = ci.IntOperand & 0xFFFF;
                        var dest = PushEval();
                        var op = ci.OpCode == OpCode.AddLocals ? VmAdd
                            : ci.OpCode == OpCode.SubLocals ? VmSub : VmMul;
                        EmitInlineIntArithmeticLocal(dest, inlineLocals[dst], inlineLocals[src], op);
                        break;
                    }
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                    {
                        int dst = (ci.IntOperand >> 16) & 0xFFFF;
                        int constIndex = ci.IntOperand & 0xFFFF;
                        var constLocal = inlineConstTemp;
                        var rawConstant = _vm._bytecodeFile.ConstantPool.GetConstant(constIndex);
                        if (rawConstant is int intConstant)
                        {
                            _il.Emit(OpCodes.Ldc_I4, intConstant);
                            _il.Emit(OpCodes.Call, FromIntMethod);
                        }
                        else
                        {
                            _il.Emit(OpCodes.Ldarg_S, (byte)4);
                            _il.Emit(OpCodes.Ldc_I4, constIndex);
                            _il.Emit(OpCodes.Callvirt, ConstantPoolGetValue);
                        }

                        _il.Emit(OpCodes.Stloc, constLocal);
                        var dest = PushEval();
                        var op = ci.OpCode == OpCode.AddLocalConst ? VmAdd : VmSub;
                        EmitInlineIntArithmeticLocal(dest, inlineLocals[dst], constLocal, op);
                        break;
                    }
                    case OpCode.GetField:
                    {
                        var receiver = PopEval();
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldarg_1);
                        EmitInlineInstruction(calleeInstructionsLocal, ciIndex);
                        _il.Emit(OpCodes.Ldarg_S, (byte)5);
                        _il.Emit(OpCodes.Ldloc, receiver);
                        _il.Emit(OpCodes.Call, HGetField);
                        EmitRefreshConcurrencyFlag();
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    case OpCode.SetField:
                    {
                        var value = PopEval();
                        var receiver = PopEval();
                        _il.Emit(OpCodes.Ldarg_1);
                        EmitInlineInstruction(calleeInstructionsLocal, ciIndex);
                        _il.Emit(OpCodes.Ldarg_S, (byte)5);
                        _il.Emit(OpCodes.Ldloc, receiver);
                        _il.Emit(OpCodes.Ldloc, value);
                        _il.Emit(OpCodes.Call, HSetField);
                        EmitRefreshConcurrencyFlag();
                        break;
                    }
                    case OpCode.Return:
                    {
                        var value = PopEval();
                        EmitInlineReturnValueCheck(targetFunction, calleeInstructionsLocal, ciIndex, value);
                        _il.Emit(OpCodes.Ldloc, value);
                        _il.Emit(OpCodes.Stloc, _stackLocals[resultSlot]);
                        _il.Emit(OpCodes.Br, doneLabel);
                        terminated = true;
                        break;
                    }
                    case OpCode.ReturnVoid:
                    {
                        EmitVoidResultToStackSlot(resultSlot);
                        _il.Emit(OpCodes.Br, doneLabel);
                        terminated = true;
                        break;
                    }
                    case OpCode.MakeClosure:
                    {
                        var makeOperands = (object[])ci.Operand!;
                        int captureOperand = (int)makeOperands[3];
                        var dest = PushEval();
                        _il.Emit(OpCodes.Ldarg_1);
                        _il.Emit(OpCodes.Ldloca, inlineLocals[captureOperand]);
                        EmitInlineInstruction(calleeInstructionsLocal, ciIndex);
                        _il.Emit(OpCodes.Ldarg_S, (byte)5);
                        _il.Emit(OpCodes.Ldarg_S, (byte)4);
                        _il.Emit(OpCodes.Ldnull);
                        _il.Emit(OpCodes.Call, HMakeClosureInline);
                        _il.Emit(OpCodes.Stloc, dest);
                        break;
                    }
                    default:
                        throw new UnsupportedCompiledFunctionException();
                }

                if (terminated)
                {
                    break;
                }
            }

            return terminated;
        }

    }
}
