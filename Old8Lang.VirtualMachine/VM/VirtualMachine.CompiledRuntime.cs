using System.Buffers;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 热点函数编译路径的运行时辅助方法。
/// 所有运行态值都从当前调用帧的 locals / closureEnv / constantPool 取得，
/// 不把任何宿主的变量值固化进共享动态代码。
/// </summary>
public partial class VirtualMachine
{
    private const string RequiredMarkerPrefix = AST.PropertyRuntime.RequiredMarkerPrefix;

    internal sealed class CompiledFunctionCacheEntry(
        List<Instruction> sourceList,
        int instructionCount,
        Instruction[] instructionArray,
        CompiledFunction? compiled)
    {
        public readonly List<Instruction> SourceList = sourceList;
        public readonly int InstructionCount = instructionCount;
        public readonly Instruction[] InstructionArray = instructionArray;
        public readonly CompiledFunction? Compiled = compiled;

        public bool IsCurrent(FunctionMetadata function) =>
            ReferenceEquals(SourceList, function.Instructions) &&
            InstructionCount == function.Instructions.Count;
    }

    internal sealed class CompiledFunction
    {
        public FunctionMetadata Function = null!;
        public Instruction[] Instructions = null!;
        public CompiledFunctionBody Body = null!;
        public FunctionMetadata.FastParameterTypeKind[]? FastParameterKinds;
        public bool HasUpValueLocals;
        public object?[] StaticRefs = [];

        /// <summary>可共享方法体的直接调用目标；方法体按下标读取，每个虚拟机绑定自己的目标。</summary>
        public CompiledFunction[] DirectTargets = [];

        /// <summary>方法体只嵌入字节码元数据，可供其他虚拟机采用；只在共享构建时检查。</summary>
        public bool EmbedsOnlyMetadata;

        /// <summary>自适应策略下所属函数的分层状态；共享的即时编译产物恒为 null。</summary>
        public FunctionTierState? Tier;

        /// <summary>调用前是否探测宿主栈空间；纯基本类型叶子函数不可能递归或回调用户代码。</summary>
        public bool RequiresCallStackCheck = true;

        /// <summary>已内联进本委托的函数版本；任一失效则整个委托失效。</summary>
        public BytecodeVersion[] Dependencies = [];

        public bool HasCurrentDependencies
        {
            get
            {
                foreach (ref readonly var dependency in Dependencies.AsSpan())
                {
                    if (!dependency.IsCurrent)
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }

    internal delegate bool CompiledFunctionBody(
        CompiledFunction self,
        VirtualMachine vm,
        VmValue[] locals,
        ClosureEnvironment? closureEnv,
        ConstantPool constantPool,
        BytecodeFile definingFile,
        out VmValue returnValue);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal CompiledFunction? GetCompiledFunctionCached(FunctionMetadata function)
    {
        // 只由正在执行的委托经调用辅助方法进入；资格检查仍须先于缓存命中。
        if (!CanStayInCompiledCode())
        {
            return null;
        }

        if (_tiers is { } tiers)
        {
            return tiers.Find(function)?.FindDirectlyEnterable();
        }

        if (function.VmCompiledCache is CompiledFunctionCacheEntry entry && entry.IsCurrent(function))
        {
            return entry.Compiled;
        }

        return TryGetCompiledFunction(function, function.GetInstructionArray(), out var compiled) ? compiled : null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private static void ReturnCompiledLocals(VmValue[] locals, int localCount)
    {
        if (localCount <= 0 || locals.Length == 0)
        {
            return;
        }

        Array.Clear(locals, 0, Math.Min(localCount, locals.Length));
        if (locals.Length == ThreadLocalLocalsBucketSize)
        {
            var pool = s_threadLocalsPool ??= new Stack<VmValue[]>(32);
            if (pool.Count < 32)
            {
                pool.Push(locals);
            }

            return;
        }

        ArrayPool<VmValue>.Shared.Return(locals, clearArray: false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal static VmValue CompiledGetVoidValue() => VmValue.FromReference(VoidLangValue.Instance);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal static bool CompiledReceiverMatchesClass(VmValue receiver, ClassMetadata expected) =>
        receiver.Kind == VmValueKind.Object &&
        receiver.AsObject is BytecodeObjectInstance instance &&
        ReferenceEquals(instance.Metadata, expected);

    internal void CompiledThrowArgumentMismatch(
        Instruction callInstruction,
        BytecodeFile definingFile,
        FunctionMetadata function,
        int index,
        VmValue value)
    {
        var expectedType = index < function.ParameterTypes.Count ? function.ParameterTypes[index] : "";
        var actualType = GetValueTypeName(value);
        var paramName = index < function.Parameters.Count ? function.Parameters[index] : $"参数{index}";
        throw new TypeError(
            GetPosition(callInstruction),
            expectedType,
            actualType,
            $"参数 '{paramName}' 类型不匹配");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal static VmValue CompiledLoadLocal(VmValue[] locals, int index)
    {
        var value = locals[index];
        return value.Kind == VmValueKind.UpValue ? value.AsUpValue.Value : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal static void CompiledStoreLocal(VmValue[] locals, int index, VmValue value)
    {
        if (locals[index].Kind == VmValueKind.UpValue)
        {
            locals[index].AsUpValue.Value = value;
        }
        else
        {
            locals[index] = value;
        }
    }

    internal VmValue CompiledLoadGlobal(Instruction instruction, ClosureEnvironment? closureEnv, BytecodeFile definingFile)
    {
        var varName = (string)instruction.Operand!;
        if (closureEnv is { IsEmpty: false })
        {
            int hint = instruction.CachedClosureSlotIndex;
            if (hint >= 0 && closureEnv.TryGetLocalVmValueByHint(hint, varName, out var hinted))
            {
                return hinted;
            }

            if (closureEnv.TryGetLocalIndex(varName, out var foundIdx))
            {
                instruction.CachedClosureSlotIndex = foundIdx;
                return closureEnv.GetLocalVmValue(foundIdx);
            }

            return ResolveGlobalVmValue(closureEnv, varName, instruction);
        }

        var slot = instruction.CachedGlobalSlot;
        if (slot == null || slot.Owner != _globalsOwnerId)
        {
            if (!_globals.ContainsKey(varName) &&
                TryResolveDefiningFileClass(definingFile, varName, out var localClass))
            {
                return VmValue.FromReference(localClass);
            }

            slot = ResolveGlobalSlot(varName, instruction);
            instruction.CachedGlobalSlot = slot;
        }

        return slot.GetValue();
    }

    private static bool TryResolveDefiningFileClass(BytecodeFile definingFile, string className,
        out ClassMetadata? metadata)
    {
        foreach (var candidate in definingFile.Classes)
        {
            if (candidate.Name == className)
            {
                metadata = candidate;
                return true;
            }
        }

        metadata = null;
        return false;
    }

    internal void CompiledStoreGlobal(Instruction instruction, ClosureEnvironment? closureEnv, VmValue value,
        bool fromNested)
    {
        var varName = (string)instruction.Operand!;
        if (closureEnv is null or { IsEmpty: true })
        {
            var slot = instruction.CachedGlobalSlot;
            if (slot == null || slot.Owner != _globalsOwnerId)
            {
                slot = GetOrCreateGlobalSlot(varName);
                instruction.CachedGlobalSlot = slot;
            }

            slot.SetValue(value);
            slot.LastStoreLine = instruction.LineNumber ?? 0;
            slot.LastStoreColumn = instruction.ColumnNumber ?? 0;
            slot.LastStoreFromNested = fromNested;
            if (_importedGlobalAliases.Count != 0)
            {
                ClearImportedGlobalAlias(varName);
            }

            return;
        }

        int hint = instruction.CachedClosureSlotIndex;
        if (hint >= 0 && closureEnv.TrySetLocalVmValueByHint(hint, varName, value))
        {
            return;
        }

        if (closureEnv.TryGetLocalIndex(varName, out var foundIdx))
        {
            instruction.CachedClosureSlotIndex = foundIdx;
            closureEnv.GetLocalCell(foundIdx).Value = value;
            return;
        }

        if (!closureEnv.TrySetVmValue(varName, value))
        {
            SetGlobalVmValueAt(varName, value, instruction, fromNested);
        }
    }

    private readonly Dictionary<string, bool> _simpleNullAcceptedTypes = new(StringComparer.Ordinal);

    private static bool IsSimpleTypeName(string typeName)
    {
        if (typeName.Length == 0) return false;
        var first = typeName[0];
        if (!char.IsLetter(first) && first != '_') return false;
        for (var i = 1; i < typeName.Length; i++)
        {
            var c = typeName[i];
            if (!char.IsLetterOrDigit(c) && c != '_') return false;
        }

        return true;
    }

    private bool SimpleTypeAcceptsNull(string typeName)
    {
        if (_simpleNullAcceptedTypes.TryGetValue(typeName, out var cached))
            return cached;

        bool accepted;
        switch (typeName)
        {
            case "int":
            case "double":
            case "bool":
            case "char":
            case "byte":
            case "sbyte":
            case "short":
            case "ushort":
            case "uint":
            case "long":
            case "ulong":
            case "float":
            case "decimal":
                accepted = false;
                break;
            case "string":
            case "object":
            case "any":
            case "void":
            case "null":
            case "list":
            case "array":
            case "dict":
            case "dictionary":
            case "tuple":
            case "function":
            case "async_func":
            case "cancellationtoken":
            case "cancellationtokensource":
                accepted = true;
                break;
            default:
                accepted = IsKnownVmTypeName(typeName);
                break;
        }

        _simpleNullAcceptedTypes[typeName] = accepted;
        return accepted;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledAssertType(Instruction instruction, BytecodeFile definingFile, VmValue value)
    {
        if (instruction.Operand is object?[] { Length: >= 2 } fastOperands &&
            fastOperands[0] is string fastType)
        {
            if (fastType.Equals("int", StringComparison.OrdinalIgnoreCase))
            {
                if (value.Kind == VmValueKind.Int ||
                    (value.Kind == VmValueKind.Object &&
                     value.ObjectRef is IntLangValue))
                {
                    return value;
                }
            }
            else if (value.Kind == VmValueKind.Null &&
                     IsSimpleTypeName(fastType) &&
                     SimpleTypeAcceptsNull(fastType))
            {
                return value;
            }
            else if (value.Kind == VmValueKind.Object &&
                     value.AsObject is BytecodeObjectInstance fastInstance &&
                     fastInstance.Metadata is not { IsBusinessExceptionClass: true } &&
                     fastInstance.Layout is { } fastLayout &&
                     fastType.AsSpan().IndexOfAny(ComplexTypeChars) < 0 &&
                     !NeedsVisibleClassResolution(fastType) &&
                     fastLayout.IsAssignableTo(fastType))
            {
                return value;
            }
        }

        return CompiledAssertTypeSlow(instruction, definingFile, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue CompiledAssertTypeSlow(Instruction instruction, BytecodeFile definingFile, VmValue value)
    {
        var operands = (object[])instruction.Operand!;
        var typeName = (string)operands[0];
        var variableName = (string)operands[1];
        if (CheckTypeMatchInContext(typeName, value, instruction.SourceFile, definingFile))
        {
            value = CoerceDoubleVmValue(typeName, value);
            TypeAliasRuntime.ValidateValueAt(typeName,
                StructuralPatternRuntime.ToLangValue(value.ToObject()),
                GetPosition(instruction), $"变量 '{variableName}'");
            if (value.Kind == VmValueKind.Object)
            {
                NativeNullableListTypeStore.RegisterValidated(value.ObjectRef, typeName);
                Old8Lang.Execution.NativeListElementAnnotationStore.RegisterValidated(
                    value.ObjectRef, typeName);
            }
            return TryAttachFunctionSignature(value, typeName, out var annotatedValue) ? annotatedValue : value;
        }

        var actualType = GetValueTypeName(value);
        throw new TypeError(
            GetPosition(instruction),
            $"变量 '{variableName}' 类型不匹配: 期望 {typeName}，但得到 {actualType}");
    }

    internal void CompiledGuardedStoreLocal(
        Instruction assertInstruction,
        int localIndex,
        VmValue value,
        BytecodeFile definingFile,
        VmValue[] locals)
    {
        var slot = locals[localIndex];
        bool cleared = slot.Kind == VmValueKind.UpValue && slot.AsUpValue.AnnotationCleared;
        if (!cleared)
        {
            value = CompiledAssertType(assertInstruction, definingFile, value);
        }

        CompiledStoreLocal(locals, localIndex, value);
    }

    internal void CompiledGuardedStoreGlobalCore(
        Instruction storeInstruction,
        Instruction assertInstruction,
        ClosureEnvironment? closureEnv,
        VmValue value,
        BytecodeFile definingFile,
        bool fromNested)
    {
        var operands = (object[])assertInstruction.Operand!;
        var variableName = (string)operands[1];
        bool cleared;
        if (closureEnv is { } env && env.HasCapturedBinding(variableName))
        {
            cleared = env.IsAnnotationCleared(variableName);
        }
        else
        {
            cleared = _globalsState.ClearedAnnotations.ContainsKey(variableName);
        }

        if (!cleared)
        {
            value = CompiledAssertType(assertInstruction, definingFile, value);
        }

        CompiledStoreGlobal(storeInstruction, closureEnv, value, fromNested);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal void CompiledValidateRequired(Instruction instruction, VmValue value)
    {
        if (value.Kind == VmValueKind.Object &&
            value.AsObject is BytecodeObjectInstance fastInstance &&
            fastInstance.Layout is { } fastLayout &&
            fastLayout.RequiredMarkerSlotIndices.Length == 0 &&
            !fastLayout.RequiresPropertyInitGuard)
        {
            return;
        }

        CompiledValidateRequiredSlow(instruction, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CompiledValidateRequiredSlow(Instruction instruction, VmValue value)
    {
        if (value.Kind != VmValueKind.Object ||
            value.AsObject is not BytecodeObjectInstance checkInstance)
        {
            return;
        }

        if (checkInstance.Layout is { } checkLayout)
        {
            var requiredSlots = checkLayout.RequiredMarkerSlotIndices;
            if (requiredSlots.Length > 0 && checkInstance.SlotCount > 0)
            {
                var fieldNames = checkLayout.FieldNames;
                for (int i = 0; i < requiredSlots.Length; i++)
                {
                    int slot = requiredSlots[i];
                    var markerVal = checkInstance.GetSlotUnchecked(slot);
                    if (markerVal.Kind == VmValueKind.Bool && markerVal.AsBool)
                    {
                        var name = fieldNames[slot];
                        throw new InvalidOperationError(GetPosition(instruction),
                            $"缺少必填属性 '{name[RequiredMarkerPrefix.Length..]}'");
                    }
                }
            }

            EndCompiledObjectInitialization(checkInstance);
            return;
        }

        if (checkInstance.HasFieldsDictionary)
        {
            foreach (var (name, fieldValue) in checkInstance.Fields)
            {
                if (name.StartsWith(RequiredMarkerPrefix, StringComparison.Ordinal) &&
                    fieldValue is true)
                {
                    throw new InvalidOperationError(GetPosition(instruction),
                        $"缺少必填属性 '{name[RequiredMarkerPrefix.Length..]}'");
                }
            }
        }

        EndCompiledObjectInitialization(checkInstance);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void BeginCompiledObjectInitialization(object instance)
    {
        var callStack = CallStack;
        if (callStack.Count > 0)
        {
            callStack.Peek().BeginObjectInitialization(0, instance);
        }
        else
        {
            PropertyInitGuard.Begin(instance);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EndCompiledObjectInitialization(object instance)
    {
        var callStack = CallStack;
        if (callStack.Count > 0)
        {
            callStack.Peek().EndObjectInitialization(instance);
        }
        else
        {
            PropertyInitGuard.End(instance);
        }
    }

    internal bool FunctionMayHaveClosureEnvironment(FunctionMetadata function)
    {
        if (function.VmMayHaveClosureEnvironment is { } cached)
        {
            return cached;
        }

        bool result = function.NeedsClosureEnvironment;
        if (!result)
        {
            int index = -1;
            for (int i = 0; i < _bytecodeFile.Functions.Count; i++)
            {
                if (ReferenceEquals(_bytecodeFile.Functions[i], function))
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                foreach (var caller in _bytecodeFile.Functions)
                {
                    var instructions = caller.Instructions;
                    for (int i = 0; i < instructions.Count; i++)
                    {
                        var ins = instructions[i];
                        if (ins.OpCode != OpCode.MakeClosure)
                        {
                            continue;
                        }

                        if (ins.Operand is object[] operands && operands.Length > 0 &&
                            operands[0] is int targetIndex && targetIndex == index)
                        {
                            result = true;
                            break;
                        }
                    }

                    if (result)
                    {
                        break;
                    }
                }
            }
        }

        function.VmMayHaveClosureEnvironment = result;
        return result;
    }
}
