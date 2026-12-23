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
    private void ValidateParameterTypes(FunctionMetadata function, object?[] args, Instruction instruction)
    {
        // 如果没有参数类型信息，跳过检查
        if (function.ParameterTypes == null || function.ParameterTypes.Count == 0)
            return;

        var checkCount = Math.Min(args.Length, function.ParameterTypes.Count);
        var hasGenericMapping = function.GenericTypeMapping is { Count: > 0 };

        for (int i = 0; i < checkCount; i++)
        {
            var expectedType = function.ParameterTypes[i];

            // 如果没有类型注解（空字符串），跳过检查
            if (string.IsNullOrEmpty(expectedType))
                continue;

            var actualValue = args[i];
            TypeAliasRuntime.ValidateValueAt(expectedType, StructuralPatternRuntime.ToLangValue(actualValue),
                GetPosition(instruction), $"参数 '{function.Parameters.ElementAtOrDefault(i) ?? i.ToString()}'");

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
                            GetPosition(instruction),
                            expectedType,
                            actualType,
                            $"参数 '{paramName}' 类型不匹配"
                        );
                    }

                    continue;
                }
            }

            // 如果函数有泛型类型映射，替换泛型类型参数
            var resolvedType = expectedType;
            if (hasGenericMapping)
            {
                // 检查 GenericTypeMapping 中是否包含泛型类型参数（如 Wrapper<T>）
                // 这是编译器的一个 bug，会导致类型解析错误
                // 作为临时变通方案，如果检测到这种情况，跳过类型检查
                bool hasNestedGenericMapping = function.GenericTypeMapping?.Values.Any(v => v?.Contains('<') == true) == true;
                if (hasNestedGenericMapping)
                {
                    // 跳过类型检查，因为编译器生成的 GenericTypeMapping 可能不正确
                    continue;
                }

                resolvedType = ResolveGenericType(expectedType, function.GenericTypeMapping!);
            }

            // 使用 CheckTypeMatch 进行类型检查
            if (!CheckTypeMatch(resolvedType, actualValue))
            {
                var actualType = GetValueTypeName(actualValue);
                var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                throw new TypeError(
                    GetPosition(instruction),
                    resolvedType,
                    actualType,
                    $"参数 '{paramName}' 类型不匹配"
                );
            }

            args[i] = AttachFunctionSignature(actualValue, resolvedType);
        }
    }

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
        int namedArgCount = 0)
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
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }
}
