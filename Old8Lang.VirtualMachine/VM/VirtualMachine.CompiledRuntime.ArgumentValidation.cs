using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

/// <summary>编译代码直调实参类型校验；基本类型走热内联路径，声明类型与错误构造在冷路径。</summary>
public partial class VirtualMachine
{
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

        if (kind == FunctionMetadata.FastParameterTypeKind.Int)
        {
            if (value.Kind == VmValueKind.Int)
            {
                return;
            }

            throw ArgumentMismatch(function, index, value, instruction);
        }

        // 基本类型走热内联分支；类/函数签名解析与错误构造放到冷路径，避免撑大调用方。
        if (kind is FunctionMetadata.FastParameterTypeKind.Other)
        {
            if (MatchDeclaredParameter(function, index, value, instruction, definingFile, locals))
            {
                return;
            }

            throw ArgumentMismatch(function, index, value, instruction);
        }

        bool matched = kind switch
        {
            FunctionMetadata.FastParameterTypeKind.Double => value.Kind is VmValueKind.Double or VmValueKind.Int,
            FunctionMetadata.FastParameterTypeKind.String =>
                value.Kind == VmValueKind.Null ||
                (value.Kind == VmValueKind.Object &&
                 value.ObjectRef is null or string or NullLangValue),
            FunctionMetadata.FastParameterTypeKind.Bool => value.Kind == VmValueKind.Bool,
            FunctionMetadata.FastParameterTypeKind.Char => value.Kind == VmValueKind.Char,
            _ => true
        };

        if (!matched)
        {
            throw ArgumentMismatch(function, index, value, instruction);
        }

        if (kind == FunctionMetadata.FastParameterTypeKind.Double)
        {
            var coerced = CoerceDoubleVmValue(function.ParameterTypes[index], value);
            if (index < locals.Length) locals[index] = coerced;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private TypeError ArgumentMismatch(
        FunctionMetadata function, int index, VmValue value, Instruction instruction)
    {
        var expectedType = function.ParameterTypes[index];
        var actualType = GetValueTypeName(value);
        var paramName = index < function.Parameters.Count ? function.Parameters[index] : $"参数{index}";
        return new TypeError(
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
        var matched = IsInstanceOfMainFileClass(declaredType, value, definingFile) ||
                      CheckTypeMatchInContext(declaredType, value, instruction.SourceFile, definingFile) ||
                      (!IsDeclaredIn(definingFile, function) && CheckTypeMatch(declaredType, value));
        if (!matched)
        {
            return false;
        }

        value = CoerceDoubleVmValue(declaredType, value);
        var paramName = index < function.Parameters.Count ? function.Parameters[index] : $"参数{index}";
        try
        {
            TypeAliasRuntime.ValidateValueAt(declaredType,
                StructuralPatternRuntime.ToLangValue(value.ToObject()),
                GetPosition(instruction), $"参数 '{paramName}'");
        }
        catch (TypeError)
        {
            return false;
        }

        if (value.Kind == VmValueKind.Object)
        {
            NativeNullableListTypeStore.RegisterValidated(value.ObjectRef, declaredType);
            NativeListElementAnnotationStore.RegisterValidated(value.ObjectRef, declaredType);
        }

        if (index < function.LocalCount && index < locals.Length)
        {
            if (TryAttachFunctionSignature(value, declaredType, out var annotated))
                value = annotated;
            locals[index] = value;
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
}
