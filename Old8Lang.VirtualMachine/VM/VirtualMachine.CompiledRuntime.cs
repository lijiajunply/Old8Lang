using System.Buffers;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 热点函数编译路径的运行时辅助方法。
/// 所有运行态值都从当前调用帧的 locals / closureEnv / constantPool 取得，
/// 不把任何宿主的变量值固化进共享动态代码。
/// </summary>
public partial class VirtualMachine
{
    private const string RequiredMarkerPrefix = Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix;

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
        if (function.VmCompiledCache is CompiledFunctionCacheEntry entry && entry.IsCurrent(function))
        {
            return entry.Compiled;
        }

        if (!_toolingEnabled && !_globalsState.IsConcurrent &&
            Environment.CurrentManagedThreadId == _ownerThreadId)
        {
            var instructions = function.GetInstructionArray();
            if (TryGetCompiledFunction(function, instructions, out var compiled))
            {
                return compiled;
            }
        }

        return null;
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

    internal void CompiledStoreGlobal(Instruction instruction, ClosureEnvironment? closureEnv, VmValue value)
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
            SetGlobalVmValue(varName, value);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal void CompiledAssertType(Instruction instruction, BytecodeFile definingFile, VmValue value)
    {
        if (instruction.Operand is object?[] { Length: >= 2 } fastOperands &&
            fastOperands[0] is string fastType)
        {
            if (fastType.Equals("int", StringComparison.OrdinalIgnoreCase))
            {
                if (value.Kind == VmValueKind.Int ||
                    (value.Kind == VmValueKind.Object &&
                     value.ObjectRef is Old8Lang.AST.Expression.Value.IntLangValue))
                {
                    return;
                }
            }
            else if (value.Kind == VmValueKind.Object &&
                     value.AsObject is BytecodeObjectInstance fastInstance &&
                     fastInstance.Metadata is not { IsBusinessExceptionClass: true } &&
                     fastInstance.Layout is { } fastLayout &&
                     fastType.AsSpan().IndexOfAny(ComplexTypeChars) < 0 &&
                     fastLayout.IsAssignableTo(fastType))
            {
                return;
            }
        }

        CompiledAssertTypeSlow(instruction, definingFile, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CompiledAssertTypeSlow(Instruction instruction, BytecodeFile definingFile, VmValue value)
    {
        var operands = (object[])instruction.Operand!;
        var typeName = (string)operands[0];
        var variableName = (string)operands[1];
        if (CheckTypeMatchInContext(typeName, value, instruction.SourceFile, definingFile))
        {
            return;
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
            CompiledAssertType(assertInstruction, definingFile, value);
        }

        CompiledStoreLocal(locals, localIndex, value);
    }

    internal void CompiledGuardedStoreGlobalCore(
        Instruction storeInstruction,
        Instruction assertInstruction,
        ClosureEnvironment? closureEnv,
        VmValue value,
        BytecodeFile definingFile)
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
            CompiledAssertType(assertInstruction, definingFile, value);
        }

        CompiledStoreGlobal(storeInstruction, closureEnv, value);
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

    internal VmValue CompiledLoadThis(Instruction instruction, ClosureEnvironment? closureEnv, VmValue[] locals)
    {
        if (closureEnv is { } env &&
            env.TryGetVmValue("this", out var capturedThis) &&
            !capturedThis.IsNull)
        {
            return capturedThis;
        }

        if (locals.Length > 0)
        {
            var thisVal = CompiledLoadLocal(locals, 0);
            if (!thisVal.IsNull)
            {
                return thisVal;
            }
        }

        throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledNewObject(Instruction instruction, BytecodeFile definingFile)
    {
        if (instruction.InlineCache is NewObjectInlineCache cached &&
            cached.OwnerId == _globalsOwnerId)
        {
            var layout = cached.Layout;
            var instance = AllocateObjectInstanceFromLayout(cached.Class, layout);
            if (layout.RequiresPropertyInitGuard)
            {
                BeginCompiledObjectInitialization(instance);
            }

            return VmValue.FromReference(instance);
        }

        return CompiledNewObjectSlow(instruction, definingFile);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue CompiledNewObjectSlow(Instruction instruction, BytecodeFile definingFile)
    {
        string className = (string)instruction.Operand!;
        ClassMetadata? classMetadata = null;
        foreach (var candidate in definingFile.Classes)
        {
            if (candidate.Name == className)
            {
                classMetadata = candidate;
                break;
            }
        }

        if (classMetadata is null && !TryResolveClassByName(className, out classMetadata))
        {
            throw new ClassNotFoundError(GetPosition(instruction), className);
        }

        var classFile = ReferenceEquals(definingFile, _bytecodeFile)
            ? _bytecodeFile
            : FindClassModule(classMetadata!)?.BytecodeFile ?? definingFile;
        var layout = GetOrBuildClassLayout(classMetadata!, classFile);
        instruction.InlineCache = new NewObjectInlineCache(classMetadata!, layout, _globalsOwnerId);
        var instance = AllocateObjectInstanceFromLayout(classMetadata!, layout);
        if (layout.RequiresPropertyInitGuard)
        {
            BeginCompiledObjectInitialization(instance);
        }

        return VmValue.FromReference(instance);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledGetField(Instruction instruction, BytecodeFile definingFile, VmValue receiver)
    {
        if (TryGetCachedField(instruction, receiver, out var cachedValue))
        {
            return cachedValue;
        }

        return CompiledGetFieldSlow(instruction, receiver);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private bool TryGetCachedField(Instruction instruction, VmValue receiver, out VmValue value)
    {
        if (instruction.InlineCache is FieldAccessInlineCache fieldCache &&
            receiver.Kind == VmValueKind.Object &&
            receiver.AsObject is BytecodeObjectInstance bytecodeObj &&
            bytecodeObj.Metadata is { } metadata)
        {
            var entry = fieldCache.Lookup(metadata, _globalsOwnerId);
            if (entry is { IsStatic: false, Access: AccessModifier.Public })
            {
                if (entry.SlotIndex >= 0 && bytecodeObj.SlotCount > 0 && !bytecodeObj.HasFieldsDictionary)
                {
                    value = bytecodeObj.GetSlotUnchecked(entry.SlotIndex);
                    return true;
                }

                if (bytecodeObj.TryGetFieldVmValue((string)instruction.Operand!, out value))
                {
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue CompiledGetFieldSlow(Instruction instruction, VmValue receiver)
    {
        var stack = Stack;
        int baseline = stack.Count;
        try
        {
            stack.Push(receiver);
            ExecuteExceptionOperation(instruction, null!);
            return stack.Pop();
        }
        finally
        {
            while (stack.Count > baseline)
            {
                stack.PopDiscard();
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal void CompiledSetField(Instruction instruction, BytecodeFile definingFile, VmValue receiver, VmValue value)
    {
        if (TrySetCachedField(instruction, receiver, value))
        {
            return;
        }

        CompiledSetFieldSlow(instruction, receiver, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private bool TrySetCachedField(Instruction instruction, VmValue receiver, VmValue value)
    {
        if (instruction.InlineCache is FieldAccessInlineCache setFieldCache &&
            receiver.Kind == VmValueKind.Object &&
            receiver.AsObject is BytecodeObjectInstance bytecodeObj &&
            bytecodeObj.Metadata is { } metadata)
        {
            var entry = setFieldCache.Lookup(metadata, _globalsOwnerId);
            if (entry is { IsStatic: false, Access: AccessModifier.Public } &&
                entry.FastTypeKind != FunctionMetadata.FastParameterTypeKind.Other)
            {
                if (entry.FastTypeKind == FunctionMetadata.FastParameterTypeKind.None ||
                    FastTypeMatches(entry.FastTypeKind, value))
                {
                    if (entry.SlotIndex >= 0 && bytecodeObj.SlotCount > 0)
                    {
                        if (!bytecodeObj.HasFieldsDictionary)
                        {
                            bytecodeObj.SetSlotUnchecked(entry.SlotIndex, value);
                        }
                        else
                        {
                            bytecodeObj.SetFieldSlotValue(entry.SlotIndex, (string)instruction.Operand!, value);
                        }

                        return true;
                    }

                    if (bytecodeObj.TrySetFieldVmValue((string)instruction.Operand!, value))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CompiledSetFieldSlow(Instruction instruction, VmValue receiver, VmValue value)
    {
        var stack = Stack;
        int baseline = stack.Count;
        try
        {
            stack.Push(receiver);
            stack.Push(value);
            ExecuteExceptionOperation(instruction, null!);
        }
        finally
        {
            while (stack.Count > baseline)
            {
                stack.PopDiscard();
            }
        }
    }

    internal VmValue CompiledGetIndex(Instruction instruction, BytecodeFile definingFile, VmValue collectionValue,
        VmValue indexValue)
    {
        if (collectionValue.Kind == VmValueKind.Object)
        {
            var collection = collectionValue.AsObject;
            if (collection is List<object?> list && indexValue.Kind == VmValueKind.Int)
            {
                int index = indexValue.AsInt;
                if (index < 0) index += list.Count;
                if ((uint)index < (uint)list.Count)
                {
                    return VmValue.FromObject(list[index]);
                }
            }
            else if (collection is object?[] array && indexValue.Kind == VmValueKind.Int)
            {
                int index = indexValue.AsInt;
                if (index < 0) index += array.Length;
                if ((uint)index < (uint)array.Length)
                {
                    return VmValue.FromObject(array[index]);
                }
            }
            else if (collection is Dictionary<object, object?> dictionary)
            {
                var key = indexValue.ToObject();
                if (key is not null && dictionary.TryGetValue(key, out var dictValue))
                {
                    return VmValue.FromObject(dictValue);
                }
            }
            else if (collection is string text && indexValue.Kind == VmValueKind.Int)
            {
                int index = indexValue.AsInt;
                if (index < 0) index += text.Length;
                if ((uint)index < (uint)text.Length)
                {
                    return VmValue.FromChar(text[index]);
                }
            }
        }

        var stack = Stack;
        int baseline = stack.Count;
        try
        {
            stack.Push(collectionValue);
            stack.Push(indexValue);
            ExecuteContainerOperation(instruction);
            return stack.Pop();
        }
        finally
        {
            while (stack.Count > baseline)
            {
                stack.PopDiscard();
            }
        }
    }

    internal VmValue CompiledMakeFunction(Instruction instruction, BytecodeFile definingFile)
    {
        int funcIndex = instruction.IntOperand;
        if ((uint)funcIndex >= (uint)definingFile.Functions.Count)
        {
            throw new IndexError(GetPosition(instruction), $"无效的函数索引: {funcIndex}");
        }

        return VmValue.FromReference(definingFile.Functions[funcIndex]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledMakeClosure(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue[] locals,
        ClosureEnvironment? closureEnv)
    {
        if (instruction.InlineCache is MakeClosureTemplateCache cached &&
            cached.OwnerId == _globalsOwnerId)
        {
            return CreateCompiledClosure(cached, pool, locals, closureEnv);
        }

        return CompiledMakeClosureSlow(instruction, definingFile, pool, locals, closureEnv);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue CompiledMakeClosureSlow(
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        VmValue[] locals,
        ClosureEnvironment? closureEnv)
    {
        var template = GetCompiledMakeClosureTemplate(instruction, definingFile);
        return CreateCompiledClosure(template, pool, locals, closureEnv);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    internal VmValue CompiledMakeClosureSingleInline(
        ref VmValue capturedLocal,
        Instruction instruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv)
    {
        var template = instruction.InlineCache is MakeClosureTemplateCache cached &&
                       cached.OwnerId == _globalsOwnerId
            ? cached
            : GetCompiledMakeClosureTemplate(instruction, definingFile);
        var cell = UpValueCell.Box(ref capturedLocal);
        var env = new ClosureEnvironment(template.LocalCapturedNames, cell, closureEnv);
        return VmValue.FromReference(new ClosureValue(template.Function, env, pool));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private MakeClosureTemplateCache GetCompiledMakeClosureTemplate(
        Instruction instruction,
        BytecodeFile definingFile)
    {
        var operands = (object[])instruction.Operand!;
        int funcIndex = (int)operands[0];
        int capturedVarCount = (int)operands[1];
        if ((uint)funcIndex >= (uint)definingFile.Functions.Count)
        {
            throw new IndexError(GetPosition(instruction), $"无效的函数索引: {funcIndex}");
        }

        var funcMeta = definingFile.Functions[funcIndex];
        var localCapturedNamesList = new List<string>();
        var localCaptureOperandsList = new List<int>();
        for (int i = 0; i < capturedVarCount; i++)
        {
            int baseIndex = 2 + i * 3;
            if ((int)operands[baseIndex] == 0)
            {
                localCapturedNamesList.Add((string)operands[baseIndex + 2]);
                localCaptureOperandsList.Add((int)operands[baseIndex + 1]);
            }
        }

        var names = localCapturedNamesList.ToArray();
        var localCaptureOperands = localCaptureOperandsList.ToArray();
        var frozen = ClosureEnvironment.BuildSharedFrozenIndex(names);
        var template = new MakeClosureTemplateCache(
            funcMeta,
            names,
            localCaptureOperands,
            frozen,
            _globalsOwnerId);
        instruction.InlineCache = template;
        return template;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private static VmValue CreateCompiledClosure(
        MakeClosureTemplateCache template,
        ConstantPool pool,
        VmValue[] locals,
        ClosureEnvironment? closureEnv)
    {
        var captureOperands = template.LocalCaptureOperands;
        ClosureEnvironment createdEnv;
        if (captureOperands.Length == 0)
        {
            createdEnv = closureEnv == null
                ? ClosureEnvironment.Empty
                : new ClosureEnvironment([], [], null, closureEnv);
        }
        else if (captureOperands.Length == 1)
        {
            var singleCell = UpValueCell.Box(ref locals[captureOperands[0]]);
            createdEnv = new ClosureEnvironment(
                template.LocalCapturedNames,
                singleCell,
                closureEnv);
        }
        else
        {
            var cells = new UpValueCell[captureOperands.Length];
            for (int i = 0; i < captureOperands.Length; i++)
            {
                cells[i] = UpValueCell.Box(ref locals[captureOperands[i]]);
            }

            createdEnv = new ClosureEnvironment(
                template.LocalCapturedNames,
                cells,
                template.FrozenIndex,
                closureEnv);
        }

        return VmValue.FromReference(new ClosureValue(template.Function, createdEnv, pool));
    }

    internal void CompiledMarkAnnotationActive(Instruction instruction, ClosureEnvironment? closureEnv)
    {
        if (instruction.Operand is not string name)
        {
            throw new InvalidOperationException("内部错误：局部 MarkAnnotationActive 未编译");
        }

        if (closureEnv is { } env && env.HasCapturedBinding(name))
        {
            env.MarkAnnotationActive(name);
        }
        else
        {
            _globalsState.ClearedAnnotations.TryRemove(name, out _);
        }
    }

    internal void CompiledValidateReturn(
        Instruction instruction,
        BytecodeFile definingFile,
        FunctionMetadata function,
        VmValue value)
    {
        if (!function.TryGetFastReturnTypeKind(out var retKind))
        {
            return;
        }

        bool matched = retKind != FunctionMetadata.FastParameterTypeKind.Other &&
                       FastTypeMatches(retKind, value);
        if (matched || CheckTypeMatchInContext(function.ReturnType, value, instruction.SourceFile, definingFile))
        {
            return;
        }

        throw new TypeError(
            GetPosition(instruction),
            function.ReturnType,
            GetValueTypeName(value),
            $"函数 '{function.Name}' 返回值类型不匹配");
    }

    internal VmValue CompiledMod(Instruction instruction, VmValue a, VmValue b)
    {
        try
        {
            return Mod(a, b);
        }
        catch (DivideByZeroException)
        {
            throw new ZeroDivisionError(GetPosition(instruction));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private void ValidateCompiledArgument(
        FunctionMetadata.FastParameterTypeKind[] kinds,
        FunctionMetadata function,
        int index,
        VmValue value,
        Instruction instruction,
        BytecodeFile definingFile)
    {
        var kind = kinds[index];
        if (kind == FunctionMetadata.FastParameterTypeKind.None)
        {
            return;
        }

        bool matched = kind switch
        {
            FunctionMetadata.FastParameterTypeKind.Int => value.Kind == VmValueKind.Int,
            FunctionMetadata.FastParameterTypeKind.Double => value.Kind is VmValueKind.Double or VmValueKind.Int,
            FunctionMetadata.FastParameterTypeKind.String =>
                value.Kind == VmValueKind.Null ||
                (value.Kind == VmValueKind.Object &&
                 value.ObjectRef is null or string or NullLangValue),
            FunctionMetadata.FastParameterTypeKind.Bool => value.Kind == VmValueKind.Bool,
            FunctionMetadata.FastParameterTypeKind.Char => value.Kind == VmValueKind.Char,
            FunctionMetadata.FastParameterTypeKind.Any => true,
            FunctionMetadata.FastParameterTypeKind.Object => true,
            _ => CheckTypeMatchInContext(function.ParameterTypes[index], value, instruction.SourceFile, definingFile)
        };

        if (matched)
        {
            return;
        }

        var expectedType = function.ParameterTypes[index];
        var actualType = GetValueTypeName(value);
        var paramName = index < function.Parameters.Count ? function.Parameters[index] : $"参数{index}";
        throw new TypeError(
            GetPosition(instruction),
            expectedType,
            actualType,
            $"参数 '{paramName}' 类型不匹配");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPrepared(
        CompiledFunction target,
        VmValue[] rented,
        ClosureEnvironment? closureEnv,
        ConstantPool pool,
        BytecodeFile definingFile)
    {
        bool hasValue = target.Body(target, this, rented, closureEnv, pool, definingFile, out var result);
        return hasValue ? result : VmValue.FromReference(VoidLangValue.Instance);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled0(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (validateTypes && target.FastParameterKinds is { } kinds && kinds.Length > 0)
            {
                // 无参数调用不应进入参数检查
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled1(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled2(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled3(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled4(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled5(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled6(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
                if (localCount > 5) rented[5] = a5;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled7(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
                if (localCount > 5) rented[5] = a5;
                if (localCount > 6) rented[6] = a6;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 6, a6, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiled8(
        CompiledFunction target,
        Instruction callInstruction,
        BytecodeFile definingFile,
        ConstantPool pool,
        ClosureEnvironment? closureEnv,
        bool validateTypes,
        bool skipReceiverValidation,
        VmValue a0,
        VmValue a1,
        VmValue a2,
        VmValue a3,
        VmValue a4,
        VmValue a5,
        VmValue a6,
        VmValue a7)
    {
        var function = target.Function;
        int localCount = function.LocalCount;
        var rented = RentLocalsBuffer(localCount);
        try
        {
            if (localCount > 0)
            {
                rented[0] = a0;
                if (localCount > 1) rented[1] = a1;
                if (localCount > 2) rented[2] = a2;
                if (localCount > 3) rented[3] = a3;
                if (localCount > 4) rented[4] = a4;
                if (localCount > 5) rented[5] = a5;
                if (localCount > 6) rented[6] = a6;
                if (localCount > 7) rented[7] = a7;
            }

            if (validateTypes && target.FastParameterKinds is { } kinds)
            {
                if (!skipReceiverValidation) ValidateCompiledArgument(kinds, function, 0, a0, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 1, a1, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 2, a2, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 3, a3, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 4, a4, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 5, a5, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 6, a6, callInstruction, definingFile);
                ValidateCompiledArgument(kinds, function, 7, a7, callInstruction, definingFile);
            }

            return InvokeCompiledPrepared(target, rented, closureEnv, pool, definingFile);
        }
        finally
        {
            ReturnCompiledLocals(rented, localCount);
        }
    }

}
