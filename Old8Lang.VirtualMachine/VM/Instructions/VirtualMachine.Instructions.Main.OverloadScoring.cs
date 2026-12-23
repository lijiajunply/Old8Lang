using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Instructions.Main.</summary>
public partial class VirtualMachine
{

    /// <summary>
    /// 计算一个重载候选与实参的匹配得分；返回 -1 表示该候选无法接受这组实参。
    /// </summary>
    private int ScoreOverload(FunctionMetadata function, object?[] positionalArgs, int thisOffset, int namedArgCount)
    {
        var provided = positionalArgs.Length + namedArgCount;
        var declared = Math.Max(0, function.Parameters.Count - thisOffset);
        if (!AcceptsArity(function, provided, thisOffset))
        {
            return -1;
        }

        var paramsIndex = function.ParamsParameterIndex >= 0
            ? function.ParamsParameterIndex - thisOffset
            : -1;

        var score = provided == declared && paramsIndex < 0 ? 4 : 0;
        var checkCount = Math.Min(positionalArgs.Length, declared);
        for (var i = 0; i < checkCount; i++)
        {
            var paramPos = thisOffset + i;
            var expected = paramPos < function.ParameterTypes.Count ? function.ParameterTypes[paramPos] : "";
            if (string.IsNullOrEmpty(expected) || expected is "any" or "object")
            {
                continue;
            }

            // 有类型注解的形参要求实参类型匹配；不匹配则排除该重载，让更合适的候选胜出。
            if (!CheckTypeMatch(expected, positionalArgs[i]))
            {
                return -1;
            }

            score += 2;
        }

        return score;
    }

    /// <summary>
    /// 判断方法的形参列表能否接受给定个数的位置实参（省略的形参须有默认值）。
    /// </summary>
    private static bool AcceptsArity(FunctionMetadata function, int provided, int thisOffset)
    {
        var declared = Math.Max(0, function.Parameters.Count - thisOffset);
        if (function.ParamsParameterIndex >= 0)
        {
            return provided >= function.ParamsParameterIndex - thisOffset;
        }

        if (provided > declared)
        {
            return false;
        }

        for (var i = provided; i < declared; i++)
        {
            var paramPos = thisOffset + i;
            if (paramPos >= function.DefaultValues.Count || function.DefaultValues[paramPos] == null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 统计同名方法中能接受给定实参个数的重载数量，用于判断方法调用内联缓存是否安全
    /// （同名同元数的多个重载不能只按类名与元数缓存）。
    /// </summary>
    private int CountAcceptingOverloads(ClassMetadata? classMetadata, string methodName, int providedArgCount,
        int thisOffset)
    {
        var count = 0;
        var visited = new HashSet<ClassMetadata>();
        var current = classMetadata;
        while (current != null && visited.Add(current))
        {
            foreach (var method in current.Methods)
            {
                if (method.Name == methodName && AcceptsArity(method.Function, providedArgCount, thisOffset))
                {
                    count++;
                }
            }

            current = string.IsNullOrEmpty(current.BaseClassName)
                ? null
                : _bytecodeFile.Classes.FirstOrDefault(c => c.Name == current.BaseClassName);
        }

        return count;
    }

    /// <summary>
    /// 方法调用内联缓存命中时的模块有效性校验：缓存条目的定义模块必须仍是当前已加载模块。
    /// 模块重载/卸载后旧条目立即失效，回到完整解析。
    /// </summary>
    private MethodCallInlineCache.Entry? LookupMethodCallInlineCache(
        MethodCallInlineCache cache,
        ClassMetadata classMetadata)
    {
        var entry = cache.Lookup(classMetadata, _globalsOwnerId);
        if (entry is null)
        {
            return null;
        }

        if (entry.DefiningModule is { } definingModule &&
            !ReferenceEquals(_moduleRegistry.GetModule(definingModule.Name), definingModule))
        {
            return null;
        }

        return entry;
    }

    /// <summary>
    /// 判断一条已完整解析的实例方法调用能否安全回填方法内联缓存。
    /// 必须同时满足：
    /// 1. 目标方法是公开、固定位置参数、无默认值、无泛型、同步且非装饰器/非闭包环境的方法；
    /// 2. 沿接收者类继承链、按现有解析顺序能找到的目标是唯一的：同签名覆盖会折叠为同一目标，
    ///    出现真实重载、不同签名、非公开候选、Mixin、跨模块继承或定义模块不一致时一律返回 false；
    /// 3. 调用点无命名参数（仅由调用方在 operands.Length == 2 时调用本方法保证）。
    /// </summary>
    private bool TryGetUniqueMethodCacheTarget(
        ClassMetadata receiverMetadata,
        BytecodeFile receiverClassFile,
        BytecodeFile resolvedMethodFile,
        string methodName,
        MethodMetadata resolvedMethod,
        int providedArgCount,
        int argCountIncludingReceiver,
        out ClassMetadata? declaringClass,
        out LoadedModule? definingModule)
    {
        declaringClass = null;
        definingModule = null;

        if (receiverMetadata.IsInterface || receiverMetadata.IsMixin || receiverMetadata.IsUnion ||
            receiverMetadata.Mixins.Count > 0)
        {
            return false;
        }

        var resolvedFunction = resolvedMethod.Function;
        if (!HasEligibleFixedMethodShape(resolvedMethod, resolvedFunction) ||
            resolvedFunction.Parameters.Count != argCountIncludingReceiver ||
            !HasNoDeclaredDefaults(resolvedFunction) ||
            !resolvedFunction.TryGetPositionalFastCallTypeKinds(argCountIncludingReceiver, out _))
        {
            return false;
        }

        if (!ReferenceEquals(resolvedMethodFile, receiverClassFile))
        {
            return false;
        }

        ClassMetadata? firstAcceptingClass = null;
        ClassMetadata? resolvedDeclaringClass = null;
        foreach (var (candidateClass, candidateFile) in GetClassHierarchyWithFiles(receiverMetadata, receiverClassFile))
        {
            // 跨模块/跨字节码文件的继承链解析走原路径，避免同名跨模块绑定变化影响缓存。
            if (!ReferenceEquals(candidateFile, receiverClassFile))
            {
                return false;
            }

            if (candidateClass.Mixins.Count > 0 ||
                candidateClass.IsUnion ||
                candidateClass.GenericTypeMapping is { Count: > 0 })
            {
                return false;
            }

            int acceptingCountInClass = 0;
            foreach (var candidateMethod in candidateClass.Methods)
            {
                if (candidateMethod.Name != methodName ||
                    !AcceptsArity(candidateMethod.Function, providedArgCount, 1))
                {
                    continue;
                }

                acceptingCountInClass++;
                if (!HasEligibleFixedMethodShape(candidateMethod, resolvedFunction) ||
                    !HasSameFixedSignature(candidateMethod.Function, resolvedFunction, 1))
                {
                    return false;
                }
            }

            if (acceptingCountInClass > 1)
            {
                return false;
            }

            if (acceptingCountInClass == 1)
            {
                firstAcceptingClass ??= candidateClass;
                if (candidateClass.Methods.Contains(resolvedMethod))
                {
                    resolvedDeclaringClass = candidateClass;
                }
            }
            else if (candidateClass.Methods.Contains(resolvedMethod))
            {
                // 完整解析得到的方法必须本身可接受当前实参数量。
                return false;
            }
        }

        if (resolvedDeclaringClass is null || !ReferenceEquals(firstAcceptingClass, resolvedDeclaringClass))
        {
            return false;
        }

        if (!ReferenceEquals(receiverClassFile, _bytecodeFile))
        {
            LoadedModule? module = null;
            foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
            {
                var candidateModule = _moduleRegistry.GetModule(moduleName);
                if (candidateModule is not null &&
                    ReferenceEquals(candidateModule.BytecodeFile, receiverClassFile))
                {
                    module = candidateModule;
                    break;
                }
            }

            if (module is null)
            {
                return false;
            }

            definingModule = module;
        }

        declaringClass = resolvedDeclaringClass;
        return true;
    }

    private static bool HasEligibleFixedMethodShape(MethodMetadata method, FunctionMetadata function)
    {
        if (method.AccessModifier != AccessModifier.Public || method.IsStatic || method.IsAbstract)
        {
            return false;
        }

        if (function.IsAsync || function.IsGenerator || function.IsDecorated ||
            function.NeedsClosureEnvironment)
        {
            return false;
        }

        if (function.ParamsParameterIndex >= 0 ||
            function.GenericTypeMapping is { Count: > 0 })
        {
            return false;
        }

        return HasNoDeclaredDefaults(function);
    }

    private static bool HasNoDeclaredDefaults(FunctionMetadata function)
    {
        if (function.DefaultValues.Count == 0)
        {
            return true;
        }

        foreach (var defaultValue in function.DefaultValues)
        {
            if (defaultValue is not null)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasSameFixedSignature(
        FunctionMetadata candidate,
        FunctionMetadata target,
        int thisOffset)
    {
        if (candidate.Parameters.Count != target.Parameters.Count ||
            candidate.ParamsParameterIndex >= 0 ||
            target.ParamsParameterIndex >= 0)
        {
            return false;
        }

        for (int i = thisOffset; i < target.Parameters.Count; i++)
        {
            string candidateType = i < candidate.ParameterTypes.Count
                ? candidate.ParameterTypes[i] ?? ""
                : "";
            string targetType = i < target.ParameterTypes.Count
                ? target.ParameterTypes[i] ?? ""
                : "";
            if (!string.Equals(candidateType, targetType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool FastTypeMatches(FunctionMetadata.FastParameterTypeKind kind, VmValue value)
    {
        return kind switch
        {
            FunctionMetadata.FastParameterTypeKind.Int => value.Kind == VmValueKind.Int,
            FunctionMetadata.FastParameterTypeKind.Double => value.Kind is VmValueKind.Double or VmValueKind.Int,
            // string 是引用类型：null 按 G1 契约放行（与 CheckTypeMatch 一致）。
            FunctionMetadata.FastParameterTypeKind.String =>
                value.Kind == VmValueKind.Null ||
                (value.Kind == VmValueKind.Object &&
                 value.ObjectRef is null or string or AST.Expression.Value.NullLangValue),
            FunctionMetadata.FastParameterTypeKind.Bool => value.Kind == VmValueKind.Bool,
            FunctionMetadata.FastParameterTypeKind.Char => value.Kind == VmValueKind.Char,
            FunctionMetadata.FastParameterTypeKind.Any => true,
            FunctionMetadata.FastParameterTypeKind.Object => true,
            _ => false
        };
    }

    private static bool FastTypeMatches(FunctionMetadata.FastParameterTypeKind kind, object? value)
    {
        return kind switch
        {
            FunctionMetadata.FastParameterTypeKind.Int => value is int,
            FunctionMetadata.FastParameterTypeKind.Double => value is double or int,
            // string 是引用类型：null 按 G1 契约放行（与 CheckTypeMatch 一致）。
            FunctionMetadata.FastParameterTypeKind.String =>
                value is null or string or AST.Expression.Value.NullLangValue,
            FunctionMetadata.FastParameterTypeKind.Bool => value is bool,
            FunctionMetadata.FastParameterTypeKind.Char => value is char,
            FunctionMetadata.FastParameterTypeKind.Any => true,
            FunctionMetadata.FastParameterTypeKind.Object => true,
            _ => false
        };
    }

    /// <summary>
    /// 解析泛型类型，将类型参数替换为实际类型
    /// 例如：T? -> int?，List&lt;T> -> List&lt;int>，Wrapper$T -> Wrapper$int
    /// </summary>
    private string ResolveGenericType(string typePattern, Dictionary<string, string> typeMapping)
    {
        // 处理可空类型：T? -> int?
        if (typePattern.EndsWith("?"))
        {
            var baseType = typePattern.Substring(0, typePattern.Length - 1);
            var resolvedBase = ResolveGenericType(baseType, typeMapping);
            return resolvedBase + "?";
        }

        // 处理函数类型签名：(T) -> bool / async (T) -> bool
        var trimmedPattern = typePattern.Trim();
        var asyncPrefix = string.Empty;
        if (trimmedPattern.StartsWith("async ", StringComparison.OrdinalIgnoreCase))
        {
            asyncPrefix = trimmedPattern[..6];
            trimmedPattern = trimmedPattern[6..].Trim();
        }
        var arrowIndex = trimmedPattern.IndexOf("->", StringComparison.Ordinal);
        if (arrowIndex > 0)
        {
            var left = trimmedPattern[..arrowIndex].Trim();
            var right = trimmedPattern[(arrowIndex + 2)..].Trim();
            if (left.StartsWith("(", StringComparison.Ordinal) && left.EndsWith(")", StringComparison.Ordinal))
            {
                var inner = left[1..^1].Trim();
                if (inner.Length == 0)
                {
                    left = "()";
                }
                else
                {
                    var parts = new List<string>();
                    var depth = 0;
                    var start = 0;
                    for (var i = 0; i < inner.Length; i++)
                    {
                        switch (inner[i])
                        {
                            case '(' or '<' or '[':
                                depth++;
                                break;
                            case ')' or '>' or ']':
                                depth = Math.Max(0, depth - 1);
                                break;
                            case ',' when depth == 0:
                                parts.Add(inner[start..i].Trim());
                                start = i + 1;
                                break;
                        }
                    }

                    parts.Add(inner[start..].Trim());
                    left = $"({string.Join(", ", parts.Select(part => ResolveGenericType(part, typeMapping)))})";
                }
            }
            else
            {
                left = ResolveGenericType(left, typeMapping);
            }

            return $"{asyncPrefix}{left} -> {ResolveGenericType(right, typeMapping)}";
        }

        // 处理泛型类型：List<T> -> List<int>
        var genericStart = typePattern.IndexOf('<');
        if (genericStart != -1)
        {
            var genericEnd = typePattern.LastIndexOf('>');
            if (genericEnd != -1)
            {
                var baseName = typePattern.Substring(0, genericStart);
                var genericArgs = typePattern.Substring(genericStart + 1, genericEnd - genericStart - 1);
                var argList = SplitGenericArgs(genericArgs);
                var resolvedArgs = argList.Select(arg => ResolveGenericType(arg, typeMapping)).ToArray();
                return $"{baseName}<{string.Join(", ", resolvedArgs)}>";
            }
        }

        // 处理特化类型：Wrapper$T -> Wrapper$int，Wrapper$Wrapper<T> -> Wrapper$Wrapper<int>
        var dollarIndex = typePattern.IndexOf('$');
        if (dollarIndex != -1)
        {
            var baseName = typePattern.Substring(0, dollarIndex);
            var typeArgs = typePattern.Substring(dollarIndex + 1);

            // 分割类型参数（使用下划线分隔，但要考虑嵌套的 <> 括号）
            var typeArgList = SplitSpecializedTypeArgs(typeArgs);
            var resolvedArgs = typeArgList.Select(arg => ResolveGenericType(arg.Trim(), typeMapping)).ToArray();

            return $"{baseName}${string.Join("_", resolvedArgs)}";
        }

        // 处理联合类型：T | null -> int | null
        if (ContainsTopLevelChar(typePattern, '|'))
        {
            var types = SplitTopLevel(typePattern, '|');
            var resolvedTypes = types.Select(t => ResolveGenericType(t, typeMapping)).ToArray();
            return string.Join(" | ", resolvedTypes);
        }

        // 处理交叉类型：T & U -> int & string
        if (ContainsTopLevelChar(typePattern, '&'))
        {
            var types = SplitTopLevel(typePattern, '&');
            var resolvedTypes = types.Select(t => ResolveGenericType(t, typeMapping)).ToArray();
            return string.Join(" & ", resolvedTypes);
        }

        // 简单类型参数替换：T -> int
        if (typeMapping.TryGetValue(typePattern.Trim(), out var mappedType))
        {
            return mappedType;
        }

        // 不是泛型类型参数，返回原类型
        return typePattern;
    }

    /// <summary>
    /// 把基本类型的 <see cref="Old8Lang.AST.Expression.LangValueType"/> 包装拆成底层 CLR 值。
    /// </summary>
    /// <remarks>
    /// 只拆基本类型与 null：<c>VoidLangValue</c> 表示「没有值」，
    /// 集合/类实例等包装不在此处理，保持原有判定路径。
    /// </remarks>
    private static object? UnwrapValueWrapper(object? val)
    {
        return val switch
        {
            AST.Expression.Value.IntLangValue i => i.Value,
            AST.Expression.Value.DoubleLangValue d => d.Value,
            AST.Expression.Value.StringLangValue s => s.Value,
            AST.Expression.Value.BoolLangValue b => b.Value,
            AST.Expression.Value.CharLangValue c => c.Value,
            AST.Expression.Value.NullLangValue => null,
            _ => val
        };
    }

    /// <summary>
    /// 获取类型化值的类型名称（零装箱处理基础类型）
    /// </summary>
    private string GetValueTypeName(VmValue value)
    {
        return value.Kind switch
        {
            VmValueKind.Null => "null",
            VmValueKind.Int => "int",
            VmValueKind.Double => "double",
            VmValueKind.Bool => "bool",
            VmValueKind.Char => "char",
            VmValueKind.Long => "Int64",
            VmValueKind.Object => GetValueTypeName(value.ObjectRef),
            VmValueKind.UpValue => GetValueTypeName(value.AsUpValue.Value),
            _ => GetValueTypeName(value.ToObject())
        };
    }

    /// <summary>
    /// 获取值的类型名称
    /// </summary>
    private string GetValueTypeName(object? value)
    {
        if (value == null) return "null";

        return value switch
        {
            int => "int",
            double => "double",
            string => "string",
            bool => "bool",
            char => "char",
            Array => "array",
            IList => "list",
            IDictionary => "dict",
            FunctionMetadata func => GetFunctionTypeString(func),
            ClosureValue closure => GetFunctionTypeString(closure.Function),
            BytecodeObjectInstance instance => instance.ClassName,
            // 包成 LangValueType 的值（异步结果、生成器 yield 等）用语言类型名，
            // 免得报错里出现 IntLangValue / ListLangValue 这类实现名。
            LangValueType langValue => langValue.TypeToString(),
            _ => DescribeValueType(value)
        };
    }

    /// <summary>
    /// 获取函数的完整类型字符串
    /// 格式: function&lt;param1, param2, ..., returnType>
    /// 规则: 最后一个泛型参数是返回值类型，前面的都是参数类型
    /// </summary>
    private string GetFunctionTypeString(FunctionMetadata func)
    {
        // 如果没有返回类型注解，返回基本 function 类型
        if (string.IsNullOrEmpty(func.ReturnType))
        {
            return "function";
        }

        var typeParams = new List<string>();

        // 添加参数类型
        if (func.ParameterTypes is { Count: > 0 })
        {
            foreach (var paramType in func.ParameterTypes)
            {
                if (string.IsNullOrEmpty(paramType))
                {
                    // 如果参数没有类型注解，返回基本 function 类型
                    return "function";
                }
                typeParams.Add(paramType);
            }
        }

        // 添加返回类型
        typeParams.Add(func.ReturnType);

        // 如果只有返回类型（无参数函数），格式为 function<returnType>
        // 如果有参数，格式为 function<param1, param2, ..., returnType>
        return $"function<{string.Join(", ", typeParams)}>";
    }
}
