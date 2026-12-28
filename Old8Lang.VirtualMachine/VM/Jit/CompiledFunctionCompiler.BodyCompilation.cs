using System.Linq.Expressions;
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

            _globalSlotCacheLocals = new Dictionary<string, ParameterExpression>(StringComparer.Ordinal);
            _currentMayHaveClosureEnv = _vm.FunctionMayHaveClosureEnvironment(function);
            _approxCallMethodReceiverClass =
                ComputeApproxCallMethodReceiverClasses(function, instructions, depth, maxDepth);
            _inlineDynamicCallTargets =
                ComputeInlineDynamicCallTargets(instructions, depth);

            _selfParam = Expression.Parameter(typeof(CompiledFunction), "self");
            _vmParam = Expression.Parameter(typeof(VirtualMachine), "vm");
            _localsParam = Expression.Parameter(typeof(VmValue[]), "locals");
            _closureEnvParam = Expression.Parameter(typeof(ClosureEnvironment), "closureEnv");
            _constantPoolParam = Expression.Parameter(typeof(ConstantPool), "constantPool");
            _definingFileParam = Expression.Parameter(typeof(BytecodeFile), "definingFile");
            _resultParam = Expression.Parameter(typeof(VmValue).MakeByRefType(), "returnValue");

            _variables = [];
            _statements = [];
            _returnLabel = Expression.Label(typeof(bool), "ret");

            _stackLocals = new ParameterExpression[Math.Max(1, maxDepth)];
            for (int i = 0; i < _stackLocals.Length; i++)
            {
                _stackLocals[i] = DeclareLocal(typeof(VmValue), $"s{i}");
            }

            _tempLong = DeclareLocal(typeof(long), "tmpLong");
            _instructionsLocal = DeclareLocal(typeof(Instruction[]), "ins");
            Emit(Expression.Assign(_instructionsLocal, Expression.Field(_selfParam, CompiledInstructionsField)));

            _hasClosureEnvLocal = DeclareLocal(typeof(bool), "hasEnv");
            if (_currentMayHaveClosureEnv)
            {
                Emit(Expression.Assign(
                    _hasClosureEnvLocal,
                    Expression.AndAlso(
                        Expression.ReferenceNotEqual(_closureEnvParam, NullClosureEnv),
                        Expression.Not(Expression.Call(_closureEnvParam, ClosureEnvIsEmptyGetter)))));
            }

            _ownerIdLocal = DeclareLocal(GlobalsOwnerIdField.FieldType, "ownerId");
            Emit(Expression.Assign(_ownerIdLocal, Expression.Field(_vmParam, GlobalsOwnerIdField)));

            _globalsStateLocal = DeclareLocal(typeof(GlobalTableState), "globalsState");
            _isConcurrentLocal = DeclareLocal(typeof(bool), "isConcurrent");
            Emit(Expression.Assign(_globalsStateLocal, Expression.Field(_vmParam, GlobalsStateField)));
            Emit(BuildRefreshConcurrencyFlag());

            _tempVmField = null;
            _tempVmBField = null;
            _labels = new LabelTarget[count];
            for (int i = 0; i < count; i++)
            {
                _labels[i] = Expression.Label($"L{i}");
            }

            var skipIndices = new HashSet<int>();
            var loopEntry = _session?.LoopEntry ?? -1;
            if (loopEntry >= 0)
            {
                // 求值栈非空的位置没有对应的栈局部变量可用，不能作为入口。
                if (depth[loopEntry] != 0)
                {
                    throw new UnsupportedCompiledFunctionException();
                }

                Emit(Expression.Goto(_labels[loopEntry]));
            }

            for (int i = 0; i < count; i++)
            {
                if (depth[i] < 0 || skipIndices.Contains(i))
                {
                    continue;
                }

                Emit(Expression.Label(_labels[i]));
                var instruction = instructions[i];
                int d = depth[i];

                if (IsFusableArithmetic(instruction.OpCode) &&
                    i + 4 < count &&
                    incomingJumps[i + 1] == 0 &&
                    TryGetGuardPattern(instructions, incomingJumps, i + 1, out var fusedGuard, out _) &&
                    GuardMatchesArithmetic(instruction, instructions[i + 1], fusedGuard))
                {
                    Emit(BuildFusedArithmeticWriteBack(instructions, i, fusedGuard, d, target));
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

            if (skipIndices.Contains(loopEntry))
            {
                throw new UnsupportedCompiledFunctionException();
            }

            Emit(Expression.Assign(_resultParam, DefaultVmValue));
            Emit(Expression.Label(_returnLabel, FalseConst));

            target.StaticRefs = [];
            var body = Expression.Block(typeof(bool), _variables, _statements);
            var lambda = Expression.Lambda<CompiledFunctionBody>(
                body,
                $"$o8_compiled_{function.Name}_{count}",
                [
                    _selfParam,
                    _vmParam,
                    _localsParam,
                    _closureEnvParam,
                    _constantPoolParam,
                    _definingFileParam,
                    _resultParam
                ]);
            target.EmbedsOnlyMetadata =
                _session is { SharesTier1: true } && EmbeddedConstantChecker.EmbedsOnlyMetadata(lambda);
            return lambda.Compile();
        }
    }
}
