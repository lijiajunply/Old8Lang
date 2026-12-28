using System.Linq.Expressions;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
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
                fieldName.StartsWith(AST.PropertyRuntime.FieldPrefix, StringComparison.Ordinal) ||
                fieldName.StartsWith(AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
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
                    if (method.Name == AST.PropertyRuntime.GetterName(fieldName) ||
                        method.Name == AST.PropertyRuntime.SetterName(fieldName) ||
                        method.Name == AST.PropertyRuntime.InitSetterName(fieldName))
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

        private Expression BuildVoidResultToStackSlot(int slot) =>
            Expression.Assign(_stackLocals[slot], Expression.Call(HGetVoidValue));

        private Expression? BuildInlineParamValidation(
            FunctionMetadata function,
            ParameterExpression inlineLocal,
            int paramIndex,
            Instruction callInstruction,
            bool skipReceiver)
        {
            if (skipReceiver && paramIndex == 0)
            {
                return null;
            }

            var kind = function.GetFastParameterTypeKind(paramIndex);
            if (kind is FunctionMetadata.FastParameterTypeKind.None
                or FunctionMetadata.FastParameterTypeKind.Any
                or FunctionMetadata.FastParameterTypeKind.Object)
            {
                return null;
            }

            var kindExpr = Expression.Field(inlineLocal, KindField);
            Expression? isMismatch = kind switch
            {
                FunctionMetadata.FastParameterTypeKind.Int => Expression.NotEqual(kindExpr, IntKindConst),
                FunctionMetadata.FastParameterTypeKind.Bool => Expression.NotEqual(kindExpr, BoolKindConst),
                FunctionMetadata.FastParameterTypeKind.Char => Expression.NotEqual(kindExpr, CharKindConst),
                FunctionMetadata.FastParameterTypeKind.Double => Expression.AndAlso(
                    Expression.NotEqual(kindExpr, DoubleKindConst),
                    Expression.NotEqual(kindExpr, IntKindConst)),
                _ => null
            };

            if (isMismatch is null)
            {
                return null;
            }

            return Expression.IfThen(
                isMismatch,
                Expression.Call(
                    _vmParam,
                    HThrowParamMismatch,
                    Expression.Constant(callInstruction, typeof(Instruction)),
                    _definingFileParam,
                    Expression.Constant(function, typeof(FunctionMetadata)),
                    Expression.Constant(paramIndex),
                    inlineLocal));
        }

        private Expression? BuildInlineReturnValueCheck(
            FunctionMetadata function,
            ParameterExpression calleeInstructionsLocal,
            int instructionIndex,
            ParameterExpression value)
        {
            var returnType = function.ReturnType;
            if (string.IsNullOrEmpty(returnType) ||
                returnType.Equals("void", StringComparison.OrdinalIgnoreCase) ||
                returnType.Equals("any", StringComparison.OrdinalIgnoreCase) ||
                returnType.Equals("object", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            Expression validateCall = Expression.Assign(
                value,
                Expression.Call(
                    _vmParam,
                    HValidateReturn,
                    BuildInlineInstruction(calleeInstructionsLocal, instructionIndex),
                    _definingFileParam,
                    Expression.Constant(function, typeof(FunctionMetadata)),
                    value));

            if (returnType.Equals("int", StringComparison.OrdinalIgnoreCase))
            {
                return Expression.IfThen(
                    Expression.NotEqual(Expression.Field(value, KindField), IntKindConst),
                    validateCall);
            }

            return validateCall;
        }

        private Expression BuildInlineGlobalLoad(
            ParameterExpression calleeInstructionsLocal,
            int instructionIndex,
            string variableName,
            ParameterExpression destination)
        {
            var slow = Expression.Label("inlineLoadGlobalSlow");
            var done = Expression.Label("inlineLoadGlobalDone");
            var nullSlot = Expression.Constant(null, typeof(GlobalSlot));
            var stmts = new List<Expression>();
            bool useCache = _currentHasLoop && !string.IsNullOrEmpty(variableName);
            ParameterExpression? cacheLocal = null;

            if (useCache)
            {
                cacheLocal = GetGlobalSlotCacheLocal(variableName);
                var cacheHit = Expression.Label("inlineLoadGlobalHit");
                var resolveSlot = DeclareLocal(typeof(GlobalSlot));

                stmts.Add(Expression.IfThen(
                    Expression.ReferenceNotEqual(cacheLocal, nullSlot),
                    Expression.Goto(cacheHit)));
                stmts.Add(Expression.Assign(
                    resolveSlot,
                    Expression.Field(BuildInlineInstruction(calleeInstructionsLocal, instructionIndex), CachedGlobalSlotField)));
                stmts.Add(Expression.IfThen(
                    Expression.OrElse(
                        Expression.ReferenceEqual(resolveSlot, nullSlot),
                        Expression.NotEqual(Expression.Field(resolveSlot, GlobalSlotOwnerField), _ownerIdLocal)),
                    Expression.Goto(slow)));
                stmts.Add(Expression.Assign(cacheLocal, resolveSlot));
                stmts.Add(Expression.Label(cacheHit));
                stmts.Add(BuildGlobalSlotRead(cacheLocal, destination));
                stmts.Add(Expression.Goto(done));
            }
            else
            {
                var slotLocal = DeclareLocal(typeof(GlobalSlot));
                stmts.Add(Expression.Assign(
                    slotLocal,
                    Expression.Field(BuildInlineInstruction(calleeInstructionsLocal, instructionIndex), CachedGlobalSlotField)));
                stmts.Add(Expression.IfThen(
                    Expression.OrElse(
                        Expression.ReferenceEqual(slotLocal, nullSlot),
                        Expression.NotEqual(Expression.Field(slotLocal, GlobalSlotOwnerField), _ownerIdLocal)),
                    Expression.Goto(slow)));
                stmts.Add(BuildGlobalSlotRead(slotLocal, destination));
                stmts.Add(Expression.Goto(done));
            }

            stmts.Add(Expression.Label(slow));
            stmts.Add(Expression.Assign(
                destination,
                Expression.Call(
                    _vmParam,
                    HLoadGlobal,
                    BuildInlineInstruction(calleeInstructionsLocal, instructionIndex),
                    NullClosureEnv,
                    _definingFileParam)));
            if (cacheLocal is not null)
            {
                stmts.Add(BuildCacheResolvedGlobalSlotIfValid(
                    BuildInlineInstruction(calleeInstructionsLocal, instructionIndex),
                    cacheLocal));
            }

            stmts.Add(Expression.Label(done));
            return Expression.Block(stmts);
        }

        private static Expression BuildInlineInstruction(ParameterExpression calleeInstructionsLocal, int instructionIndex) =>
            Expression.ArrayIndex(calleeInstructionsLocal, Expression.Constant(instructionIndex));

        private bool BuildInlineFunctionCore(
            FunctionMetadata targetFunction,
            Instruction callInstruction,
            int[] sourceStackSlots,
            int resultSlot,
            bool skipReceiver,
            LabelTarget doneLabel,
            List<Expression> stmts)
        {
            var calleeInstructions = targetFunction.GetInstructionArray();
            int localCount = targetFunction.LocalCount;
            var inlineLocals = new ParameterExpression[localCount];
            for (int i = 0; i < localCount; i++)
            {
                inlineLocals[i] = DeclareLocal(typeof(VmValue));
            }

            var calleeInstructionsLocal = DeclareLocal(typeof(Instruction[]));
            stmts.Add(Expression.Assign(
                calleeInstructionsLocal,
                Expression.Constant(calleeInstructions, typeof(Instruction[]))));

            for (int i = 0; i < targetFunction.Parameters.Count; i++)
            {
                stmts.Add(Expression.Assign(inlineLocals[i], _stackLocals[sourceStackSlots[i]]));
                if (BuildInlineParamValidation(targetFunction, inlineLocals[i], i, callInstruction, skipReceiver) is { } check)
                {
                    stmts.Add(check);
                }
            }

            var evalSlots = new List<ParameterExpression>();
            int evalDepth = 0;
            ParameterExpression EvalSlot(int index)
            {
                while (evalSlots.Count <= index)
                {
                    evalSlots.Add(DeclareLocal(typeof(VmValue)));
                }

                return evalSlots[index];
            }

            ParameterExpression PushEval() => EvalSlot(evalDepth++);
            ParameterExpression PopEval() => EvalSlot(--evalDepth);
            ParameterExpression PeekEval() => EvalSlot(evalDepth - 1);
            var inlineConstTemp = DeclareLocal(typeof(VmValue));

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
                        stmts.Add(Expression.Assign(
                            dest,
                            Expression.Call(_constantPoolParam, ConstantPoolGetValue, Expression.Constant(ci.IntOperand))));
                        break;
                    }
                    case OpCode.LoadLocal:
                    {
                        var dest = PushEval();
                        stmts.Add(Expression.Assign(dest, inlineLocals[ci.IntOperand]));
                        break;
                    }
                    case OpCode.StoreLocal:
                    {
                        var value = PopEval();
                        stmts.Add(Expression.Assign(inlineLocals[ci.IntOperand], value));
                        break;
                    }
                    case OpCode.LoadThis:
                    {
                        var dest = PushEval();
                        stmts.Add(Expression.Assign(dest, inlineLocals[0]));
                        break;
                    }
                    case OpCode.LoadGlobal:
                    {
                        var dest = PushEval();
                        stmts.Add(BuildInlineGlobalLoad(calleeInstructionsLocal, ciIndex, ci.Operand as string ?? "", dest));
                        break;
                    }
                    case OpCode.LoadNull:
                    {
                        var dest = PushEval();
                        stmts.Add(Expression.Assign(dest, Expression.Call(FromObjectMethod, NullObject)));
                        break;
                    }
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    {
                        var dest = PushEval();
                        stmts.Add(Expression.Assign(
                            dest,
                            Expression.Call(FromBoolMethod, ci.OpCode == OpCode.LoadTrue ? TrueConst : FalseConst)));
                        break;
                    }
                    case OpCode.Pop:
                        if (evalDepth > 0) PopEval();
                        break;
                    case OpCode.Dup:
                    {
                        var source = PeekEval();
                        var dest = PushEval();
                        stmts.Add(Expression.Assign(dest, source));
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
                        stmts.Add(BuildInlineIntArithmeticLocal(dest, a, b, op, BuildInlineInstruction(calleeInstructionsLocal, ciIndex)));
                        break;
                    }
                    case OpCode.Mod:
                    {
                        var b = PopEval();
                        var a = PopEval();
                        var dest = PushEval();
                        var slow = Expression.Label("inlineModSlow");
                        var done = Expression.Label("inlineModDone");
                        var intA = Expression.Convert(Expression.Field(a, RawBitsField), typeof(int));
                        var intB = Expression.Convert(Expression.Field(b, RawBitsField), typeof(int));
                        stmts.Add(Expression.Block(
                            Expression.IfThen(
                                Expression.OrElse(
                                    Expression.NotEqual(Expression.Field(a, KindField), IntKindConst),
                                    Expression.NotEqual(Expression.Field(b, KindField), IntKindConst)),
                                Expression.Goto(slow)),
                            Expression.IfThen(
                                Expression.OrElse(
                                    Expression.Equal(intB, Expression.Constant(0)),
                                    Expression.AndAlso(
                                        Expression.Equal(intA, Expression.Constant(int.MinValue)),
                                        Expression.Equal(intB, Expression.Constant(-1)))),
                                Expression.Goto(slow)),
                            Expression.Assign(dest, Expression.Call(FromIntMethod, Expression.Modulo(intA, intB))),
                            Expression.Goto(done),
                            Expression.Label(slow),
                            Expression.Assign(dest, Expression.Call(
                                _vmParam,
                                HMod,
                                BuildInlineInstruction(calleeInstructionsLocal, ciIndex),
                                a,
                                b)),
                            BuildRefreshConcurrencyFlag(),
                            Expression.Label(done)));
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
                        stmts.Add(BuildInlineIntArithmeticLocal(dest, inlineLocals[dst], inlineLocals[src], op, BuildInlineInstruction(calleeInstructionsLocal, ciIndex)));
                        break;
                    }
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                    {
                        int dst = (ci.IntOperand >> 16) & 0xFFFF;
                        int constIndex = ci.IntOperand & 0xFFFF;
                        var constLocal = inlineConstTemp;
                        var rawConstant = _vm._bytecodeFile.ConstantPool.GetConstant(constIndex);
                        Expression constExpr = rawConstant is int intConstant
                            ? Expression.Call(FromIntMethod, Expression.Constant(intConstant))
                            : Expression.Call(_constantPoolParam, ConstantPoolGetValue, Expression.Constant(constIndex));

                        stmts.Add(Expression.Assign(constLocal, constExpr));
                        var dest = PushEval();
                        var op = ci.OpCode == OpCode.AddLocalConst ? VmAdd : VmSub;
                        stmts.Add(BuildInlineIntArithmeticLocal(dest, inlineLocals[dst], constLocal, op, BuildInlineInstruction(calleeInstructionsLocal, ciIndex)));
                        break;
                    }
                    case OpCode.GetField:
                    {
                        var receiver = PopEval();
                        var dest = PushEval();
                        stmts.Add(Expression.Assign(
                            dest,
                            Expression.Call(
                                _vmParam,
                                HGetField,
                                BuildInlineInstruction(calleeInstructionsLocal, ciIndex),
                                _definingFileParam,
                                receiver)));
                        stmts.Add(BuildRefreshConcurrencyFlag());
                        break;
                    }
                    case OpCode.SetField:
                    {
                        var value = PopEval();
                        var receiver = PopEval();
                        stmts.Add(Expression.Call(
                            _vmParam,
                            HSetField,
                            BuildInlineInstruction(calleeInstructionsLocal, ciIndex),
                            _definingFileParam,
                            receiver,
                            value));
                        stmts.Add(BuildRefreshConcurrencyFlag());
                        break;
                    }
                    case OpCode.Return:
                    {
                        var value = PopEval();
                        if (BuildInlineReturnValueCheck(targetFunction, calleeInstructionsLocal, ciIndex, value) is { } retCheck)
                        {
                            stmts.Add(retCheck);
                        }

                        stmts.Add(Expression.Assign(_stackLocals[resultSlot], value));
                        stmts.Add(Expression.Goto(doneLabel));
                        terminated = true;
                        break;
                    }
                    case OpCode.ReturnVoid:
                    {
                        stmts.Add(BuildVoidResultToStackSlot(resultSlot));
                        stmts.Add(Expression.Goto(doneLabel));
                        terminated = true;
                        break;
                    }
                    case OpCode.MakeClosure:
                    {
                        var makeOperands = (object[])ci.Operand!;
                        int captureOperand = (int)makeOperands[3];
                        var dest = PushEval();
                        stmts.Add(Expression.Assign(
                            dest,
                            Expression.Call(
                                _vmParam,
                                HMakeClosureInline,
                                inlineLocals[captureOperand],
                                BuildInlineInstruction(calleeInstructionsLocal, ciIndex),
                                _definingFileParam,
                                _constantPoolParam,
                                NullClosureEnv)));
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
