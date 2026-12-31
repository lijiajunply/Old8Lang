using System.Linq.Expressions;
using System.Reflection;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private sealed partial class CompiledFunctionCompiler
    {
        private Expression BuildStoreLocalDirect(int localIndex, int valueSlot, CompiledFunction self)
        {
            if (self.HasUpValueLocals)
            {
                return Expression.Call(
                    HStoreLocal,
                    _localsParam,
                    Expression.Constant(localIndex),
                    _stackLocals[valueSlot]);
            }

            return Expression.Assign(
                Expression.ArrayAccess(_localsParam, Expression.Constant(localIndex)),
                _stackLocals[valueSlot]);
        }

        private Expression? TryBuildGuardFastTypeCheck(string typeName, int valueSlot)
        {
            var value = _stackLocals[valueSlot];
            var kind = Expression.Field(value, KindField);

            if (typeName.Equals("int", StringComparison.OrdinalIgnoreCase))
            {
                return Expression.Equal(kind, IntKindConst);
            }

            if (typeName.Equals("bool", StringComparison.OrdinalIgnoreCase))
            {
                return Expression.Equal(kind, BoolKindConst);
            }

            if (typeName.Equals("char", StringComparison.OrdinalIgnoreCase))
            {
                return Expression.Equal(kind, CharKindConst);
            }

            if (typeName.Equals("double", StringComparison.OrdinalIgnoreCase))
            {
                return Expression.OrElse(
                    Expression.Equal(kind, DoubleKindConst),
                    Expression.Equal(kind, IntKindConst));
            }

            if (typeName.Equals("string", StringComparison.OrdinalIgnoreCase))
            {
                return Expression.AndAlso(
                    Expression.Equal(kind, ObjectKindConst),
                    Expression.TypeIs(Expression.Field(value, ObjectRefField), typeof(string)));
            }

            if (typeName.Equals("any", StringComparison.OrdinalIgnoreCase) ||
                typeName.Equals("object", StringComparison.OrdinalIgnoreCase))
            {
                return TrueConst;
            }

            return null;
        }

        private Expression BuildComparisonValue(OpCode opCode, int destinationSlot, int aSlot, int bSlot)
        {
            var cmpResult = DeclareLocal(typeof(bool));
            Expression cmpCall = Expression.Call(
                _vmParam,
                ComparisonMethodForOpcode(opCode),
                _stackLocals[aSlot],
                _stackLocals[bSlot]);

            Expression finalBool = opCode == OpCode.NotEqual
                ? Expression.Not(cmpResult)
                : cmpResult;

            return Expression.Block(
                Expression.Assign(cmpResult, cmpCall),
                BuildRefreshConcurrencyFlag(),
                Expression.Assign(_stackLocals[destinationSlot], Expression.Call(FromBoolMethod, finalBool)));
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

        private Expression BuildInlineIntArithmetic(MethodInfo fallback, int destinationSlot, int aSlot, int bSlot,
            Expression instructionExpr) =>
            BuildInlineIntArithmeticLocal(
                _stackLocals[destinationSlot],
                _stackLocals[aSlot],
                _stackLocals[bSlot],
                fallback,
                instructionExpr);

        private Expression BuildInlineIntArithmeticLocal(
            ParameterExpression destination,
            ParameterExpression a,
            ParameterExpression b,
            MethodInfo fallback,
            Expression instructionExpr)
        {
            var slow = Expression.Label("arithSlow");
            var done = Expression.Label("arithDone");

            Expression rawA = Expression.Field(a, RawBitsField);
            Expression rawB = Expression.Field(b, RawBitsField);
            Expression longOp = fallback == VmAdd
                ? Expression.Add(rawA, rawB)
                : fallback == VmSub
                    ? Expression.Subtract(rawA, rawB)
                    : Expression.Multiply(rawA, rawB);
            MethodInfo slowFallback = fallback == VmAdd ? HCompiledAdd
                : fallback == VmSub ? HCompiledSub : HCompiledMul;

            return Expression.Block(
                Expression.IfThen(
                    Expression.OrElse(
                        Expression.NotEqual(Expression.Field(a, KindField), IntKindConst),
                        Expression.NotEqual(Expression.Field(b, KindField), IntKindConst)),
                    Expression.Goto(slow)),
                Expression.Assign(_tempLong, longOp),
                Expression.IfThen(
                    Expression.OrElse(
                        Expression.GreaterThan(_tempLong, IntMaxLongConst),
                        Expression.LessThan(_tempLong, IntMinLongConst)),
                    Expression.Goto(slow)),
                Expression.Assign(destination, Expression.Call(FromIntMethod, Expression.Convert(_tempLong, typeof(int)))),
                Expression.Goto(done),
                Expression.Label(slow),
                Expression.Assign(destination, Expression.Call(_vmParam, slowFallback, instructionExpr, a, b)),
                BuildRefreshConcurrencyFlag(),
                Expression.Label(done));
        }

        private Expression BuildInlineIntMod(Expression instructionExpr, int destinationSlot, int aSlot, int bSlot)
        {
            var destination = _stackLocals[destinationSlot];
            var a = _stackLocals[aSlot];
            var b = _stackLocals[bSlot];
            var slow = Expression.Label("modSlow");
            var done = Expression.Label("modDone");
            var intA = Expression.Convert(Expression.Field(a, RawBitsField), typeof(int));
            var intB = Expression.Convert(Expression.Field(b, RawBitsField), typeof(int));
            return Expression.Block(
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
                Expression.Assign(destination, Expression.Call(FromIntMethod, Expression.Modulo(intA, intB))),
                Expression.Goto(done),
                Expression.Label(slow),
                Expression.Assign(destination, Expression.Call(_vmParam, HMod, instructionExpr, a, b)),
                BuildRefreshConcurrencyFlag(),
                Expression.Label(done));
        }

        private Expression BuildConditionalBranch(OpCode opCode, LabelTarget target, int aSlot, int bSlot)
        {
            var a = _stackLocals[aSlot];
            var b = _stackLocals[bSlot];

            Expression bothInt = Expression.AndAlso(
                Expression.Equal(Expression.Field(a, KindField), IntKindConst),
                Expression.Equal(Expression.Field(b, KindField), IntKindConst));

            Expression intA = Expression.Convert(Expression.Field(a, RawBitsField), typeof(int));
            Expression intB = Expression.Convert(Expression.Field(b, RawBitsField), typeof(int));
            Expression fastCond = opCode switch
            {
                OpCode.BranchIfNotEqual => Expression.NotEqual(intA, intB),
                OpCode.BranchIfEqual => Expression.Equal(intA, intB),
                OpCode.BranchIfGreaterEqual => Expression.GreaterThanOrEqual(intA, intB),
                OpCode.BranchIfGreater => Expression.GreaterThan(intA, intB),
                OpCode.BranchIfLessEqual => Expression.LessThanOrEqual(intA, intB),
                _ => Expression.LessThan(intA, intB)
            };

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

            var slowCmp = DeclareLocal(typeof(bool));
            Expression slowCond = invert ? Expression.Not(slowCmp) : slowCmp;
            Expression slowBranch = Expression.Block(
                Expression.Assign(slowCmp, Expression.Call(_vmParam, method, a, b)),
                BuildRefreshConcurrencyFlag(),
                Expression.IfThen(slowCond, Expression.Goto(target)));

            return Expression.IfThenElse(
                bothInt,
                Expression.IfThen(fastCond, Expression.Goto(target)),
                slowBranch);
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
            // 规约只在建帧时求值，内联会静默跳过 requires / ensures / invariant。
            if (function.IsAsync || function.IsGenerator || function.IsDecorated || function.IsNameRebound ||
                function.Contract is not null || function.OwnerContract is not null ||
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

            if (function.HasAnyDefaultValue()) return false;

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
            if (instructions.Length is 0 or > 48)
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
