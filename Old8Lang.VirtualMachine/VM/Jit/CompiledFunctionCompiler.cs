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

    private sealed class CompiledFunctionCompiler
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

        private LocalBuilder TempVm => _tempVmField ??= _il.DeclareLocal(typeof(VmValue));
        private LocalBuilder TempVmB => _tempVmBField ??= _il.DeclareLocal(typeof(VmValue));

        private static bool IsJumpOpcode(OpCode op) => op is
            OpCode.Jump or OpCode.JumpIfFalse or OpCode.JumpIfFalseStrict or OpCode.JumpIfTrue or
            OpCode.BranchIfNotEqual or OpCode.BranchIfEqual or OpCode.BranchIfGreaterEqual or
            OpCode.BranchIfGreater or OpCode.BranchIfLessEqual or OpCode.BranchIfLess;

        private static bool IsFusableArithmetic(OpCode op) => op is
            OpCode.AddLocals or OpCode.SubLocals or OpCode.MulLocals or
            OpCode.AddLocalConst or OpCode.SubLocalConst;

        private static int[] BuildIncomingJumpCounts(Instruction[] instructions)
        {
            var incoming = new int[instructions.Length];
            foreach (var ins in instructions)
            {
                if (IsJumpOpcode(ins.OpCode) || ins.OpCode == OpCode.Defer)
                {
                    int target = ins.IntOperand;
                    if ((uint)target < (uint)incoming.Length)
                    {
                        incoming[target]++;
                    }
                }
            }

            return incoming;
        }

        private static bool TryGetGuardPattern(
            Instruction[] instructions,
            int[] incomingJumps,
            int guardIndex,
            out GuardPattern pattern,
            out int nextIndex)
        {
            pattern = default;
            nextIndex = -1;
            if (guardIndex + 3 >= instructions.Length)
            {
                return false;
            }

            var cleared = instructions[guardIndex];
            if (cleared.OpCode != OpCode.LoadAnnotationCleared)
            {
                return false;
            }

            var jump = instructions[guardIndex + 1];
            if (jump.OpCode != OpCode.JumpIfTrue || jump.IntOperand != guardIndex + 3)
            {
                return false;
            }

            if (incomingJumps[guardIndex + 1] != 0 ||
                incomingJumps[guardIndex + 2] != 0 ||
                incomingJumps[guardIndex + 3] != 1)
            {
                return false;
            }

            var assert = instructions[guardIndex + 2];
            if (assert.OpCode != OpCode.AssertType ||
                assert.Operand is not object?[] { Length: >= 2 } operands ||
                operands[0] is not string typeName ||
                operands[1] is not string variableName)
            {
                return false;
            }

            var store = instructions[guardIndex + 3];
            bool isLocal;
            int localIndex = -1;
            if (store.OpCode == OpCode.StoreLocal)
            {
                if (cleared.Operand is not int clearedLocal || clearedLocal != store.IntOperand)
                {
                    return false;
                }

                isLocal = true;
                localIndex = store.IntOperand;
            }
            else if (store.OpCode == OpCode.StoreGlobal)
            {
                if (cleared.Operand is not string clearedName || store.Operand is not string storeName ||
                    !string.Equals(clearedName, storeName, StringComparison.Ordinal))
                {
                    return false;
                }

                isLocal = false;
            }
            else
            {
                return false;
            }

            pattern = new GuardPattern(guardIndex, guardIndex + 2, assert, guardIndex + 3, store,
                isLocal, localIndex, typeName, variableName);
            nextIndex = guardIndex + 4;
            return true;
        }

        private static bool GuardMatchesArithmetic(
            Instruction arithmetic,
            Instruction cleared,
            GuardPattern guard)
        {
            int dst = (arithmetic.IntOperand >> 16) & 0xFFFF;
            if (guard.IsLocal)
            {
                return guard.LocalIndex == dst && cleared.Operand is int local && local == dst;
            }

            if (cleared.Operand is string clearedName && guard.StoreInstruction.Operand is string storeName)
            {
                return string.Equals(clearedName, storeName, StringComparison.Ordinal);
            }

            return false;
        }

        private int[] ComputeStackDepths(Instruction[] instructions)
        {
            int count = instructions.Length;
            var depths = new int[count];
            Array.Fill(depths, -1);
            var pending = new Queue<int>();
            depths[0] = 0;
            pending.Enqueue(0);

            void SetDepth(int index, int value)
            {
                if ((uint)index >= (uint)count)
                {
                    throw new UnsupportedCompiledFunctionException();
                }

                if (depths[index] == -1)
                {
                    depths[index] = value;
                    pending.Enqueue(index);
                }
                else if (depths[index] != value)
                {
                    throw new UnsupportedCompiledFunctionException();
                }
            }

            while (pending.Count > 0)
            {
                int index = pending.Dequeue();
                int depth = depths[index];
                var ins = instructions[index];
                int after;
                bool fallsThrough = true;
                int targetDepth = -1;
                int branchTarget = -1;

                switch (ins.OpCode)
                {
                    case OpCode.Nop:
                    case OpCode.ExecuteDefers:
                    case OpCode.MarkAnnotationActive:
                        after = depth;
                        break;
                    case OpCode.LoadConst:
                    case OpCode.LoadLocal:
                    case OpCode.LoadNull:
                    case OpCode.LoadTrue:
                    case OpCode.LoadFalse:
                    case OpCode.LoadGlobal:
                    case OpCode.LoadThis:
                    case OpCode.MakeFunction:
                    case OpCode.MakeClosure:
                    case OpCode.NewObject:
                    case OpCode.AddLocals:
                    case OpCode.SubLocals:
                    case OpCode.MulLocals:
                    case OpCode.AddLocalConst:
                    case OpCode.SubLocalConst:
                    case OpCode.LoadAnnotationCleared:
                        after = depth + 1;
                        break;
                    case OpCode.StoreLocal:
                    case OpCode.StoreGlobal:
                    case OpCode.Pop:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        break;
                    case OpCode.Dup:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth + 1;
                        break;
                    case OpCode.AssertType:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth;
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
                        if (depth < 2) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        break;
                    case OpCode.GetField:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth;
                        break;
                    case OpCode.SetField:
                    {
                        if (ins.Operand is not string fieldName)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        if (fieldName.Length > 0 && fieldName[0] == '\u0002')
                        {
                            if (depth < 1) throw new UnsupportedCompiledFunctionException();
                            after = depth;
                        }
                        else if (fieldName.Length > 0 && fieldName[0] == '\u0003')
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }
                        else
                        {
                            if (depth < 2) throw new UnsupportedCompiledFunctionException();
                            after = depth - 2;
                        }

                        break;
                    }
                    case OpCode.GetIndex:
                        if (depth < 2) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        break;
                    case OpCode.NewList:
                        if (ins.IntOperand != 0) throw new UnsupportedCompiledFunctionException();
                        after = depth + 1;
                        break;
                    case OpCode.Jump:
                        fallsThrough = false;
                        branchTarget = ins.IntOperand;
                        targetDepth = depth;
                        after = depth;
                        break;
                    case OpCode.JumpIfFalse:
                    case OpCode.JumpIfTrue:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        after = depth - 1;
                        branchTarget = ins.IntOperand;
                        targetDepth = after;
                        break;
                    case OpCode.JumpIfFalseStrict:
                        throw new UnsupportedCompiledFunctionException();
                    case OpCode.BranchIfNotEqual:
                    case OpCode.BranchIfEqual:
                    case OpCode.BranchIfGreaterEqual:
                    case OpCode.BranchIfGreater:
                    case OpCode.BranchIfLessEqual:
                    case OpCode.BranchIfLess:
                        if (depth < 2) throw new UnsupportedCompiledFunctionException();
                        after = depth - 2;
                        branchTarget = ins.IntOperand;
                        targetDepth = after;
                        break;
                    case OpCode.Call:
                    {
                        if (ins.Operand is not object[] operands || operands.Length < 2 ||
                            operands[0] is not int argCount || operands[1] is not string)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        if (argCount > 8 || depth < argCount)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        after = depth - argCount + 1;
                        break;
                    }
                    case OpCode.CallDynamic:
                    {
                        int argCount = ins.IntOperand;
                        if (argCount > 4 || depth < argCount + 1)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        after = depth - argCount;
                        break;
                    }
                    case OpCode.CallMethod:
                    {
                        if (ins.Operand is not object[] operands || operands.Length != 2 ||
                            operands[0] is not int argCount || operands[1] is not string)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        if (argCount < 1 || argCount > 4 || depth < argCount)
                        {
                            throw new UnsupportedCompiledFunctionException();
                        }

                        after = depth - argCount + 1;
                        break;
                    }
                    case OpCode.Return:
                        if (depth < 1) throw new UnsupportedCompiledFunctionException();
                        fallsThrough = false;
                        after = depth - 1;
                        break;
                    case OpCode.ReturnVoid:
                        fallsThrough = false;
                        after = depth;
                        break;
                    default:
                        throw new UnsupportedCompiledFunctionException();
                }

                if (branchTarget >= 0)
                {
                    SetDepth(branchTarget, targetDepth);
                }

                if (fallsThrough && index + 1 < count)
                {
                    SetDepth(index + 1, after);
                }
            }

            var incoming = BuildIncomingJumpCounts(instructions);
            for (int i = 0; i < count; i++)
            {
                if (depths[i] < 0) continue;
                var ins = instructions[i];
                if (ins.OpCode == OpCode.MarkAnnotationActive && ins.Operand is not string)
                {
                    throw new UnsupportedCompiledFunctionException();
                }

                if (ins.OpCode == OpCode.LoadAnnotationCleared &&
                    !TryGetGuardPattern(instructions, incoming, i, out _, out _))
                {
                    throw new UnsupportedCompiledFunctionException();
                }
            }

            return depths;
        }

        private readonly record struct GuardPattern(
            int GuardIndex,
            int AssertIndex,
            Instruction AssertInstruction,
            int StoreIndex,
            Instruction StoreInstruction,
            bool IsLocal,
            int LocalIndex,
            string TypeName,
            string VariableName);

        private void EmitInstruction(
            Instruction[] instructions,
            int[] incomingJumps,
            int index,
            int depth,
            Instruction instruction,
            CompiledFunction self,
            HashSet<int> skipIndices)
        {
            switch (instruction.OpCode)
            {
                case OpCode.Nop:
                case OpCode.ExecuteDefers:
                    break;

                case OpCode.LoadConst:
                    _il.Emit(OpCodes.Ldarg_S, (byte)4);
                    _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                    _il.Emit(OpCodes.Callvirt, ConstantPoolGetValue);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadLocal:
                    if (self.HasUpValueLocals)
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Call, HLoadLocal);
                    }
                    else
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Ldelem, typeof(VmValue));
                    }

                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.StoreLocal:
                    if (self.HasUpValueLocals)
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Call, HStoreLocal);
                    }
                    else
                    {
                        _il.Emit(OpCodes.Ldarg_2);
                        _il.Emit(OpCodes.Ldc_I4, instruction.IntOperand);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Stelem, typeof(VmValue));
                    }

                    break;

                case OpCode.LoadNull:
                    _il.Emit(OpCodes.Ldnull);
                    _il.Emit(OpCodes.Call, FromObjectMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadTrue:
                    _il.Emit(OpCodes.Ldc_I4_1);
                    _il.Emit(OpCodes.Call, FromBoolMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadFalse:
                    _il.Emit(OpCodes.Ldc_I4_0);
                    _il.Emit(OpCodes.Call, FromBoolMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadGlobal:
                    EmitLoadGlobalInline(index, depth);
                    break;

                case OpCode.StoreGlobal:
                    EmitStoreGlobalInline(index, depth - 1);
                    break;

                case OpCode.Pop:
                    break;

                case OpCode.Dup:
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadAnnotationCleared:
                    if (!TryGetGuardPattern(instructions, incomingJumps, index, out var guardPattern, out _))
                    {
                        throw new UnsupportedCompiledFunctionException();
                    }

                    EmitGuardStore(guardPattern, depth, self);
                    skipIndices.Add(index + 1);
                    skipIndices.Add(index + 2);
                    skipIndices.Add(index + 3);
                    break;

                case OpCode.AssertType:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HAssertType);
                    break;

                case OpCode.MarkAnnotationActive:
                    if (instruction.Operand is not string)
                    {
                        throw new UnsupportedCompiledFunctionException();
                    }

                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_3);
                    _il.Emit(OpCodes.Call, HMarkAnnotationActive);
                    break;

                case OpCode.Add:
                    EmitInlineIntArithmetic(VmAdd, depth - 2, depth - 2, depth - 1);
                    break;
                case OpCode.Sub:
                    EmitInlineIntArithmetic(VmSub, depth - 2, depth - 2, depth - 1);
                    break;
                case OpCode.Mul:
                    EmitInlineIntArithmetic(VmMul, depth - 2, depth - 2, depth - 1);
                    break;
                case OpCode.Mod:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 2]);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HMod);
                    EmitRefreshConcurrencyFlag();
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth - 2]);
                    break;

                case OpCode.AddLocals:
                case OpCode.SubLocals:
                case OpCode.MulLocals:
                case OpCode.AddLocalConst:
                case OpCode.SubLocalConst:
                    EmitGenericLocalArithmetic(instruction, depth);
                    break;

                case OpCode.Equal:
                case OpCode.NotEqual:
                case OpCode.Greater:
                case OpCode.Less:
                case OpCode.GreaterEqual:
                case OpCode.LessEqual:
                    EmitComparisonValue(instruction.OpCode, depth - 2, depth - 2, depth - 1);
                    break;

                case OpCode.Jump:
                    _il.Emit(OpCodes.Br, _labels[instruction.IntOperand]);
                    break;

                case OpCode.JumpIfFalse:
                case OpCode.JumpIfTrue:
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, VmToBool);
                    _il.Emit(instruction.OpCode == OpCode.JumpIfTrue ? OpCodes.Brtrue : OpCodes.Brfalse,
                        _labels[instruction.IntOperand]);
                    break;

                case OpCode.BranchIfNotEqual:
                case OpCode.BranchIfEqual:
                case OpCode.BranchIfGreaterEqual:
                case OpCode.BranchIfGreater:
                case OpCode.BranchIfLessEqual:
                case OpCode.BranchIfLess:
                    EmitConditionalBranch(instruction.OpCode, _labels[instruction.IntOperand],
                        depth - 2, depth - 1);
                    break;

                case OpCode.Call:
                    EmitCallInstruction(instructions, index, depth);
                    EmitRefreshConcurrencyFlag();
                    break;

                case OpCode.CallDynamic:
                {
                    int argCount = instruction.IntOperand;
                    int funcSlot = depth - argCount - 1;
                    if (index < _inlineDynamicCallTargets.Length &&
                        _inlineDynamicCallTargets[index] is { } inlineDynamicTarget &&
                        TryEmitGuardedInlineDynamicCall(index, instruction, inlineDynamicTarget, argCount, funcSlot))
                    {
                        EmitRefreshConcurrencyFlag();
                        break;
                    }

                    EmitCompiledDynamicCall(index, instruction, argCount, funcSlot);
                    EmitRefreshConcurrencyFlag();
                    break;
                }

                case OpCode.CallMethod:
                {
                    var operands = (object[])instruction.Operand!;
                    int argCount = (int)operands[0];
                    int receiverSlot = depth - argCount;
                    if (TryEmitGuardedInlineMethod(instructions, index, argCount, receiverSlot))
                    {
                        break;
                    }

                    var method = HCallMethod[argCount - 1];
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldarg_S, (byte)4);
                    for (int k = 0; k < argCount; k++)
                    {
                        _il.Emit(OpCodes.Ldloc, _stackLocals[receiverSlot + k]);
                    }

                    _il.Emit(OpCodes.Call, method);
                    _il.Emit(OpCodes.Stloc, _stackLocals[receiverSlot]);
                    EmitRefreshConcurrencyFlag();
                    break;
                }

                case OpCode.Return:
                    EmitReturn(index, depth);
                    break;

                case OpCode.ReturnVoid:
                    _il.Emit(OpCodes.Ldarg_S, (byte)6);
                    _il.Emit(OpCodes.Initobj, typeof(VmValue));
                    _il.Emit(OpCodes.Ldc_I4_0);
                    _il.Emit(OpCodes.Ret);
                    break;

                case OpCode.NewObject:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Call, HNewObject);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.GetField:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HGetField);
                    EmitRefreshConcurrencyFlag();
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth - 1]);
                    break;

                case OpCode.SetField:
                {
                    string fieldName = (string)instruction.Operand!;
                    if (fieldName.Length > 0 && fieldName[0] == '\u0002')
                    {
                        var skip = _il.DefineLabel();
                        EmitLoadKindAddress(depth - 1);
                        _il.Emit(OpCodes.Ldfld, KindField);
                        _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Object);
                        _il.Emit(OpCodes.Bne_Un, skip);
                        _il.Emit(OpCodes.Ldarg_1);
                        EmitLoadInstruction(index);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Call, HValidateRequired);
                        _il.MarkLabel(skip);
                    }
                    else
                    {
                        _il.Emit(OpCodes.Ldarg_1);
                        EmitLoadInstruction(index);
                        _il.Emit(OpCodes.Ldarg_S, (byte)5);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 2]);
                        _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                        _il.Emit(OpCodes.Call, HSetField);
                        EmitRefreshConcurrencyFlag();
                    }

                    break;
                }

                case OpCode.GetIndex:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 2]);
                    _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
                    _il.Emit(OpCodes.Call, HGetIndex);
                    EmitRefreshConcurrencyFlag();
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth - 2]);
                    break;

                case OpCode.NewList:
                    _il.Emit(OpCodes.Ldc_I4_0);
                    _il.Emit(OpCodes.Newobj, ListCtor);
                    _il.Emit(OpCodes.Call, FromReferenceMethod);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.MakeFunction:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Call, HMakeFunction);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.MakeClosure:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_S, (byte)5);
                    _il.Emit(OpCodes.Ldarg_S, (byte)4);
                    _il.Emit(OpCodes.Ldarg_2);
                    _il.Emit(OpCodes.Ldarg_3);
                    _il.Emit(OpCodes.Call, HMakeClosure);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                case OpCode.LoadThis:
                    _il.Emit(OpCodes.Ldarg_1);
                    EmitLoadInstruction(index);
                    _il.Emit(OpCodes.Ldarg_3);
                    _il.Emit(OpCodes.Ldarg_2);
                    _il.Emit(OpCodes.Call, HLoadThis);
                    _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
                    break;

                default:
                    throw new UnsupportedCompiledFunctionException();
            }
        }

        private bool TryEmitFusedGlobalArithmeticWriteBack(
            Instruction[] instructions,
            int[] incomingJumps,
            int index,
            int depth,
            CompiledFunction self,
            HashSet<int> skipIndices)
        {
            if (index + 6 >= instructions.Length)
            {
                return false;
            }

            var load = instructions[index];
            if (load.OpCode != OpCode.LoadGlobal || load.Operand is not string name)
            {
                return false;
            }

            var loadConst = instructions[index + 1];
            if (loadConst.OpCode != OpCode.LoadConst)
            {
                return false;
            }

            var arithmetic = instructions[index + 2];
            if (arithmetic.OpCode is not (OpCode.Add or OpCode.Sub))
            {
                return false;
            }

            if (incomingJumps[index + 1] != 0 || incomingJumps[index + 2] != 0 || incomingJumps[index + 3] != 0)
            {
                return false;
            }

            if (!TryGetGuardPattern(instructions, incomingJumps, index + 3, out var guard, out _) ||
                guard.IsLocal ||
                !guard.TypeName.Equals("int", StringComparison.OrdinalIgnoreCase) ||
                guard.StoreInstruction.Operand is not string storeName ||
                !string.Equals(storeName, name, StringComparison.Ordinal))
            {
                return false;
            }

            if (_vm._bytecodeFile.ConstantPool.GetConstant(loadConst.IntOperand) is not int constant)
            {
                return false;
            }

            if (depth + 1 >= _stackLocals.Length)
            {
                return false;
            }

            EmitLoadGlobalInline(index, depth);
            var slow = _il.DefineLabel();
            var done = _il.DefineLabel();

            EmitLoadKindAddress(depth);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
            _il.Emit(OpCodes.Bne_Un, slow);

            EmitLoadKindAddress(depth);
            _il.Emit(OpCodes.Ldfld, RawBitsField);
            _il.Emit(OpCodes.Ldc_I8, (long)constant);
            _il.Emit(arithmetic.OpCode == OpCode.Add ? OpCodes.Add : OpCodes.Sub);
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
            _il.Emit(OpCodes.Stloc, _stackLocals[depth]);
            EmitStoreGlobalInline(guard.StoreIndex, depth);
            _il.Emit(OpCodes.Br, done);

            _il.MarkLabel(slow);
            _il.Emit(OpCodes.Ldc_I4, constant);
            _il.Emit(OpCodes.Call, FromIntMethod);
            _il.Emit(OpCodes.Stloc, _stackLocals[depth + 1]);
            EmitInlineIntArithmetic(
                arithmetic.OpCode == OpCode.Add ? VmAdd : VmSub,
                depth,
                depth,
                depth + 1);
            EmitGuardStore(guard, depth + 1, self);

            _il.MarkLabel(done);
            for (int k = index + 1; k <= index + 6; k++)
            {
                skipIndices.Add(k);
            }

            return true;
        }

        private Dictionary<string, FunctionMetadata> GetDynamicGlobalFunctionCandidates()
        {
            if (_dynamicGlobalFunctionCandidates is not null)
            {
                return _dynamicGlobalFunctionCandidates;
            }

            var candidates = new Dictionary<string, FunctionMetadata>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            var functions = _vm._bytecodeFile.Functions;
            foreach (var caller in functions)
            {
                var instructions = caller.Instructions;
                for (int i = 1; i < instructions.Count; i++)
                {
                    var store = instructions[i];
                    if (store.OpCode != OpCode.StoreGlobal || store.Operand is not string globalName)
                    {
                        continue;
                    }

                    var producer = instructions[i - 1];
                    if (producer.OpCode != OpCode.MakeFunction)
                    {
                        continue;
                    }

                    int functionIndex = producer.IntOperand;
                    if ((uint)functionIndex >= (uint)functions.Count)
                    {
                        continue;
                    }

                    var target = functions[functionIndex];
                    if (!candidates.TryGetValue(globalName, out var existing))
                    {
                        candidates[globalName] = target;
                    }
                    else if (!ReferenceEquals(existing, target))
                    {
                        ambiguous.Add(globalName);
                    }
                }
            }

            foreach (var name in ambiguous)
            {
                candidates.Remove(name);
            }

            _dynamicGlobalFunctionCandidates = candidates;
            return candidates;
        }

        private FunctionMetadata?[] ComputeInlineDynamicCallTargets(
            Instruction[] instructions,
            int[] depths)
        {
            var result = new FunctionMetadata?[instructions.Length];
            var candidates = GetDynamicGlobalFunctionCandidates();
            if (candidates.Count == 0)
            {
                return result;
            }

            for (int i = 0; i < instructions.Length; i++)
            {
                var instruction = instructions[i];
                if (instruction.OpCode != OpCode.CallDynamic)
                {
                    continue;
                }

                int argCount = instruction.IntOperand;
                int depthBefore = depths[i];
                if (depthBefore <= argCount)
                {
                    continue;
                }

                int funcSlot = depthBefore - argCount - 1;
                string? globalName = null;
                for (int k = i - 1; k >= 0; k--)
                {
                    int kd = depths[k];
                    if (kd < 0)
                    {
                        continue;
                    }

                    if (kd > funcSlot)
                    {
                        continue;
                    }

                    if (kd == funcSlot && instructions[k] is { OpCode: OpCode.LoadGlobal } load &&
                        load.Operand is string name)
                    {
                        globalName = name;
                    }

                    break;
                }

                if (globalName is null ||
                    !candidates.TryGetValue(globalName, out var target) ||
                    target.Parameters.Count != argCount ||
                    !CanInlineFunction(target, skipReceiver: false) ||
                    !CanGuardInlineDynamicParameters(target))
                {
                    continue;
                }

                result[i] = target;
            }

            return result;
        }

        private static bool CanGuardInlineDynamicParameters(FunctionMetadata target)
        {
            for (int i = 0; i < target.Parameters.Count; i++)
            {
                var kind = target.GetFastParameterTypeKind(i);
                if (kind is FunctionMetadata.FastParameterTypeKind.None
                    or FunctionMetadata.FastParameterTypeKind.Any
                    or FunctionMetadata.FastParameterTypeKind.Object
                    or FunctionMetadata.FastParameterTypeKind.Int
                    or FunctionMetadata.FastParameterTypeKind.Bool
                    or FunctionMetadata.FastParameterTypeKind.Char
                    or FunctionMetadata.FastParameterTypeKind.Double)
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        private void EmitGuardParameterKind(int argSlot, FunctionMetadata.FastParameterTypeKind kind, Label fallback)
        {
            if (kind is FunctionMetadata.FastParameterTypeKind.None
                or FunctionMetadata.FastParameterTypeKind.Any
                or FunctionMetadata.FastParameterTypeKind.Object)
            {
                return;
            }

            if (kind == FunctionMetadata.FastParameterTypeKind.Double)
            {
                var accept = _il.DefineLabel();
                EmitLoadKindAddress(argSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Double);
                _il.Emit(OpCodes.Beq, accept);
                EmitLoadKindAddress(argSlot);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                _il.Emit(OpCodes.Beq, accept);
                _il.Emit(OpCodes.Br, fallback);
                _il.MarkLabel(accept);
                return;
            }

            VmValueKind expected = kind switch
            {
                FunctionMetadata.FastParameterTypeKind.Int => VmValueKind.Int,
                FunctionMetadata.FastParameterTypeKind.Bool => VmValueKind.Bool,
                FunctionMetadata.FastParameterTypeKind.Char => VmValueKind.Char,
                _ => VmValueKind.Object
            };
            EmitLoadKindAddress(argSlot);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)expected);
            _il.Emit(OpCodes.Bne_Un, fallback);
        }

        private void EmitCompiledDynamicCall(int index, Instruction instruction, int argCount, int funcSlot)
        {
            var method = HCallDynamic[argCount];
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Ldarg_S, (byte)4);
            for (int k = 0; k <= argCount; k++)
            {
                _il.Emit(OpCodes.Ldloc, _stackLocals[funcSlot + k]);
            }

            _il.Emit(OpCodes.Call, method);
            _il.Emit(OpCodes.Stloc, _stackLocals[funcSlot]);
        }

        private bool TryEmitGuardedInlineDynamicCall(
            int index,
            Instruction instruction,
            FunctionMetadata target,
            int argCount,
            int funcSlot)
        {
            var fallback = _il.DefineLabel();
            var done = _il.DefineLabel();

            // 守卫：被调值必须是该目标函数元数据（无捕获环境的裸函数）。
            EmitLoadKindAddress(funcSlot);
            _il.Emit(OpCodes.Ldfld, KindField);
            _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Object);
            _il.Emit(OpCodes.Bne_Un, fallback);
            EmitLoadKindAddress(funcSlot);
            _il.Emit(OpCodes.Ldfld, ObjectRefField);
            EmitLoadStaticRef(target, typeof(FunctionMetadata));
            _il.Emit(OpCodes.Ceq);
            _il.Emit(OpCodes.Brfalse, fallback);

            for (int i = 0; i < argCount; i++)
            {
                EmitGuardParameterKind(funcSlot + 1 + i, target.GetFastParameterTypeKind(i), fallback);
            }

            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = funcSlot + 1 + i;
            }

            bool terminated = EmitInlineFunctionCore(
                target,
                instruction,
                sourceSlots,
                funcSlot,
                skipReceiver: false,
                done);
            if (!terminated)
            {
                EmitVoidResultToStackSlot(funcSlot);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(fallback);
            EmitCompiledDynamicCall(index, instruction, argCount, funcSlot);
            _il.MarkLabel(done);
            return true;
        }

        private void EmitCallInstruction(Instruction[] instructions, int index, int depth)
        {
            var instruction = instructions[index];
            var operands = (object[])instruction.Operand!;
            int argCount = (int)operands[0];
            int funcSlot = depth - argCount;

            if (TryGetDirectCallTargetForEmit(instruction, out var targetFunction, out var directArgCount,
                    out _, out _) &&
                argCount == directArgCount && argCount == targetFunction!.Parameters.Count &&
                argCount <= 8)
            {
                if (TryEmitInlineDirectCall(instruction, targetFunction, argCount, funcSlot))
                {
                    return;
                }
            }

            if (TryGetDirectCallTargetForEmit(instruction, out var directTargetFunction, out var directArgCount2,
                    out _, out _))
            {
                var directTarget = _compiled[directTargetFunction!];
                if (directTarget.FastParameterKinds is null ||
                    directArgCount2 != directTargetFunction!.Parameters.Count ||
                    directArgCount2 > 8)
                {
                    throw new UnsupportedCompiledFunctionException();
                }

                int refIndex = _staticRefs.Count;
                _staticRefs.Add(directTarget);
                _il.Emit(OpCodes.Ldarg_1);
                EmitLoadInstruction(index);
                _il.Emit(OpCodes.Ldarg_S, (byte)5);
                _il.Emit(OpCodes.Ldarg_S, (byte)4);
                _il.Emit(OpCodes.Ldarg_0);
                _il.Emit(OpCodes.Ldfld, CompiledStaticRefsField);
                _il.Emit(OpCodes.Ldc_I4, refIndex);
                _il.Emit(OpCodes.Ldelem_Ref);
                _il.Emit(OpCodes.Castclass, typeof(CompiledFunction));
                for (int k = 0; k < argCount; k++)
                {
                    _il.Emit(OpCodes.Ldloc, _stackLocals[funcSlot + k]);
                }

                _il.Emit(OpCodes.Call, HInvokeDirect[argCount]);
                _il.Emit(OpCodes.Stloc, _stackLocals[funcSlot]);
                return;
            }

            if (argCount > 4)
            {
                throw new UnsupportedCompiledFunctionException();
            }

            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Ldarg_S, (byte)4);
            _il.Emit(OpCodes.Ldarg_3);
            _il.Emit(OpCodes.Ldarg_2);
            for (int k = 0; k < argCount; k++)
            {
                _il.Emit(OpCodes.Ldloc, _stackLocals[funcSlot + k]);
            }

            _il.Emit(OpCodes.Call, HInvokeByName[argCount]);
            _il.Emit(OpCodes.Stloc, _stackLocals[funcSlot]);
        }

        private void EmitReturn(int index, int depth)
        {
            var returnType = _currentFunction!.ReturnType;
            bool hasReturnCheck = !string.IsNullOrEmpty(returnType) &&
                                  !returnType.Equals("void", StringComparison.OrdinalIgnoreCase) &&
                                  !returnType.Equals("any", StringComparison.OrdinalIgnoreCase) &&
                                  !returnType.Equals("object", StringComparison.OrdinalIgnoreCase);
            bool isFastInt = hasReturnCheck && returnType.Equals("int", StringComparison.OrdinalIgnoreCase);
            var returnLabel = _il.DefineLabel();

            if (isFastInt)
            {
                EmitLoadKindAddress(depth - 1);
                _il.Emit(OpCodes.Ldfld, KindField);
                _il.Emit(OpCodes.Ldc_I4, (int)VmValueKind.Int);
                _il.Emit(OpCodes.Beq, returnLabel);
                EmitValidateReturnCall(index, depth - 1);
                _il.MarkLabel(returnLabel);
            }
            else if (hasReturnCheck)
            {
                EmitValidateReturnCall(index, depth - 1);
            }

            _il.Emit(OpCodes.Ldarg_S, (byte)6);
            _il.Emit(OpCodes.Ldloc, _stackLocals[depth - 1]);
            _il.Emit(OpCodes.Stobj, typeof(VmValue));
            _il.Emit(OpCodes.Ldc_I4_1);
            _il.Emit(OpCodes.Ret);
        }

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

        private bool TryEmitInlineDirectCall(
            Instruction callInstruction,
            FunctionMetadata targetFunction,
            int argCount,
            int funcSlot)
        {
            if (!CanInlineFunction(targetFunction, skipReceiver: false))
            {
                return false;
            }

            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = funcSlot + i;
            }

            var done = _il.DefineLabel();
            bool terminated = EmitInlineFunctionCore(
                targetFunction,
                callInstruction,
                sourceSlots,
                funcSlot,
                skipReceiver: false,
                done);
            if (!terminated)
            {
                EmitVoidResultToStackSlot(funcSlot);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(done);
            return true;
        }

        private bool TryEmitGuardedInlineMethod(
            Instruction[] instructions,
            int index,
            int argCount,
            int receiverSlot)
        {
            string? className = _approxCallMethodReceiverClass[index];
            if (className is null)
            {
                return false;
            }

            var operands = (object[])instructions[index].Operand!;
            string methodName = (string)operands[1];
            if (!TryResolveInlineMethod(className, methodName, argCount, out var targetFunction) ||
                targetFunction is null)
            {
                return false;
            }

            ClassMetadata? cls = null;
            foreach (var candidate in _vm._bytecodeFile.Classes)
            {
                if (candidate.Name == className)
                {
                    cls = candidate;
                    break;
                }
            }

            if (cls is null)
            {
                return false;
            }

            var fallback = _il.DefineLabel();
            var done = _il.DefineLabel();

            _il.Emit(OpCodes.Ldloc, _stackLocals[receiverSlot]);
            EmitLoadStaticRef(cls, typeof(ClassMetadata));
            _il.Emit(OpCodes.Call, HReceiverMatchesClass);
            _il.Emit(OpCodes.Brfalse, fallback);

            var sourceSlots = new int[argCount];
            for (int i = 0; i < argCount; i++)
            {
                sourceSlots[i] = receiverSlot + i;
            }

            bool terminated = EmitInlineFunctionCore(
                targetFunction,
                instructions[index],
                sourceSlots,
                receiverSlot,
                skipReceiver: true,
                done);
            if (!terminated)
            {
                EmitVoidResultToStackSlot(receiverSlot);
                _il.Emit(OpCodes.Br, done);
            }

            _il.MarkLabel(fallback);
            _il.Emit(OpCodes.Ldarg_1);
            EmitLoadInstruction(index);
            _il.Emit(OpCodes.Ldarg_S, (byte)5);
            _il.Emit(OpCodes.Ldarg_S, (byte)4);
            for (int k = 0; k < argCount; k++)
            {
                _il.Emit(OpCodes.Ldloc, _stackLocals[receiverSlot + k]);
            }

            _il.Emit(OpCodes.Call, HCallMethod[argCount - 1]);
            _il.Emit(OpCodes.Stloc, _stackLocals[receiverSlot]);
            EmitRefreshConcurrencyFlag();
            _il.MarkLabel(done);
            return true;
        }

        private void EmitLoadInstruction(int index)
        {
            _il.Emit(OpCodes.Ldloc, _instructionsLocal);
            _il.Emit(OpCodes.Ldc_I4, index);
            _il.Emit(OpCodes.Ldelem_Ref);
        }
    }
}
