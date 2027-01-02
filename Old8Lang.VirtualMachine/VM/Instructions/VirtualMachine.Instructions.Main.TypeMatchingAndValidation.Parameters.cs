using System.Collections;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private bool IsKnownVmTypeName(string typeName)
    {
        var normalized = NormalizeGenericTypeName(typeName.Trim()).TrimEnd('?');
        foreach (var cls in _bytecodeFile.Classes)
        {
            if (cls.Name == typeName || cls.Name == normalized) return true;
        }

        foreach (var iface in _bytecodeFile.Interfaces)
        {
            if (iface.Name == typeName || iface.Name == normalized) return true;
        }

        foreach (var mixin in _bytecodeFile.Mixins)
        {
            if (mixin.Name == typeName || mixin.Name == normalized) return true;
        }

        // 从模块导入的接口/Mixin/类只登记在模块自己的字节码文件里，不在主文件名表中。
        // `as` 转换失败时要把这些名字识别为「已知类型」才能返回 null，
        // 否则会把原值当作转换结果返回（解释器/IL 为 null）。
        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
            if (moduleFile is null)
                continue;

            foreach (var iface in moduleFile.Interfaces)
            {
                if (iface.Name == typeName || iface.Name == normalized) return true;
            }

            foreach (var mixin in moduleFile.Mixins)
            {
                if (mixin.Name == typeName || mixin.Name == normalized) return true;
            }

            foreach (var cls in moduleFile.Classes)
            {
                if (cls.Name == typeName || cls.Name == normalized) return true;
            }
        }

        return _globals.TryGetValue(typeName, out var slot) &&
               slot.Value is AST.Expression.AnyValues.EnumTemplate or AST.Expression.AnyValues.TypeTemplate;
    }

    /// <summary>
    /// 验证函数参数类型
    /// </summary>
    private void ValidateParameterTypes(FunctionMetadata function, object?[] args, Instruction instruction) =>
        ValidateParameterTypesAt(function, args, GetPosition(instruction));

    private void ValidateParameterTypes(FunctionMetadata function, object?[] args, SourcePosition position) =>
        ValidateParameterTypesAt(function, args, position);

    private void ValidateParameterTypesAt(FunctionMetadata function, object?[] args, SourcePosition position)
    {
        if (function.ParameterTypes == null || function.ParameterTypes.Count == 0)
            return;

        var checkCount = Math.Min(args.Length, function.ParameterTypes.Count);
        var hasGenericMapping = function.GenericTypeMapping is { Count: > 0 };

        for (int i = 0; i < checkCount; i++)
        {
            var expectedType = function.ParameterTypes[i];
            if (string.IsNullOrEmpty(expectedType))
                continue;
            if (expectedType.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
                expectedType = expectedType["const ".Length..].Trim();
            else if (expectedType.Equals("const", StringComparison.OrdinalIgnoreCase))
                expectedType = "any";
            if (string.IsNullOrEmpty(expectedType))
                continue;

            var actualValue = NormalizeBoxedPrimitiveArgument(args[i]);
            TypeAliasRuntime.ValidateValueAt(expectedType, StructuralPatternRuntime.ToLangValue(actualValue),
                position, $"参数 '{function.Parameters.ElementAtOrDefault(i) ?? i.ToString()}'");

            // 热路径快速校验：无泛型映射时，常见基础类型可直接判定，避免通用类型解析分支开销。
            if (!hasGenericMapping)
            {
                var fastTypeKind = function.GetFastParameterTypeKind(i);
                if (fastTypeKind is not FunctionMetadata.FastParameterTypeKind.Other and
                    not FunctionMetadata.FastParameterTypeKind.None)
                {
                    if (!FastTypeMatches(fastTypeKind, actualValue))
                    {
                        var actualType = GetValueTypeName(actualValue);
                        var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                        throw new TypeError(
                            position,
                            expectedType,
                            actualType,
                            $"参数 '{paramName}' 类型不匹配"
                        );
                    }

                    actualValue = CoerceDoubleObjectValue(expectedType, actualValue);
                    args[i] = AttachFunctionSignature(actualValue, expectedType);
                    continue;
                }
            }

            var resolvedType = expectedType;
            if (hasGenericMapping)
            {
                bool hasNestedGenericMapping = function.GenericTypeMapping?.Values.Any(v => v?.Contains('<') == true) == true;
                if (hasNestedGenericMapping)
                    continue;

                resolvedType = ResolveGenericType(expectedType, function.GenericTypeMapping!);
            }

            if (!CheckTypeMatch(resolvedType, actualValue))
            {
                var actualType = GetValueTypeName(actualValue);
                var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                throw new TypeError(
                    position,
                    resolvedType,
                    actualType,
                    $"参数 '{paramName}' 类型不匹配"
                );
            }

            actualValue = CoerceDoubleObjectValue(resolvedType, actualValue);
            if (actualValue is List<object?> listValue)
            {
                Old8Lang.Execution.NativeNullableListTypeStore.RegisterValidated(listValue, resolvedType);
                Old8Lang.Execution.NativeListElementAnnotationStore.RegisterValidated(listValue, resolvedType);
            }
            args[i] = AttachFunctionSignature(actualValue, resolvedType);
        }
    }

    /// <summary>原生回调桥接可能把标量包成语言值，进入形参校验前还原为 VM 原生表示。</summary>
    private static object? NormalizeBoxedPrimitiveArgument(object? value) => value switch
    {
        AST.Expression.Value.IntLangValue intValue => intValue.Value,
        AST.Expression.Value.DoubleLangValue doubleValue => doubleValue.Value,
        AST.Expression.Value.BoolLangValue boolValue => boolValue.Value,
        AST.Expression.Value.StringLangValue stringValue => stringValue.Value,
        AST.Expression.Value.CharLangValue charValue => charValue.Value,
        AST.Expression.Value.NullLangValue => null,
        _ => value
    };

    /// <summary>
    /// 在同名重载方法中选出一个与实参匹配的候选：先按实参个数（含默认值补全）过滤，
    /// 再按已注解形参类型打分，精确元数与类型全匹配的优先级最高。
    /// </summary>
    /// <param name="candidates">候选方法（可含其他名字，内部按 <paramref name="methodName"/> 过滤）。</param>
    /// <param name="methodName">目标方法名。</param>
    /// <param name="positionalArgs">位置实参（不含隐式 this）。</param>
    /// <param name="thisOffset">形参列表开头隐式 this 的个数：实例方法 1，静态方法 0。</param>
    /// <param name="namedArgCount">命名实参个数（参与元数判断，不参与位置类型匹配）。</param>
    private MethodMetadata? SelectOverloadedMethod(
        IEnumerable<MethodMetadata> candidates,
        string methodName,
        object?[] positionalArgs,
        int thisOffset,
        int namedArgCount = 0,
        bool requireValidMatch = false)
    {
        MethodMetadata? best = null;
        var bestScore = int.MinValue;
        foreach (var candidate in candidates)
        {
            if (candidate.Name != methodName)
            {
                continue;
            }

            var score = ScoreOverload(candidate.Function, positionalArgs, thisOffset, namedArgCount);
            if ((!requireValidMatch || score >= 0) && score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }
}
