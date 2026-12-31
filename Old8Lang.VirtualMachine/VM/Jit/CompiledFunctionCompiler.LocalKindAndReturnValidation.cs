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
        private FunctionMetadata? _currentFunction;
        private Instruction[] _currentInstructions = [];
        private bool _currentHasLoop;
        private bool _currentMayHaveClosureEnv;
        private Dictionary<string, ParameterExpression> _globalSlotCacheLocals = new(StringComparer.Ordinal);
        private FunctionMetadata?[] _inlineDynamicCallTargets = [];
        private Dictionary<string, FunctionMetadata>? _dynamicGlobalFunctionCandidates;

        private Expression BuildValidateReturnCall(int index, int valueSlot) =>
            Expression.Assign(
                _stackLocals[valueSlot],
                Expression.Call(
                    _vmParam,
                    HValidateReturn,
                    BuildLoadInstruction(index),
                    _definingFileParam,
                    Expression.Field(_selfParam, CompiledFunctionField),
                    _stackLocals[valueSlot]));

        private Expression BuildFusedArithmeticWriteBack(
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

            var slow = Expression.Label("fusedLocalSlow");
            var done = Expression.Label("fusedLocalDone");

            Expression loadB = isConst
                ? Expression.Call(_constantPoolParam, ConstantPoolGetValue, Expression.Constant(srcOrConst))
                : Expression.ArrayIndex(_localsParam, Expression.Constant(srcOrConst));

            Expression rawA = Expression.Field(TempVm, RawBitsField);
            Expression rawB = Expression.Field(TempVmB, RawBitsField);
            Expression longOp = opMethod == VmAdd
                ? Expression.Add(rawA, rawB)
                : opMethod == VmSub
                    ? Expression.Subtract(rawA, rawB)
                    : Expression.Multiply(rawA, rawB);

            return Expression.Block(
                Expression.Assign(TempVm, Expression.ArrayIndex(_localsParam, Expression.Constant(dst))),
                Expression.IfThen(
                    Expression.NotEqual(Expression.Field(TempVm, KindField), IntKindConst),
                    Expression.Goto(slow)),
                Expression.Assign(TempVmB, loadB),
                Expression.IfThen(
                    Expression.NotEqual(Expression.Field(TempVmB, KindField), IntKindConst),
                    Expression.Goto(slow)),
                Expression.Assign(_tempLong, longOp),
                Expression.IfThen(
                    Expression.OrElse(
                        Expression.GreaterThan(_tempLong, IntMaxLongConst),
                        Expression.LessThan(_tempLong, IntMinLongConst)),
                    Expression.Goto(slow)),
                Expression.Assign(
                    Expression.ArrayAccess(_localsParam, Expression.Constant(dst)),
                    Expression.Call(FromIntMethod, Expression.Convert(_tempLong, typeof(int)))),
                Expression.Goto(done),
                Expression.Label(slow),
                BuildGenericLocalArithmetic(arithmetic, depth),
                BuildGuardStore(guard, depth + 1, self),
                Expression.Label(done));
        }

        private Expression BuildGenericLocalArithmetic(Instruction instruction, int destinationDepth)
        {
            int dst = (instruction.IntOperand >> 16) & 0xFFFF;
            int srcOrConst = instruction.IntOperand & 0xFFFF;
            bool isConst = instruction.OpCode is OpCode.AddLocalConst or OpCode.SubLocalConst;
            MethodInfo opMethod = instruction.OpCode is OpCode.AddLocalConst or OpCode.AddLocals
                ? VmAdd
                : instruction.OpCode is OpCode.SubLocalConst or OpCode.SubLocals
                    ? VmSub
                    : VmMul;

            Expression left = Expression.Call(HLoadLocal, _localsParam, Expression.Constant(dst));
            Expression right = isConst
                ? Expression.Call(_constantPoolParam, ConstantPoolGetValue, Expression.Constant(srcOrConst))
                : Expression.Call(HLoadLocal, _localsParam, Expression.Constant(srcOrConst));

            // 整数快路径没有用户代码可开启并发，只有慢路径（重载或溢出）调用后需要刷新标志。
            return Expression.Block(
                Expression.Assign(TempVm, left),
                Expression.Assign(TempVmB, right),
                BuildInlineIntArithmeticLocal(
                    _stackLocals[destinationDepth],
                    TempVm,
                    TempVmB,
                    opMethod,
                    Expression.Constant(instruction, typeof(Instruction))));
        }

        private Expression BuildRefreshConcurrencyFlag() =>
            Expression.Assign(
                _isConcurrentLocal,
                Expression.Call(
                    VolatileReadBool,
                    Expression.Field(_globalsStateLocal, GlobalTableStateIsConcurrentField)));

        private Expression BuildGlobalSlotRead(ParameterExpression slotLocal, ParameterExpression destination) =>
            Expression.Assign(
                destination,
                Expression.Condition(
                    _isConcurrentLocal,
                    Expression.Call(slotLocal, GlobalSlotGetValue),
                    Expression.Field(slotLocal, GlobalSlotValueField)));

        private Expression BuildGlobalSlotWrite(ParameterExpression slotLocal, ParameterExpression valueLocal) =>
            Expression.IfThenElse(
                _isConcurrentLocal,
                Expression.Call(slotLocal, GlobalSlotSetValue, valueLocal),
                Expression.Assign(Expression.Field(slotLocal, GlobalSlotValueField), valueLocal));

        private ParameterExpression GetGlobalSlotCacheLocal(string name)
        {
            if (!_globalSlotCacheLocals.TryGetValue(name, out var local))
            {
                local = DeclareLocal(typeof(GlobalSlot), $"gs_{name}");
                _globalSlotCacheLocals[name] = local;
            }

            return local;
        }

        private Expression BuildCacheResolvedGlobalSlotIfValid(Expression instructionExpr, ParameterExpression cacheLocal)
        {
            var temp = DeclareLocal(typeof(GlobalSlot));
            return Expression.Block(
                Expression.Assign(temp, Expression.Field(instructionExpr, CachedGlobalSlotField)),
                Expression.IfThen(
                    Expression.AndAlso(
                        Expression.ReferenceNotEqual(temp, Expression.Constant(null, typeof(GlobalSlot))),
                        Expression.Equal(Expression.Field(temp, GlobalSlotOwnerField), _ownerIdLocal)),
                    Expression.Assign(cacheLocal, temp)));
        }

        private Expression BuildLoadGlobalInline(int index, int destinationSlot)
        {
            var slow = Expression.Label("loadGlobalSlow");
            var globalPath = Expression.Label("loadGlobalPath");
            var done = Expression.Label("loadGlobalDone");
            var stmts = new List<Expression>();
            var nullSlot = Expression.Constant(null, typeof(GlobalSlot));

            // 由 MakeClosure 目标结构分析判断函数是否可能拿到非空闭包环境（结果不依赖未序列化字段）。
            if (_currentMayHaveClosureEnv)
            {
                var hintLocal = DeclareLocal(typeof(int));
                var capturedValueLocal = DeclareLocal(typeof(VmValue));
                stmts.Add(Expression.IfThen(Expression.Not(_hasClosureEnvLocal), Expression.Goto(globalPath)));
                stmts.Add(Expression.Assign(hintLocal, Expression.Field(BuildLoadInstruction(index), InstructionCachedClosureSlotField)));
                stmts.Add(Expression.IfThen(Expression.LessThan(hintLocal, ZeroIntConst), Expression.Goto(slow)));
                stmts.Add(Expression.IfThen(
                    Expression.Not(Expression.Call(
                        _closureEnvParam,
                        ClosureTryGetLocalVmValueByHint,
                        hintLocal,
                        Expression.Convert(Expression.Call(BuildLoadInstruction(index), InstructionOperandGetter), typeof(string)),
                        capturedValueLocal)),
                    Expression.Goto(slow)));
                stmts.Add(Expression.Assign(_stackLocals[destinationSlot], capturedValueLocal));
                stmts.Add(Expression.Goto(done));
            }

            stmts.Add(Expression.Label(globalPath));
            bool useCache = _currentHasLoop;
            ParameterExpression? cacheLocal = null;
            if (useCache)
            {
                string name = (string)_currentInstructions[index].Operand!;
                cacheLocal = GetGlobalSlotCacheLocal(name);
                var cacheHit = Expression.Label("loadGlobalCacheHit");
                var resolveSlot = DeclareLocal(typeof(GlobalSlot));

                stmts.Add(Expression.IfThen(
                    Expression.ReferenceNotEqual(cacheLocal, nullSlot),
                    Expression.Goto(cacheHit)));
                stmts.Add(Expression.Assign(resolveSlot, Expression.Field(BuildLoadInstruction(index), CachedGlobalSlotField)));
                stmts.Add(Expression.IfThen(
                    Expression.OrElse(
                        Expression.ReferenceEqual(resolveSlot, nullSlot),
                        Expression.NotEqual(Expression.Field(resolveSlot, GlobalSlotOwnerField), _ownerIdLocal)),
                    Expression.Goto(slow)));
                stmts.Add(Expression.Assign(cacheLocal, resolveSlot));
                stmts.Add(Expression.Label(cacheHit));
                stmts.Add(BuildGlobalSlotRead(cacheLocal, _stackLocals[destinationSlot]));
                stmts.Add(Expression.Goto(done));
            }
            else
            {
                var slotLocal = DeclareLocal(typeof(GlobalSlot));
                stmts.Add(Expression.Assign(slotLocal, Expression.Field(BuildLoadInstruction(index), CachedGlobalSlotField)));
                stmts.Add(Expression.IfThen(
                    Expression.OrElse(
                        Expression.ReferenceEqual(slotLocal, nullSlot),
                        Expression.NotEqual(Expression.Field(slotLocal, GlobalSlotOwnerField), _ownerIdLocal)),
                    Expression.Goto(slow)));
                stmts.Add(BuildGlobalSlotRead(slotLocal, _stackLocals[destinationSlot]));
                stmts.Add(Expression.Goto(done));
            }

            stmts.Add(Expression.Label(slow));
            stmts.Add(Expression.Assign(
                _stackLocals[destinationSlot],
                Expression.Call(
                    _vmParam,
                    HLoadGlobal,
                    BuildLoadInstruction(index),
                    _closureEnvParam,
                    _definingFileParam)));
            if (useCache && cacheLocal is not null)
            {
                stmts.Add(BuildCacheResolvedGlobalSlotIfValid(BuildLoadInstruction(index), cacheLocal));
            }

            stmts.Add(Expression.Label(done));
            return Expression.Block(stmts);
        }

        private bool IsCurrentFunctionNested() =>
            _currentFunction is not null &&
            !string.Equals(_currentFunction.Name, "<main>", StringComparison.Ordinal);

        private Expression BuildGlobalStoreTracking(ParameterExpression slotLocal, int index)
        {
            var instruction = _currentInstructions[index];
            return Expression.Block(
                Expression.Assign(Expression.Field(slotLocal, GlobalSlotLastStoreLineField),
                    Expression.Constant(instruction.LineNumber ?? 0)),
                Expression.Assign(Expression.Field(slotLocal, GlobalSlotLastStoreColumnField),
                    Expression.Constant(instruction.ColumnNumber ?? 0)),
                Expression.Assign(Expression.Field(slotLocal, GlobalSlotLastStoreFromNestedField),
                    Expression.Constant(IsCurrentFunctionNested())));
        }

        private Expression BuildStoreGlobalInline(int index, int valueSlot)
        {
            var slow = Expression.Label("storeGlobalSlow");
            var done = Expression.Label("storeGlobalDone");
            var stmts = new List<Expression>();
            var nullSlot = Expression.Constant(null, typeof(GlobalSlot));

            // 只有可能拿到闭包环境的函数才需要运行期分支：捕获变量必须写回共享单元而不是全局槽。
            if (_currentMayHaveClosureEnv)
            {
                stmts.Add(Expression.IfThen(_hasClosureEnvLocal, Expression.Goto(slow)));
            }

            bool useCache = _currentHasLoop;
            ParameterExpression? cacheLocal = null;
            if (useCache)
            {
                string name = (string)_currentInstructions[index].Operand!;
                cacheLocal = GetGlobalSlotCacheLocal(name);
                var cacheHit = Expression.Label("storeGlobalCacheHit");
                var resolveSlot = DeclareLocal(typeof(GlobalSlot));

                stmts.Add(Expression.IfThen(
                    Expression.ReferenceNotEqual(cacheLocal, nullSlot),
                    Expression.Goto(cacheHit)));
                stmts.Add(Expression.Assign(resolveSlot, Expression.Field(BuildLoadInstruction(index), CachedGlobalSlotField)));
                stmts.Add(Expression.IfThen(
                    Expression.OrElse(
                        Expression.ReferenceEqual(resolveSlot, nullSlot),
                        Expression.NotEqual(Expression.Field(resolveSlot, GlobalSlotOwnerField), _ownerIdLocal)),
                    Expression.Goto(slow)));
                stmts.Add(Expression.Assign(cacheLocal, resolveSlot));
                stmts.Add(Expression.Label(cacheHit));
                stmts.Add(BuildGlobalSlotWrite(cacheLocal, _stackLocals[valueSlot]));
                stmts.Add(BuildGlobalStoreTracking(cacheLocal, index));
            }
            else
            {
                var slotLocal = DeclareLocal(typeof(GlobalSlot));
                stmts.Add(Expression.Assign(slotLocal, Expression.Field(BuildLoadInstruction(index), CachedGlobalSlotField)));
                stmts.Add(Expression.IfThen(
                    Expression.OrElse(
                        Expression.ReferenceEqual(slotLocal, nullSlot),
                        Expression.NotEqual(Expression.Field(slotLocal, GlobalSlotOwnerField), _ownerIdLocal)),
                    Expression.Goto(slow)));
                stmts.Add(BuildGlobalSlotWrite(slotLocal, _stackLocals[valueSlot]));
                stmts.Add(BuildGlobalStoreTracking(slotLocal, index));
            }

            // 本文件全局重新赋值后，原先的模块导入别名不再成立。
            stmts.Add(Expression.IfThen(
                Expression.NotEqual(
                    Expression.Call(Expression.Field(_vmParam, ImportedGlobalAliasesField), AliasesCountGetter),
                    ZeroIntConst),
                Expression.Call(
                    _vmParam,
                    ClearImportedAlias,
                    Expression.Convert(Expression.Call(BuildLoadInstruction(index), InstructionOperandGetter), typeof(string)))));
            stmts.Add(Expression.Goto(done));

            stmts.Add(Expression.Label(slow));
            stmts.Add(Expression.Call(
                _vmParam,
                HStoreGlobal,
                BuildLoadInstruction(index),
                _closureEnvParam,
                _stackLocals[valueSlot],
                Expression.Constant(IsCurrentFunctionNested())));
            if (useCache && cacheLocal is not null)
            {
                stmts.Add(BuildCacheResolvedGlobalSlotIfValid(BuildLoadInstruction(index), cacheLocal));
            }

            stmts.Add(Expression.Label(done));
            return Expression.Block(stmts);
        }

        private Expression BuildGuardStore(GuardPattern guard, int depthBeforeGuard, CompiledFunction self)
        {
            int valueSlot = depthBeforeGuard - 1;
            Expression? fastCheck = TryBuildGuardFastTypeCheck(guard.TypeName, valueSlot);

            Expression slowExpr = guard.IsLocal
                ? Expression.Call(
                    _vmParam,
                    HGuardedStoreLocal,
                    BuildLoadInstruction(guard.AssertIndex),
                    Expression.Constant(guard.LocalIndex),
                    _stackLocals[valueSlot],
                    _definingFileParam,
                    _localsParam)
                : Expression.Call(
                    _vmParam,
                    HGuardedStoreGlobal,
                    BuildLoadInstruction(guard.StoreIndex),
                    BuildLoadInstruction(guard.AssertIndex),
                    _closureEnvParam,
                    _stackLocals[valueSlot],
                    _definingFileParam,
                    Expression.Constant(IsCurrentFunctionNested()));

            if (fastCheck is null)
            {
                return slowExpr;
            }

            Expression fastStore = guard.IsLocal
                ? BuildStoreLocalDirect(guard.LocalIndex, valueSlot, self)
                : BuildStoreGlobalInline(guard.StoreIndex, valueSlot);

            if (ReferenceEquals(fastCheck, TrueConst))
            {
                return fastStore;
            }

            return Expression.IfThenElse(fastCheck, fastStore, slowExpr);
        }
    }
}
