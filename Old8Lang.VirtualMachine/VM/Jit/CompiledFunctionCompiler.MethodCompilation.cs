using System.Linq.Expressions;
using System.Reflection;
using OpCode = Old8Lang.Bytecode.Core.OpCode;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from CompiledFunctionCompiler.</summary>
public partial class VirtualMachine
{
    private sealed partial class CompiledFunctionCompiler
    {
        private readonly VirtualMachine _vm;
        private readonly FunctionMetadata _rootFunction;

        // 非空表示自适应构建：不读写共享缓存，直接调用目标按各自的分层状态分派。
        private readonly CompilationSession? _session;
        private readonly Dictionary<FunctionMetadata, CompiledFunction> _compiled = new();
        private readonly List<CompiledFunction> _directTargets = [];

        private static readonly ConstantExpression TrueConst = Expression.Constant(true);
        private static readonly ConstantExpression FalseConst = Expression.Constant(false);
        private static readonly DefaultExpression DefaultVmValue = Expression.Default(typeof(VmValue));
        private static readonly ConstantExpression NullClosureEnv = Expression.Constant(null, typeof(ClosureEnvironment));
        private static readonly ConstantExpression NullObject = Expression.Constant(null, typeof(object));
        private static readonly ConstantExpression ZeroIntConst = Expression.Constant(0);
        private static readonly ConstantExpression IntKindConst = Expression.Constant(VmValueKind.Int);
        private static readonly ConstantExpression BoolKindConst = Expression.Constant(VmValueKind.Bool);
        private static readonly ConstantExpression CharKindConst = Expression.Constant(VmValueKind.Char);
        private static readonly ConstantExpression DoubleKindConst = Expression.Constant(VmValueKind.Double);
        private static readonly ConstantExpression ObjectKindConst = Expression.Constant(VmValueKind.Object);
        private static readonly ConstantExpression IntMaxLongConst = Expression.Constant((long)int.MaxValue);
        private static readonly ConstantExpression IntMinLongConst = Expression.Constant((long)int.MinValue);

        private static readonly FieldInfo KindField =
            typeof(VmValue).GetField(nameof(VmValue.Kind))!;

        private static readonly FieldInfo ObjectRefField =
            typeof(VmValue).GetField("ObjectRef",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly FieldInfo CompiledInstructionsField =
            typeof(CompiledFunction).GetField(nameof(CompiledFunction.Instructions))!;

        private static readonly FieldInfo CompiledFunctionField =
            typeof(CompiledFunction).GetField(nameof(CompiledFunction.Function))!;

        private static readonly FieldInfo CachedGlobalSlotField =
            typeof(Instruction).GetField("CachedGlobalSlot",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly FieldInfo GlobalsOwnerIdField =
            typeof(VirtualMachine).GetField("_globalsOwnerId",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

        private static readonly FieldInfo GlobalsStateField =
            typeof(VirtualMachine).GetField("_globalsState",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

        private static readonly FieldInfo ImportedGlobalAliasesField =
            typeof(VirtualMachine).GetField("_importedGlobalAliases",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

        private static readonly FieldInfo GlobalSlotOwnerField =
            typeof(GlobalSlot).GetField("<Owner>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

        private static readonly MethodInfo GlobalSlotGetValue =
            typeof(GlobalSlot).GetMethod("GetValue",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly FieldInfo GlobalSlotValueField =
            typeof(GlobalSlot).GetField("_value",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

        private static readonly FieldInfo GlobalTableStateIsConcurrentField =
            typeof(GlobalTableState).GetField("IsConcurrent",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly MethodInfo VolatileReadBool =
            typeof(Volatile).GetMethod(nameof(Volatile.Read), [typeof(bool).MakeByRefType()])!;

        private static readonly MethodInfo GlobalSlotSetValue =
            typeof(GlobalSlot).GetMethod("SetValue",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly MethodInfo AliasesCountGetter =
            ImportedGlobalAliasesField.FieldType.GetProperty("Count")!.GetGetMethod()!;

        private static readonly MethodInfo ClearImportedAlias =
            VmMethod("ClearImportedGlobalAlias", typeof(string));

        private static readonly MethodInfo ClosureEnvIsEmptyGetter =
            typeof(ClosureEnvironment).GetProperty(nameof(ClosureEnvironment.IsEmpty))!.GetGetMethod()!;

        private static readonly MethodInfo InstructionOperandGetter =
            typeof(Instruction).GetProperty(nameof(Instruction.Operand))!.GetGetMethod()!;

        private static readonly FieldInfo InstructionCachedClosureSlotField =
            typeof(Instruction).GetField("CachedClosureSlotIndex",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly MethodInfo ClosureTryGetLocalVmValueByHint =
            typeof(ClosureEnvironment).GetMethod(
                nameof(ClosureEnvironment.TryGetLocalVmValueByHint),
                BindingFlags.Instance | BindingFlags.Public,
                null,
                [typeof(int), typeof(string), typeof(VmValue).MakeByRefType()],
                null)!;

        private static readonly FieldInfo RawBitsField =
            typeof(VmValue).GetField(nameof(VmValue.RawBits),
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly MethodInfo FromIntMethod =
            typeof(VmValue).GetMethod(nameof(VmValue.FromInt))!;

        private static readonly MethodInfo FromBoolMethod =
            typeof(VmValue).GetMethod(nameof(VmValue.FromBool))!;

        private static readonly MethodInfo FromObjectMethod =
            typeof(VmValue).GetMethod(nameof(VmValue.FromObject))!;

        private static readonly MethodInfo FromReferenceMethod =
            typeof(VmValue).GetMethod(nameof(VmValue.FromReference))!;

        private static readonly MethodInfo ConstantPoolGetValue =
            typeof(ConstantPool).GetMethod(nameof(ConstantPool.GetConstantValue),
                BindingFlags.Instance | BindingFlags.Public)!;

        private static readonly ConstructorInfo ListCtor =
            typeof(List<object?>).GetConstructor([typeof(int)])!;

        private static readonly MethodInfo VmAdd =
            VmMethod("Add", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmSub =
            VmMethod("Sub", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmMul =
            VmMethod("Mul", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo HCompiledAdd =
            VmMethod(nameof(CompiledAdd), typeof(Instruction), typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo HCompiledSub =
            VmMethod(nameof(CompiledSub), typeof(Instruction), typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo HCompiledMul =
            VmMethod(nameof(CompiledMul), typeof(Instruction), typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmEqualsVm =
            VmMethod("Equals", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmLess =
            VmMethod("Less", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmGreater =
            VmMethod("Greater", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmLessEqual =
            VmMethod("LessEqual", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmGreaterEqual =
            VmMethod("GreaterEqual", typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo VmToBool =
            typeof(VirtualMachine).GetMethod("ToBool",
                BindingFlags.Static | BindingFlags.NonPublic, null,
                [typeof(VmValue)], null)!;

        private static readonly MethodInfo HLoadLocal =
            VmStatic(nameof(CompiledLoadLocal), typeof(VmValue[]), typeof(int));

        private static readonly MethodInfo HStoreLocal =
            VmStatic(nameof(CompiledStoreLocal), typeof(VmValue[]), typeof(int), typeof(VmValue));

        private static readonly MethodInfo HLoadGlobal =
            VmMethod(nameof(CompiledLoadGlobal), typeof(Instruction), typeof(ClosureEnvironment), typeof(BytecodeFile));

        private static readonly MethodInfo HStoreGlobal =
            VmMethod(nameof(CompiledStoreGlobal), typeof(Instruction), typeof(ClosureEnvironment), typeof(VmValue),
                typeof(bool));

        private static readonly MethodInfo HAssertType =
            VmMethod(nameof(CompiledAssertType), typeof(Instruction), typeof(BytecodeFile), typeof(VmValue));

        private static readonly MethodInfo HGuardedStoreLocal =
            VmMethod(nameof(CompiledGuardedStoreLocal), typeof(Instruction), typeof(int), typeof(VmValue), typeof(BytecodeFile), typeof(VmValue[]));

        private static readonly MethodInfo HGuardedStoreGlobal =
            VmMethod(nameof(CompiledGuardedStoreGlobalCore), typeof(Instruction), typeof(Instruction), typeof(ClosureEnvironment), typeof(VmValue), typeof(BytecodeFile), typeof(bool));

        private static readonly MethodInfo HValidateRequired =
            VmMethod(nameof(CompiledValidateRequired), typeof(Instruction), typeof(VmValue));

        private static readonly MethodInfo HLoadThis =
            VmMethod(nameof(CompiledLoadThis), typeof(Instruction), typeof(ClosureEnvironment), typeof(VmValue[]));

        private static readonly MethodInfo HNewObject =
            VmMethod(nameof(CompiledNewObject), typeof(Instruction), typeof(BytecodeFile));

        private static readonly MethodInfo HGetField =
            VmMethod(nameof(CompiledGetField), typeof(Instruction), typeof(BytecodeFile), typeof(VmValue));

        private static readonly MethodInfo HSetField =
            VmMethod(nameof(CompiledSetField), typeof(Instruction), typeof(BytecodeFile), typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo HGetIndex =
            VmMethod(nameof(CompiledGetIndex), typeof(Instruction), typeof(BytecodeFile), typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo HMakeFunction =
            VmMethod(nameof(CompiledMakeFunction), typeof(Instruction), typeof(BytecodeFile));

        private static readonly MethodInfo HMakeClosure =
            VmMethod(nameof(CompiledMakeClosure), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue[]), typeof(ClosureEnvironment));

        private static readonly MethodInfo HMakeClosureInline =
            VmMethod(nameof(CompiledMakeClosureSingleInline), typeof(VmValue).MakeByRefType(), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(ClosureEnvironment));

        private static readonly MethodInfo HMarkAnnotationActive =
            VmMethod(nameof(CompiledMarkAnnotationActive), typeof(Instruction), typeof(ClosureEnvironment));

        private static readonly MethodInfo HMarkAnnotationActiveLocal =
            VmMethod(nameof(CompiledMarkAnnotationActiveLocal), typeof(Instruction), typeof(VmValue[]));

        private static readonly MethodInfo HValidateReturn =
            VmMethod(nameof(CompiledValidateReturn), typeof(Instruction), typeof(BytecodeFile), typeof(FunctionMetadata), typeof(VmValue));

        private static readonly MethodInfo HMod =
            VmMethod(nameof(CompiledMod), typeof(Instruction), typeof(VmValue), typeof(VmValue));

        private static readonly MethodInfo HGetVoidValue =
            VmStatic(nameof(CompiledGetVoidValue));

        private static readonly MethodInfo HReceiverMatchesClass =
            VmStatic(nameof(CompiledReceiverMatchesClass), typeof(VmValue), typeof(ClassMetadata));

        private static readonly MethodInfo HThrowParamMismatch =
            VmMethod(nameof(CompiledThrowArgumentMismatch), typeof(Instruction), typeof(BytecodeFile), typeof(FunctionMetadata), typeof(int), typeof(VmValue));

        private static readonly MethodInfo[] HInvokeDirect =
        [
            VmMethod(nameof(CompiledInvokeDirect0), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool)),
            VmMethod(nameof(CompiledInvokeDirect1), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect2), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect3), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect4), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect5), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect6), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect7), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect8), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue))
        ];

        private static readonly MethodInfo[] HInvokeDirectPure =
        [
            VmMethod(nameof(CompiledInvokeDirectPure0), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool)),
            VmMethod(nameof(CompiledInvokeDirectPure1), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirectPure2), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirectPure3), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirectPure4), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirectPure5), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirectPure6), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirectPure7), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirectPure8), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(bool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
        ];

        private static readonly MethodInfo[] HInvokeByName =
        [
            VmMethod(nameof(CompiledInvokeByName0), typeof(Instruction), typeof(CompiledFunction), typeof(BytecodeFile), typeof(ConstantPool), typeof(ClosureEnvironment), typeof(VmValue[])),
            VmMethod(nameof(CompiledInvokeByName1), typeof(Instruction), typeof(CompiledFunction), typeof(BytecodeFile), typeof(ConstantPool), typeof(ClosureEnvironment), typeof(VmValue[]), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeByName2), typeof(Instruction), typeof(CompiledFunction), typeof(BytecodeFile), typeof(ConstantPool), typeof(ClosureEnvironment), typeof(VmValue[]), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeByName3), typeof(Instruction), typeof(CompiledFunction), typeof(BytecodeFile), typeof(ConstantPool), typeof(ClosureEnvironment), typeof(VmValue[]), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeByName4), typeof(Instruction), typeof(CompiledFunction), typeof(BytecodeFile), typeof(ConstantPool), typeof(ClosureEnvironment), typeof(VmValue[]), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue))
        ];

        private static readonly MethodInfo[] HCallDynamic =
        [
            VmMethod(nameof(CompiledCallDynamic0), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue)),
            VmMethod(nameof(CompiledCallDynamic1), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledCallDynamic2), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledCallDynamic3), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledCallDynamic4), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue))
        ];

        private static readonly MethodInfo[] HCallMethod =
        [
            VmMethod(nameof(CompiledCallMethod1), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue)),
            VmMethod(nameof(CompiledCallMethod2), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledCallMethod3), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledCallMethod4), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue))
        ];

        private ParameterExpression _selfParam = null!;
        private ParameterExpression _vmParam = null!;
        private ParameterExpression _localsParam = null!;
        private ParameterExpression _closureEnvParam = null!;
        private ParameterExpression _constantPoolParam = null!;
        private ParameterExpression _definingFileParam = null!;
        private ParameterExpression _resultParam = null!;

        private List<ParameterExpression> _variables = [];
        private List<Expression> _statements = [];
        private LabelTarget _returnLabel = null!;

        private ParameterExpression[] _stackLocals = [];
        private ParameterExpression _tempLong = null!;
        private ParameterExpression _instructionsLocal = null!;
        private ParameterExpression _hasClosureEnvLocal = null!;
        private ParameterExpression _ownerIdLocal = null!;
        private ParameterExpression _globalsStateLocal = null!;
        private ParameterExpression _isConcurrentLocal = null!;
        private ParameterExpression? _tempVmField;
        private ParameterExpression? _tempVmBField;
        private LabelTarget[] _labels = [];
        private string?[] _approxCallMethodReceiverClass = [];

        public CompiledFunctionCompiler(
            VirtualMachine vm, FunctionMetadata function, CompilationSession? session = null)
        {
            _vm = vm;
            _rootFunction = function;
            _session = session;
        }

        private ParameterExpression DeclareLocal(Type type, string? name = null)
        {
            var variable = Expression.Variable(type, name);
            _variables.Add(variable);
            return variable;
        }

        private void Emit(Expression expression) => _statements.Add(expression);

        private Expression ReturnTrueExpr(Expression value) =>
            Expression.Block(
                Expression.Assign(_resultParam, value),
                Expression.Return(_returnLabel, TrueConst));

        private Expression ReturnFalseExpr() =>
            Expression.Block(
                Expression.Assign(_resultParam, DefaultVmValue),
                Expression.Return(_returnLabel, FalseConst));

        private static MethodInfo VmMethod(string name, params Type[] parameterTypes) =>
            typeof(VirtualMachine).GetMethod(
                name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, parameterTypes, null)
            ?? throw new MissingMethodException(typeof(VirtualMachine).FullName, name);

        private static MethodInfo VmStatic(string name, params Type[] parameterTypes) =>
            typeof(VirtualMachine).GetMethod(
                name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                null, parameterTypes, null)
            ?? throw new MissingMethodException(typeof(VirtualMachine).FullName, name);

        private bool RequiresCallStackCheck(FunctionMetadata function, Instruction[] instructions)
        {
            if (!function.TryGetPositionalFastCallTypeKinds(function.Parameters.Count, out var kinds) ||
                Array.Exists(kinds, static kind => kind is not (
                    FunctionMetadata.FastParameterTypeKind.Int or FunctionMetadata.FastParameterTypeKind.Double or
                    FunctionMetadata.FastParameterTypeKind.Bool or FunctionMetadata.FastParameterTypeKind.Char)))
            {
                return true;
            }

            foreach (var instruction in instructions)
            {
                switch (instruction.OpCode)
                {
                    case OpCode.Nop:
                    case OpCode.LoadLocal:
                    case OpCode.StoreLocal:
                    case OpCode.LoadNull:
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    case OpCode.Pop:
                    case OpCode.Dup:
                    case OpCode.LoadAnnotationCleared:
                    case OpCode.MarkAnnotationActive:
                    case OpCode.AssertType:
                    case OpCode.Add:
                    case OpCode.Sub:
                    case OpCode.Mul:
                    case OpCode.Mod:
                    case OpCode.Neg:
                    case OpCode.AddLocals:
                    case OpCode.SubLocals:
                    case OpCode.MulLocals:
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                    case OpCode.Equal:
                    case OpCode.NotEqual:
                    case OpCode.Greater:
                    case OpCode.Less:
                    case OpCode.GreaterEqual:
                    case OpCode.LessEqual:
                    case OpCode.Jump:
                    case OpCode.JumpIfFalse:
                    case OpCode.JumpIfTrue:
                    case OpCode.JumpIfFalseStrict:
                    case OpCode.BranchIfNotEqual:
                    case OpCode.BranchIfEqual:
                    case OpCode.BranchIfGreaterEqual:
                    case OpCode.BranchIfGreater:
                    case OpCode.BranchIfLessEqual:
                    case OpCode.BranchIfLess:
                    case OpCode.Return:
                    case OpCode.ReturnVoid:
                        break;
                    case OpCode.LoadConst:
                        if (_vm._bytecodeFile.ConstantPool.GetConstant(instruction.IntOperand) is not
                            (null or int or long or double or bool or char or string))
                        {
                            return true;
                        }
                        break;
                    default:
                        return true;
                }
            }

            return false;
        }

        public CompiledFunction? CompileRoot(Instruction[] rootInstructions)
        {
            return CompileFunction(_rootFunction, rootInstructions);
        }

        public void Commit()
        {
            foreach (var (function, compiled) in _compiled)
            {
                if (compiled.Body is null)
                {
                    continue;
                }

                function.VmCompiledCache = new CompiledFunctionCacheEntry(
                    function.Instructions,
                    function.Instructions.Count,
                    compiled.Instructions,
                    compiled);
            }
        }

        private CompiledFunction? CompileFunction(FunctionMetadata function, Instruction[]? instructionArray = null)
        {
            if (_compiled.TryGetValue(function, out var existing))
            {
                return existing;
            }

            if (_session is null &&
                function.VmCompiledCache is CompiledFunctionCacheEntry cached &&
                ReferenceEquals(cached.SourceList, function.Instructions) &&
                cached.InstructionCount == function.Instructions.Count)
            {
                return cached.Compiled;
            }

            if (!_vm.CanCompileFunction(function))
            {
                return null;
            }

            if (_session is not null && !_session.TryInclude(function))
            {
                throw new CompilationBudgetException();
            }

            var instructions = instructionArray ?? function.GetInstructionArray();
            var compiled = new CompiledFunction
            {
                Function = function,
                Instructions = instructions,
                HasUpValueLocals = instructions.Any(i =>
                    i.OpCode is OpCode.MakeClosure or OpCode.RefreshLocalBinding),
                FastParameterKinds = function.TryGetPositionalFastCallTypeKinds(
                    function.Parameters.Count, out var fastKinds)
                    ? fastKinds
                    : null,
                RequiresCallStackCheck = RequiresCallStackCheck(function, instructions)
            };
            _compiled[function] = compiled;

            try
            {
                // 预编译直接调用目标，避免构建调用方表达式树期间重入覆盖编译状态。
                foreach (var ins in instructions)
                {
                    if (ins.OpCode == OpCode.Call &&
                        TryGetDirectCallTargetForEmit(ins, out var directTarget, out var directArgCount,
                            out _, out _))
                    {
                        var targetCompiled = _session is null
                            ? CompileFunction(directTarget!)
                            : GetTieredDirectTarget(_session, directTarget!);
                        if (targetCompiled is null || targetCompiled.FastParameterKinds is null ||
                            directArgCount != directTarget!.Parameters.Count || directArgCount > 8)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }
                    }
                }

                var body = CompileBody(function, instructions, compiled);
                compiled.Body = body;
                compiled.DirectTargets = [.. _directTargets];
                return compiled;
            }
            catch (UnsupportedCompiledFunctionException)
            {
                _compiled.Remove(function);
                throw;
            }
            catch (Exception ex) when (_session is null && ex is not UnsupportedCompiledFunctionException)
            {
                _compiled.Remove(function);
                throw new UnsupportedCompiledFunctionException();
            }
        }

        /// <summary>
        /// 为直接调用目标建立占位对象：<see cref="CompiledFunction.Body"/> 保持为空，
        /// 运行时由 <see cref="ResolveDirectTarget"/> 查询目标当前委托，冷目标改走普通调用。
        /// </summary>
        private CompiledFunction GetTieredDirectTarget(CompilationSession session, FunctionMetadata target)
        {
            if (!_compiled.TryGetValue(target, out var placeholder) ||
                (placeholder.Body is null && placeholder.Tier is null))
            {
                placeholder = new CompiledFunction
                {
                    Function = target,
                    Instructions = target.GetInstructionArray(),
                    FastParameterKinds = target.TryGetPositionalFastCallTypeKinds(
                        target.Parameters.Count, out var fastKinds)
                        ? fastKinds
                        : null,
                    Tier = session.GetTier(target)
                };
                _compiled[target] = placeholder;
            }

            return placeholder;
        }

        /// <summary>自适应构建把内联体计入预算；超出时放弃内联并保留调用。</summary>
        private bool TryChargeInline(FunctionMetadata target) => _session is null || _session.TryInclude(target);

        private bool TryGetDirectCallTargetForEmit(
            Instruction instruction,
            out FunctionMetadata? target,
            out int argCount,
            out string funcName,
            out int hint)
        {
            target = null;
            argCount = 0;
            funcName = "";
            hint = -1;
            if (instruction.Operand is not object[] operands || operands.Length < 2 ||
                operands[0] is not int count || operands[1] is not string name)
            {
                return false;
            }

            argCount = count;
            funcName = name;
            if (operands.Length < 3 || operands[2] is not int hintValue ||
                hintValue < 0 || hintValue >= _vm._bytecodeFile.Functions.Count)
            {
                return false;
            }

            hint = hintValue;
            var indexed = _vm._bytecodeFile.Functions[hint];
            if (indexed.Name != name || indexed.IsDecorated || indexed.IsNameRebound || indexed.NeedsClosureEnvironment)
            {
                return false;
            }

            target = indexed;
            return true;
        }
    }
}
