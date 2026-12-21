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
    private static readonly object CompiledFunctionCompileLock = new();

    /// <summary>
    /// 获取（必要时编译）可安全运行于专用委托的函数体。
    /// 编译产物只依赖函数字节码版本和运行期传入的帧数据，可跨虚拟机实例复用。
    /// </summary>
    private bool TryGetCompiledFunction(
        FunctionMetadata function,
        Instruction[] instructionArray,
        out CompiledFunction? compiled)
    {
        if (function.VmCompiledCache is CompiledFunctionCacheEntry cached)
        {
            if (ReferenceEquals(cached.SourceList, function.Instructions) &&
                cached.InstructionCount == function.Instructions.Count &&
                ReferenceEquals(cached.InstructionArray, instructionArray))
            {
                compiled = cached.Compiled;
                return compiled is not null;
            }
        }

        lock (CompiledFunctionCompileLock)
        {
            if (function.VmCompiledCache is CompiledFunctionCacheEntry recheckedEntry &&
                ReferenceEquals(recheckedEntry.SourceList, function.Instructions) &&
                recheckedEntry.InstructionCount == function.Instructions.Count &&
                ReferenceEquals(recheckedEntry.InstructionArray, instructionArray))
            {
                compiled = recheckedEntry.Compiled;
                return compiled is not null;
            }

            if (!CanCompileFunction(function))
            {
                function.VmCompiledCache = new CompiledFunctionCacheEntry(
                    function.Instructions,
                    function.Instructions.Count,
                    instructionArray,
                    null);
                compiled = null;
                return false;
            }

            var compiler = new CompiledFunctionCompiler(this, function);
            CompiledFunction? result = null;
            try
            {
                result = compiler.CompileRoot(instructionArray);
                compiler.Commit();
            }
            catch (UnsupportedCompiledFunctionException)
            {
                result = null;
            }

            if (result is null)
            {
                function.VmCompiledCache = new CompiledFunctionCacheEntry(
                    function.Instructions,
                    function.Instructions.Count,
                    instructionArray,
                    null);
                compiled = null;
                return false;
            }

            function.VmCompiledCache = new CompiledFunctionCacheEntry(
                function.Instructions,
                function.Instructions.Count,
                instructionArray,
                result);
            compiled = result;
            return true;
        }
    }

    private bool CanCompileFunction(FunctionMetadata function)
    {
        if (function.IsAsync || function.IsGenerator || function.IsDecorated ||
            function.NeedsClosureEnvironment || function.Contract is not null ||
            function.OwnerContract is not null)
        {
            return false;
        }

        if (function.ParamsParameterIndex >= 0 ||
            function.GenericTypeMapping is { Count: > 0 } ||
            function.ExceptionTable.Count > 0)
        {
            return false;
        }

        foreach (var defaultValue in function.DefaultValues)
        {
            if (defaultValue is not null)
            {
                return false;
            }
        }

        if (function.LocalCount < 0 || function.LocalCount > 128 ||
            function.Instructions.Count == 0 || function.Instructions.Count > 2048)
        {
            return false;
        }

        if (!IsFunctionInMainBytecodeFile(function))
        {
            return false;
        }

        var instructions = function.GetInstructionArray();
        ClassMetadata? ownerClass = null;
        for (int i = 0; i < instructions.Length; i++)
        {
            var ins = instructions[i];
            if (ins.OpCode == OpCode.CallMethod)
            {
                ownerClass ??= FindFunctionOwnerClass(function);
                if (ownerClass is not null && ins.Operand is object[] callOperands &&
                    callOperands.Length >= 2 && callOperands[1] is string calledMethod &&
                    IsOwnerNonPublicMethodInHierarchy(ownerClass, calledMethod))
                {
                    return false;
                }

                continue;
            }

            if (ins.OpCode is not (OpCode.GetField or OpCode.SetField))
            {
                continue;
            }

            if (ins.Operand is not string fieldName || fieldName.Length == 0)
            {
                return false;
            }

            // 构造结束标记（）等控制操作数不是真实字段访问，仍由 HValidateRequired 处理。
            if (fieldName[0] is '\u0001' or '\u0002' or '\u0003')
            {
                if (fieldName[0] != '\u0002')
                {
                    return false;
                }

                continue;
            }

            if (fieldName.StartsWith(Old8Lang.AST.PropertyRuntime.FieldPrefix, StringComparison.Ordinal) ||
                fieldName.StartsWith(Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            ownerClass ??= FindFunctionOwnerClass(function);
            if (ownerClass is not null && IsOwnerNonPublicFieldOrAccessor(ownerClass, fieldName))
            {
                return false;
            }
        }

        return true;
    }

    private ClassMetadata? FindFunctionOwnerClass(FunctionMetadata function)
    {
        foreach (var cls in _bytecodeFile.Classes)
        {
            foreach (var method in cls.Methods)
            {
                if (ReferenceEquals(method.Function, function))
                {
                    return cls;
                }
            }

            foreach (var method in cls.StaticMethods)
            {
                if (ReferenceEquals(method.Function, function))
                {
                    return cls;
                }
            }
        }

        ClassMetadata? best = null;
        foreach (var cls in _bytecodeFile.Classes)
        {
            if (function.Name.StartsWith(cls.Name + ".", StringComparison.Ordinal) &&
                (best is null || cls.Name.Length > best.Name.Length))
            {
                best = cls;
            }
        }

        return best;
    }

    private bool IsOwnerNonPublicMethodInHierarchy(ClassMetadata ownerClass, string methodName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var current = ownerClass;
        while (current is not null && visited.Add(current.Name))
        {
            foreach (var method in current.Methods)
            {
                if (method.Name == methodName && method.AccessModifier != AccessModifier.Public)
                {
                    return true;
                }
            }

            foreach (var method in current.StaticMethods)
            {
                if (method.Name == methodName && method.AccessModifier != AccessModifier.Public)
                {
                    return true;
                }
            }

            if (string.IsNullOrEmpty(current.BaseClassName))
            {
                break;
            }

            current = FindClassMetadata(current.BaseClassName);
        }

        return false;
    }

    private bool IsOwnerNonPublicFieldOrAccessor(ClassMetadata ownerClass, string fieldName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var current = ownerClass;
        while (current is not null && visited.Add(current.Name))
        {
            foreach (var field in current.Fields)
            {
                if (field.Name == fieldName)
                {
                    return field.AccessModifier != AccessModifier.Public;
                }
            }

            foreach (var field in current.StaticFields)
            {
                if (field.Name == fieldName)
                {
                    return field.AccessModifier != AccessModifier.Public;
                }
            }

            foreach (var method in current.Methods)
            {
                if ((method.Name == Old8Lang.AST.PropertyRuntime.GetterName(fieldName) ||
                     method.Name == Old8Lang.AST.PropertyRuntime.SetterName(fieldName) ||
                     method.Name == Old8Lang.AST.PropertyRuntime.InitSetterName(fieldName)) &&
                    method.AccessModifier != AccessModifier.Public)
                {
                    return true;
                }
            }

            if (string.IsNullOrEmpty(current.BaseClassName))
            {
                break;
            }

            current = FindClassMetadata(current.BaseClassName);
        }

        return false;
    }

    private bool IsFunctionInMainBytecodeFile(FunctionMetadata function)
    {
        foreach (var candidate in _bytecodeFile.Functions)
        {
            if (ReferenceEquals(candidate, function))
            {
                return true;
            }
        }

        foreach (var cls in _bytecodeFile.Classes)
        {
            foreach (var method in cls.Methods)
            {
                if (ReferenceEquals(method.Function, function)) return true;
            }

            foreach (var method in cls.StaticMethods)
            {
                if (ReferenceEquals(method.Function, function)) return true;
            }
        }

        foreach (var extension in _bytecodeFile.Extensions)
        {
            foreach (var method in extension.Methods)
            {
                if (ReferenceEquals(method, function)) return true;
            }
        }

        return false;
    }

    private sealed class UnsupportedCompiledFunctionException : Exception
    {
    }

    private sealed partial class CompiledFunctionCompiler
    {
        private readonly VirtualMachine _vm;
        private readonly FunctionMetadata _rootFunction;
        private readonly Dictionary<FunctionMetadata, CompiledFunction> _compiled = new();

        private static readonly FieldInfo KindField =
            typeof(VmValue).GetField(nameof(VmValue.Kind))!;

        private static readonly FieldInfo ObjectRefField =
            typeof(VmValue).GetField("ObjectRef",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

        private static readonly FieldInfo CompiledInstructionsField =
            typeof(CompiledFunction).GetField(nameof(CompiledFunction.Instructions))!;

        private static readonly FieldInfo CompiledStaticRefsField =
            typeof(CompiledFunction).GetField(nameof(CompiledFunction.StaticRefs))!;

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
            VmMethod(nameof(CompiledStoreGlobal), typeof(Instruction), typeof(ClosureEnvironment), typeof(VmValue));

        private static readonly MethodInfo HAssertType =
            VmMethod(nameof(CompiledAssertType), typeof(Instruction), typeof(BytecodeFile), typeof(VmValue));

        private static readonly MethodInfo HGuardedStoreLocal =
            VmMethod(nameof(CompiledGuardedStoreLocal), typeof(Instruction), typeof(int), typeof(VmValue), typeof(BytecodeFile), typeof(VmValue[]));

        private static readonly MethodInfo HGuardedStoreGlobal =
            VmMethod(nameof(CompiledGuardedStoreGlobalCore), typeof(Instruction), typeof(Instruction), typeof(ClosureEnvironment), typeof(VmValue), typeof(BytecodeFile));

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
            VmMethod(nameof(CompiledInvokeDirect0), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction)),
            VmMethod(nameof(CompiledInvokeDirect1), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect2), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect3), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect4), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect5), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect6), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect7), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue)),
            VmMethod(nameof(CompiledInvokeDirect8), typeof(Instruction), typeof(BytecodeFile), typeof(ConstantPool), typeof(CompiledFunction), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue), typeof(VmValue))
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

        private ILGenerator _il = null!;
        private LocalBuilder[] _stackLocals = [];
        private LocalBuilder _tempLong = null!;
        private LocalBuilder _instructionsLocal = null!;
        private LocalBuilder _hasClosureEnvLocal = null!;
        private LocalBuilder _ownerIdLocal = null!;
        private LocalBuilder _globalsStateLocal = null!;
        private LocalBuilder _isConcurrentLocal = null!;
        private LocalBuilder? _tempVmField;
        private LocalBuilder? _tempVmBField;
        private List<object> _staticRefs = [];
        private Label[] _labels = [];
        private string?[] _approxCallMethodReceiverClass = [];

        public CompiledFunctionCompiler(VirtualMachine vm, FunctionMetadata function)
        {
            _vm = vm;
            _rootFunction = function;
        }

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

            if (function.VmCompiledCache is CompiledFunctionCacheEntry cached &&
                ReferenceEquals(cached.SourceList, function.Instructions) &&
                cached.InstructionCount == function.Instructions.Count)
            {
                return cached.Compiled;
            }

            if (!_vm.CanCompileFunction(function))
            {
                return null;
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
                    : null
            };
            _compiled[function] = compiled;

            try
            {
                // 预编译直接调用目标，避免发射调用方 IL 期间重入覆盖编译状态。
                foreach (var ins in instructions)
                {
                    if (ins.OpCode == OpCode.Call &&
                        TryGetDirectCallTargetForEmit(ins, out var directTarget, out var directArgCount,
                            out _, out _))
                    {
                        var targetCompiled = CompileFunction(directTarget!);
                        if (targetCompiled is null || targetCompiled.FastParameterKinds is null ||
                            directArgCount != directTarget!.Parameters.Count || directArgCount > 8)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }
                    }
                }

                var body = CompileBody(function, instructions, compiled);
                compiled.Body = body;
                return compiled;
            }
            catch (UnsupportedCompiledFunctionException)
            {
                _compiled.Remove(function);
                throw;
            }
            catch (Exception ex) when (ex is not UnsupportedCompiledFunctionException)
            {
                _compiled.Remove(function);
                throw new UnsupportedCompiledFunctionException();
            }
            finally
            {
            }
        }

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
            if (indexed.Name != name || indexed.IsDecorated || indexed.NeedsClosureEnvironment)
            {
                return false;
            }

            target = indexed;
            return true;
        }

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

            target.StaticRefs = _staticRefs.ToArray();
            return (CompiledFunctionBody)dm.CreateDelegate(typeof(CompiledFunctionBody));
        }

    }
}
