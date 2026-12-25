using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.CompiledRuntime.</summary>
public partial class VirtualMachine
{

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
            : FindClassModule(classMetadata)?.BytecodeFile ?? definingFile;
        var layout = GetOrBuildClassLayout(classMetadata, classFile);
        instruction.InlineCache = new NewObjectInlineCache(classMetadata, layout, _globalsOwnerId);
        var instance = AllocateObjectInstanceFromLayout(classMetadata, layout);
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

    internal VmValue CompiledValidateReturn(
        Instruction instruction,
        BytecodeFile definingFile,
        FunctionMetadata function,
        VmValue value)
    {
        if (!function.TryGetFastReturnTypeKind(out var retKind))
        {
            return value;
        }

        bool matched = retKind != FunctionMetadata.FastParameterTypeKind.Other &&
                       FastTypeMatches(retKind, value);
        if (matched || CheckTypeMatchInContext(function.ReturnType, value, instruction.SourceFile, definingFile))
        {
            return TryAttachFunctionSignature(value, function.ReturnType, out var annotatedValue)
                ? annotatedValue
                : value;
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
            return Mod(a, b, instruction);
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
        BytecodeFile definingFile,
        VmValue[] locals)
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
            _ => MatchDeclaredParameter(function, index, value, instruction, definingFile, locals)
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

    /// <summary>
    /// 校验类与函数类型形参，并为函数值附着声明的签名。类名按调用方文件的可见声明解析，
    /// 导入别名因此有效；从别的文件导入的函数，其形参类名在调用方不一定可见，再按类名匹配一次。
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool MatchDeclaredParameter(
        FunctionMetadata function,
        int index,
        VmValue value,
        Instruction instruction,
        BytecodeFile definingFile,
        VmValue[] locals)
    {
        var declaredType = function.ParameterTypes[index];
        if (IsInstanceOfMainFileClass(declaredType, value, definingFile))
        {
            return true;
        }

        if (!CheckTypeMatchInContext(declaredType, value, instruction.SourceFile, definingFile) &&
            (IsDeclaredIn(definingFile, function) || !CheckTypeMatch(declaredType, value)))
        {
            return false;
        }

        if (index < function.LocalCount && TryAttachFunctionSignature(value, declaredType, out var annotated))
        {
            locals[index] = annotated;
        }

        return true;
    }

    /// <summary>
    /// 主文件内声明的类及其子类按元数据身份匹配。命中时与完整的可见性解析结论相同，
    /// 但不遍历模块、不分配；未命中不代表类型不符。
    /// </summary>
    private bool IsInstanceOfMainFileClass(string typeName, VmValue value, BytecodeFile definingFile)
    {
        const int maxDepth = 32;
        if (!ReferenceEquals(definingFile, _bytecodeFile) || value.Kind != VmValueKind.Object ||
            value.ObjectRef is not BytecodeObjectInstance { Metadata: { } current } ||
            !_classByName.TryGetValue(typeName, out var declared))
        {
            return false;
        }

        for (var depth = 0; depth < maxDepth; depth++)
        {
            if (ReferenceEquals(current, declared))
            {
                return true;
            }

            // 祖先也必须是主文件自己的类，否则同名父类可能来自别的模块。
            if (string.IsNullOrEmpty(current.BaseClassName) ||
                !_classByName.TryGetValue(current.Name, out var own) || !ReferenceEquals(own, current) ||
                !_classByName.TryGetValue(current.BaseClassName, out var parent))
            {
                return false;
            }

            current = parent;
        }

        return false;
    }

    private bool IsDeclaredIn(BytecodeFile file, FunctionMetadata function) =>
        ReferenceEquals(file, _bytecodeFile)
            ? IsFunctionInMainBytecodeFile(function)
            : file.Functions.Contains(function);

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private VmValue InvokeCompiledPrepared(
        CompiledFunction target,
        VmValue[] rented,
        ClosureEnvironment? closureEnv,
        ConstantPool pool,
        BytecodeFile definingFile)
    {
        _delegateExecutions++;
        target.Tier?.CountEntry();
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
        _ = callInstruction;
        _ = skipReceiverValidation;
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
}
