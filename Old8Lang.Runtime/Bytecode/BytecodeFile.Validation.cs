using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeFile
{
    private static string? EmptyToNull(string text) => string.IsNullOrEmpty(text) ? null : text;

    /// <summary>
    /// 2.4/2.5 把非常量字段默认值写成 DefaultValueIndex = -1 并编译了
    /// <c>&lt;field_default:声明者.字段&gt;</c> 函数；读入后按函数名精确认回延迟标记。
    /// </summary>
    private static void NormalizeLegacyDeferredFieldMarkers(BytecodeFile file)
    {
        var functionNames = new HashSet<string>(
            file.Functions.Select(static function => function.Name), StringComparer.Ordinal);
        void Normalize(List<FieldMetadata> fields, string ownerName)
        {
            foreach (var field in fields)
            {
                if (field.DefaultValueIndex >= 0) continue;
                if (functionNames.Contains($"<field_default:{ownerName}.{field.Name}>"))
                    field.DefaultValueIndex = FieldMetadata.DeferredFieldInitializerMarker;
            }
        }

        foreach (var cls in file.Classes)
        {
            Normalize(cls.Fields, cls.Name);
            Normalize(cls.StaticFields, cls.Name);
        }

        foreach (var mixin in file.Mixins)
            Normalize(mixin.Fields, mixin.Name);
    }

    /// <summary>
    /// 执行前拒绝损坏/越界的字节码与元数据。
    /// </summary>
    public void ValidateStructure()
    {
        if (EntryPointIndex < -1 || EntryPointIndex >= Functions.Count ||
            (Functions.Count > 0 && EntryPointIndex < 0))
            throw new InvalidDataException($"入口点索引越界: {EntryPointIndex}，函数数 {Functions.Count}");

        foreach (var function in Functions)
            ValidateFunction(function, ModuleName ?? "<main>");

        foreach (var classMetadata in Classes)
        {
            ValidateFields(classMetadata.Fields, classMetadata.Name);
            ValidateFields(classMetadata.StaticFields, classMetadata.Name);
            foreach (var method in classMetadata.Methods)
                ValidateFunction(method.Function, classMetadata.Name);
            foreach (var method in classMetadata.StaticMethods)
                ValidateFunction(method.Function, classMetadata.Name);
        }

        foreach (var mixin in Mixins)
        {
            ValidateFields(mixin.Fields, mixin.Name);
            foreach (var method in mixin.Methods)
                ValidateFunction(method.Function, mixin.Name);
        }

        foreach (var extension in Extensions)
        {
            foreach (var method in extension.Methods)
                ValidateFunction(method, extension.TargetTypeName);
        }
    }

    private void ValidateFields(List<FieldMetadata> fields, string owner)
    {
        foreach (var field in fields)
        {
            var index = field.DefaultValueIndex;
            if (index is -1 or FieldMetadata.DeferredFieldInitializerMarker) continue;
            if ((uint)index >= (uint)ConstantPool.Count)
                throw new InvalidDataException(
                    $"字段默认值常量索引越界: {owner}.{field.Name} {index}/{ConstantPool.Count}");
        }
    }

    private void ValidateFunction(FunctionMetadata function, string owner)
    {
        int instructionCount = function.Instructions.Count;
        if (function.LocalCount < 0)
            throw new InvalidDataException($"无效的局部变量数量: {owner}.{function.Name} {function.LocalCount}");
        if (function.MaxStackSize < 0)
            throw new InvalidDataException($"无效的栈深度: {owner}.{function.Name} {function.MaxStackSize}");
        if (function.ParamsParameterIndex < -1 ||
            function.ParamsParameterIndex >= function.Parameters.Count)
            throw new InvalidDataException(
                $"无效的 params 参数索引: {owner}.{function.Name} {function.ParamsParameterIndex}/{function.Parameters.Count}");
        foreach (var initializerIndex in function.DefaultInitializerIndices)
        {
            if (initializerIndex == -1) continue;
            if ((uint)initializerIndex >= (uint)Functions.Count)
                throw new InvalidDataException(
                    $"默认值初始化函数索引越界: {owner}.{function.Name} {initializerIndex}/{Functions.Count}");
        }

        foreach (var entry in function.ExceptionTable)
        {
            var valid = entry.TryStart >= 0 &&
                        entry.TryEnd >= entry.TryStart &&
                        entry.TryEnd <= instructionCount &&
                        (entry.CatchStart == -1
                            ? entry.CatchEnd == -1
                            : entry.CatchStart >= 0 &&
                              entry.CatchStart < instructionCount &&
                              entry.CatchEnd >= entry.CatchStart &&
                              entry.CatchEnd <= instructionCount) &&
                        (entry.FinallyStart == -1
                            ? entry.FinallyEnd == -1
                            : entry.FinallyStart >= 0 &&
                              entry.FinallyStart < instructionCount &&
                              entry.FinallyEnd >= entry.FinallyStart &&
                              entry.FinallyEnd <= instructionCount);

            if (valid && entry.ExceptionVariableIndex != -1 &&
                (entry.ExceptionVariableIndex < 0 || entry.ExceptionVariableIndex >= function.LocalCount))
            {
                valid = false;
            }

            if (!valid)
            {
                throw new InvalidDataException(
                    $"无效的异常表条目: {owner}.{function.Name} " +
                    $"[try {entry.TryStart}..{entry.TryEnd}, catch {entry.CatchStart}..{entry.CatchEnd}, " +
                    $"finally {entry.FinallyStart}..{entry.FinallyEnd}]，变量槽 {entry.ExceptionVariableIndex}，" +
                    $"局部槽位数 {function.LocalCount}，指令数 {instructionCount}");
            }
        }

        for (var index = 0; index < instructionCount; index++)
            ValidateInstruction(function, owner, index, function.Instructions[index], instructionCount);
    }

    private void ValidateInstruction(FunctionMetadata function, string owner, int index, Instruction instruction,
        int instructionCount)
    {
        var opCode = instruction.OpCode;
        if (!Enum.IsDefined(opCode))
            throw new InvalidDataException($"未知指令 OpCode: {(byte)opCode} @ {owner}.{function.Name}[{index}]");

        void RequireConstantIndex(int constantIdx)
        {
            if ((uint)constantIdx >= (uint)ConstantPool.Count)
                throw new InvalidDataException(
                    $"常量池索引越界: {constantIdx}/{ConstantPool.Count} @ {owner}.{function.Name}[{index}]");
        }

        void RequireLocalSlot(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= function.LocalCount)
                throw new InvalidDataException(
                    $"局部槽位越界: {slotIdx}/{function.LocalCount} @ {owner}.{function.Name}[{index}]");
        }

        void RequireFunctionIndex(int functionIdx, bool allowMinusOne = false)
        {
            if (allowMinusOne && functionIdx == -1) return;
            if ((uint)functionIdx >= (uint)Functions.Count)
                throw new InvalidDataException(
                    $"函数索引越界: {functionIdx}/{Functions.Count} @ {owner}.{function.Name}[{index}]");
        }

        void RequireConstantOfType<T>(int constantIdx, string what)
        {
            RequireConstantIndex(constantIdx);
            if (ConstantPool.GetConstant(constantIdx) is not T)
                throw new InvalidDataException(
                    $"{what}常量类型无效: [{constantIdx}] @ {owner}.{function.Name}[{index}]");
        }

        void RequireLocalOrNameAnnotation(int localIndex, string what)
        {
            if ((uint)localIndex >= (uint)function.LocalCount)
                throw new InvalidDataException(
                    $"{what}局部槽位越界: {localIndex}/{function.LocalCount} @ {owner}.{function.Name}[{index}]");
        }

        switch (opCode)
        {
            case OpCode.LoadConst:
                if (instruction.Operand is not int constantIndex)
                    throw new InvalidDataException($"LoadConst 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireConstantIndex(constantIndex);
                break;
            case OpCode.AddLocalConstStore:
            case OpCode.AddLocalConst:
            case OpCode.SubLocalConst:
                if (instruction.Operand is not int addPacked)
                    throw new InvalidDataException($"{opCode} 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireLocalSlot((addPacked >> 16) & 0xFFFF);
                RequireConstantIndex(addPacked & 0xFFFF);
                break;
            case OpCode.AddLocals:
            case OpCode.SubLocals:
            case OpCode.MulLocals:
                if (instruction.Operand is not int localsPacked)
                    throw new InvalidDataException($"{opCode} 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireLocalSlot((localsPacked >> 16) & 0xFFFF);
                RequireLocalSlot(localsPacked & 0xFFFF);
                break;
            case OpCode.LoadAnnotationCleared:
            case OpCode.MarkAnnotationCleared:
            case OpCode.MarkAnnotationActive:
                if (instruction.Operand is int annotationSlot)
                    RequireLocalOrNameAnnotation(annotationSlot, $"{opCode} ");
                else if (instruction.Operand is not string)
                    throw new InvalidDataException($"{opCode} 操作数无效 @ {owner}.{function.Name}[{index}]");
                break;
            case OpCode.LoadLocalAddStore:
                if (instruction.Operand is not int loadPacked)
                    throw new InvalidDataException($"LoadLocalAddStore 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireLocalSlot((loadPacked >> 16) & 0xFFFF);
                RequireLocalSlot(loadPacked & 0xFFFF);
                break;
            case OpCode.LoadLocal or OpCode.StoreLocal or OpCode.DeleteLocal or OpCode.IncLocal
                or OpCode.DecLocal or OpCode.RefreshLocalBinding:
                if (instruction.Operand is not int slot)
                    throw new InvalidDataException($"{opCode} 槽位操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireLocalSlot(slot);
                break;
            case OpCode.Jump or OpCode.JumpIfFalse or OpCode.JumpIfTrue or OpCode.JumpIfFalseStrict
                or >= OpCode.BranchIfNotEqual and <= OpCode.BranchIfLess:
                if (instruction.Operand is not int target || target < 0 || target > instructionCount)
                    throw new InvalidDataException(
                        $"跳转目标越界: {instruction.Operand} @ {owner}.{function.Name}[{index}]（指令数 {instructionCount}）");
                break;
            case OpCode.MakeFunction:
                if (instruction.Operand is not int makeTarget)
                    throw new InvalidDataException($"MakeFunction 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireFunctionIndex(makeTarget);
                break;
            case OpCode.MakeClosure:
            {
                if (instruction.Operand is not object?[] closureOperands || closureOperands.Length < 2 ||
                    closureOperands[0] is not int closureTarget ||
                    closureOperands[1] is not int capturedCount || capturedCount < 0 ||
                    closureOperands.Length != 2 + capturedCount * 3)
                    throw new InvalidDataException($"MakeClosure 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireFunctionIndex(closureTarget);
                for (var capture = 0; capture < capturedCount; capture++)
                {
                    var captureBase = 2 + capture * 3;
                    if (closureOperands[captureBase] is not int captureKind || captureKind is < 0 or > 2 ||
                        closureOperands[captureBase + 1] is not int captureOperand ||
                        closureOperands[captureBase + 2] is not string)
                        throw new InvalidDataException(
                            $"MakeClosure 捕获项无效 @ {owner}.{function.Name}[{index}] #{capture}");
                    if (captureKind == 0) RequireLocalSlot(captureOperand);
                }
                break;
            }
            case OpCode.NewAsyncGenerator:
                if (instruction.Operand is not int generatorTarget)
                    throw new InvalidDataException($"NewAsyncGenerator 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireFunctionIndex(generatorTarget);
                break;
            case OpCode.Call or OpCode.CallNative:
                if (instruction.Operand is object?[] callOperands)
                {
                    if (callOperands.Length > 0 && callOperands[0] is int callArgCount && callArgCount < 0)
                        throw new InvalidDataException($"调用实参数量无效 @ {owner}.{function.Name}[{index}]");
                    if (callOperands.Length >= 4 && callOperands[1] is int namedCount && namedCount < 0)
                        throw new InvalidDataException($"调用命名实参数量无效 @ {owner}.{function.Name}[{index}]");
                    if (callOperands.Length >= 3 && callOperands[^1] is int boundTarget)
                        RequireFunctionIndex(boundTarget, allowMinusOne: true);
                }
                break;
            case OpCode.CallAsync:
                if (instruction.Operand is object?[] asyncOperands)
                {
                    if (asyncOperands.Length > 0 && asyncOperands[0] is int asyncPositionalCount &&
                        asyncPositionalCount < 0)
                        throw new InvalidDataException($"异步调用位置实参数量无效 @ {owner}.{function.Name}[{index}]");
                    if (asyncOperands.Length >= 4 && asyncOperands[1] is int asyncNamedCount &&
                        asyncNamedCount < 0)
                        throw new InvalidDataException($"异步调用命名实参数量无效 @ {owner}.{function.Name}[{index}]");
                    var indexHint = asyncOperands.Length switch
                    {
                        >= 5 when asyncOperands[4] is int namedTarget => namedTarget,
                        3 when asyncOperands[2] is int directTarget => directTarget,
                        _ => -1
                    };
                    if (indexHint >= 0) RequireFunctionIndex(indexHint);
                }
                break;
            case OpCode.CallAsyncGenerator:
                if (instruction.Operand is object?[] asyncGeneratorOperands)
                {
                    if (asyncGeneratorOperands.Length > 0 && asyncGeneratorOperands[0] is int generatorArgCount &&
                        generatorArgCount < 0)
                        throw new InvalidDataException($"异步生成器调用实参数量无效 @ {owner}.{function.Name}[{index}]");
                    if (asyncGeneratorOperands.Length >= 4 && asyncGeneratorOperands[1] is int generatorNamedCount &&
                        generatorNamedCount < 0)
                        throw new InvalidDataException($"异步生成器调用命名实参数量无效 @ {owner}.{function.Name}[{index}]");
                    var indexHint = asyncGeneratorOperands.Length switch
                    {
                        >= 5 when asyncGeneratorOperands[4] is int namedTarget => namedTarget,
                        3 when asyncGeneratorOperands[2] is int directTarget => directTarget,
                        _ => -1
                    };
                    if (indexHint >= 0) RequireFunctionIndex(indexHint);
                }
                break;
            case OpCode.CallSpread:
                if (instruction.Operand is object?[] spreadOperands)
                {
                    if (spreadOperands.Length >= 2 && spreadOperands[1] is int rawPositionalCount &&
                        rawPositionalCount < 0)
                        throw new InvalidDataException($"展开调用位置实参数量无效 @ {owner}.{function.Name}[{index}]");
                    if (spreadOperands.Length >= 3 && spreadOperands[2] is int spreadNamedCount &&
                        spreadNamedCount < 0)
                        throw new InvalidDataException($"展开调用命名实参数量无效 @ {owner}.{function.Name}[{index}]");
                    if (spreadOperands.Length >= 6 && spreadOperands[5] is int spreadTarget && spreadTarget >= 0)
                        RequireFunctionIndex(spreadTarget);
                }
                break;
            case OpCode.CallMethod or OpCode.CallSuperMethod:
                if (instruction.Operand is not object?[] methodOperands || methodOperands.Length < 2 ||
                    methodOperands[0] is not int methodArgCount || methodArgCount < 0)
                    throw new InvalidDataException($"{opCode} 实参数量无效 @ {owner}.{function.Name}[{index}]");
                break;
            case OpCode.CallDynamic:
                if (instruction.Operand is not int dynamicArgCount || dynamicArgCount < 0)
                    throw new InvalidDataException($"CallDynamic 实参数量无效 @ {owner}.{function.Name}[{index}]");
                break;
            case OpCode.NewArray or OpCode.NewList or OpCode.NewDict or OpCode.NewTuple:
                if (instruction.Operand is not int containerCount || containerCount < 0)
                    throw new InvalidDataException($"{opCode} 元素数量无效 @ {owner}.{function.Name}[{index}]");
                break;
            case OpCode.LoadExtern:
                if (instruction.Operand is not int[] externOperands || externOperands.Length != 5)
                    throw new InvalidDataException($"LoadExtern 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireConstantOfType<string>(externOperands[0], "LoadExtern dllName");
                RequireConstantOfType<string>(externOperands[1], "LoadExtern funcName");
                RequireConstantOfType<int>(externOperands[2], "LoadExtern externType");
                RequireConstantOfType<int>(externOperands[3], "LoadExtern callingConvention");
                RequireConstantOfType<string>(externOperands[4], "LoadExtern signature");
                break;
            case OpCode.ImportNative:
                if (instruction.Operand is not int[] nativeOperands || nativeOperands.Length != 5)
                    throw new InvalidDataException($"ImportNative 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireConstantOfType<string>(nativeOperands[0], "ImportNative dllName");
                RequireConstantOfType<string>(nativeOperands[1], "ImportNative className");
                if (nativeOperands[2] is < 0 or > 2)
                    throw new InvalidDataException(
                        $"ImportNative 模式无效: {nativeOperands[2]} @ {owner}.{function.Name}[{index}]");
                if (nativeOperands[2] == 0)
                {
                    RequireConstantOfType<string>(nativeOperands[3], "ImportNative methodName");
                    RequireConstantOfType<string>(nativeOperands[4], "ImportNative alias");
                }
                else if (nativeOperands[2] == 2)
                {
                    RequireConstantOfType<string>(nativeOperands[3], "ImportNative alias");
                }
                break;
            case OpCode.CallExtern:
                if (instruction.Operand is not int[] externCallOperands || externCallOperands.Length != 2)
                    throw new InvalidDataException($"CallExtern 操作数无效 @ {owner}.{function.Name}[{index}]");
                if (externCallOperands[0] < 0)
                    throw new InvalidDataException($"CallExtern 实参数量无效 @ {owner}.{function.Name}[{index}]");
                RequireConstantOfType<string>(externCallOperands[1], "CallExtern funcName");
                break;
            case OpCode.DebugPrint:
                if (instruction.Operand is not int debugMessageIndex)
                    throw new InvalidDataException($"DebugPrint 操作数无效 @ {owner}.{function.Name}[{index}]");
                RequireConstantIndex(debugMessageIndex);
                break;
            case OpCode.Defer:
                if (instruction.Operand is not int deferTarget || deferTarget < 0 || deferTarget > instructionCount)
                    throw new InvalidDataException(
                        $"Defer 目标越界: {instruction.Operand} @ {owner}.{function.Name}[{index}]（指令数 {instructionCount}）");
                break;
            case OpCode.LoadModule:
                if (instruction.Operand is not string)
                    throw new InvalidDataException($"LoadModule 操作数无效 @ {owner}.{function.Name}[{index}]");
                break;
        }
    }

}
