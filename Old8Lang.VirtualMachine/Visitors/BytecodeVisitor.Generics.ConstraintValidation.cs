using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Generics.</summary>
public partial class BytecodeVisitor
{

    /// <summary>
    /// 验证单个约束
    /// </summary>
    private void ValidateSingleConstraint(
        GenericConstraint constraint,
        string actualTypeName,
        string genericParamName,
        Dictionary<string, string> typeMapping,
        IOldLangTree node)
    {
        // 如果 actualTypeName 是另一个类型参数，尝试解析它
        var resolvedTypeName = actualTypeName;
        while (typeMapping.TryGetValue(resolvedTypeName, out var mappedType) && mappedType != resolvedTypeName)
        {
            resolvedTypeName = mappedType;
        }

        // 如果解析后仍然是类型参数（未映射），跳过验证
        // 这种情况发生在嵌套泛型中，内部类使用外部类的类型参数
        if (typeMapping.ContainsKey(resolvedTypeName) && typeMapping[resolvedTypeName] == resolvedTypeName)
        {
            // 类型参数未被映射到具体类型，跳过验证
            return;
        }

        switch (constraint.Kind)
        {
            case GenericConstraintKind.New:
                // new() 约束：检查类型是否有无参构造函数
                // 在虚拟机模式下，值类型总是满足 new() 约束
                if (!IsValueType(resolvedTypeName))
                {
                    // 对于引用类型，需要在运行时检查
                    // 这里只做基本检查，实际验证在实例化时进行
                }
                break;

            case GenericConstraintKind.Class:
                // class 约束：检查类型是否是引用类型
                if (IsValueType(resolvedTypeName))
                {
                    throw new TypeError(node,
                        $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的 class 约束：'{resolvedTypeName}' 是值类型，不是引用类型");
                }
                break;

            case GenericConstraintKind.Struct:
                // struct 约束：检查类型是否是值类型
                if (!IsValueType(resolvedTypeName))
                {
                    throw new TypeError(node,
                        $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的 struct 约束：'{resolvedTypeName}' 不是值类型");
                }
                break;

            case GenericConstraintKind.TypeName:
                // 类型名称约束：检查是否实现接口或继承基类
                var constraintTypeName = constraint.TypeName!;

                // 首先检查约束类型是否是接口
                if (_compiler.IsInterfaceName(constraintTypeName))
                {
                    // 接口约束：检查类是否实现了接口的所有方法（鸭子类型）
                    ValidateInterfaceConstraint(constraintTypeName, resolvedTypeName, genericParamName, node);
                }
                else if (IsComparableConstraintName(constraintTypeName))
                {
                    // 检查是否是可兼容的类型（例如 int 和 Int32）
                    var normalizedActual = NormalizeTypeName(resolvedTypeName);
                    var normalizedConstraint = NormalizeTypeName(constraintTypeName);

                    if (!string.Equals(normalizedActual, normalizedConstraint, StringComparison.OrdinalIgnoreCase)
                        && !SatisfiesBuiltInConstraint(normalizedConstraint, normalizedActual))
                    {
                        throw new TypeError(node,
                            $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的类型约束 '{constraintTypeName}'");
                    }
                }
                else if (!IsLanguageTypeAssignable(resolvedTypeName, constraintTypeName))
                {
                    throw new ArgumentException(
                        $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的约束 '{constraintTypeName}'：类型没有实现接口或继承自该基类");
                }
                break;

            case GenericConstraintKind.TypeParameter:
                // 类型参数约束：检查 T 是否兼容 U
                var constraintTypeParamName = constraint.TypeName!;
                if (typeMapping.TryGetValue(constraintTypeParamName, out var constraintActualTypeName))
                {
                    // 继续解析嵌套的类型参数映射，得到具体类型名（带环检测，避免映射成环时死循环）
                    var resolvedConstraintName = constraintActualTypeName;
                    var seenConstraintNames = new HashSet<string>(StringComparer.Ordinal) { resolvedConstraintName };
                    while (typeMapping.TryGetValue(resolvedConstraintName, out var mappedConstraint) &&
                           !string.Equals(mappedConstraint, resolvedConstraintName, StringComparison.Ordinal) &&
                           seenConstraintNames.Add(mappedConstraint))
                    {
                        resolvedConstraintName = mappedConstraint;
                    }

                    // 只有两侧都解析到具体类型时才判定，未解析的类型参数保持保守跳过
                    if (!IsLanguageTypeAssignable(resolvedTypeName, resolvedConstraintName) &&
                        IsResolvableLanguageType(resolvedTypeName) &&
                        IsResolvableLanguageType(resolvedConstraintName))
                    {
                        throw new ArgumentException(
                            $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的类型参数约束 '{constraintTypeParamName}'");
                    }
                }
                break;
        }
    }

    /// <summary>
    /// 检查类型是否是值类型
    /// </summary>
    private bool IsValueType(string typeName)
    {
        var lowerTypeName = typeName.ToLowerInvariant();
        return lowerTypeName is "int" or "double" or "bool" or "char" or
            "int32" or "boolean" or "single" or "float" or "long" or "int64" or
            "short" or "int16" or "byte" or "sbyte" or "uint" or "uint32" or
            "ulong" or "uint64" or "ushort" or "uint16" or "decimal";
    }

    /// <summary>
    /// 判断约束名称是否是语言层的 comparable 伪约束（不是用户声明的类型）。
    /// </summary>
    private static bool IsComparableConstraintName(string typeName)
    {
        return typeName.Equals("comparable", StringComparison.OrdinalIgnoreCase) ||
               typeName.Equals("icomparable", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断类型是否支持比较（comparable 约束的实际判定，涵盖语言层内建可比较类型）。
    /// </summary>
    private static bool IsComparableTypeName(string typeName)
    {
        return NormalizeStaticTypeName(typeName) is
            "int" or "long" or "short" or "byte" or "uint" or "ulong" or "ushort" or
            "double" or "float" or "decimal" or "char" or "string" or "bool";
    }

    private static string NormalizeStaticTypeName(string typeName)
    {
        return typeName.ToLowerInvariant() switch
        {
            "int32" => "int",
            "int64" => "long",
            "int16" => "short",
            "uint32" => "uint",
            "uint64" => "ulong",
            "uint16" => "ushort",
            "single" => "float",
            "boolean" => "bool",
            var other => other
        };
    }

    /// <summary>
    /// 规范化类型名称（将别名转换为标准名称）
    /// </summary>
    private string NormalizeTypeName(string typeName)
    {
        var lowerTypeName = typeName.ToLowerInvariant();
        return lowerTypeName switch
        {
            "int" or "int32" => "int",
            "long" or "int64" => "long",
            "short" or "int16" => "short",
            "byte" => "byte",
            "sbyte" => "sbyte",
            "uint" or "uint32" => "uint",
            "ulong" or "uint64" => "ulong",
            "ushort" or "uint16" => "ushort",
            "double" => "double",
            "float" or "single" => "float",
            "bool" or "boolean" => "bool",
            "char" => "char",
            "string" => "string",
            "object" => "object",
            "decimal" => "decimal",
            _ => typeName // 保持原样
        };
    }

    /// <summary>
    /// 内建约束名（非用户接口、非 CLR 类型名）与标量类型的匹配。
    /// 与 <c>GenericConstraintValidator</c> 的 <c>comparable</c> → <see cref="IComparable"/> 映射保持一致。
    /// </summary>
    private static bool SatisfiesBuiltInConstraint(string normalizedConstraint, string normalizedActual)
    {
        return normalizedConstraint.ToLowerInvariant() switch
        {
            "comparable" or "icomparable" => normalizedActual is
                "int" or "long" or "short" or "byte" or "sbyte" or "uint" or "ulong" or "ushort"
                or "double" or "float" or "decimal" or "char" or "string",
            _ => false
        };
    }

    /// <summary>
    /// 按语言的类型声明关系判断实际类型是否可赋值给约束类型：
    /// 同名/别名、显式 implements、接口父接口闭包、父类链（父类实现的接口同样生效）。
    /// </summary>
    private bool IsLanguageTypeAssignable(string actualTypeName, string constraintTypeName)
    {
        if (string.Equals(actualTypeName, constraintTypeName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(NormalizeStaticTypeName(actualTypeName), NormalizeStaticTypeName(constraintTypeName),
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsLanguageTypeAssignableCore(actualTypeName, constraintTypeName,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private bool IsLanguageTypeAssignableCore(string actualTypeName, string constraintTypeName, HashSet<string> visited)
    {
        if (!visited.Add(actualTypeName))
        {
            return false;
        }

        // 实际类型本身是接口时，允许经由父接口链满足约束
        if (InterfaceReaches(actualTypeName, constraintTypeName, new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
        {
            return true;
        }

        var classMetadata = _compiler.GetClassMetadata(actualTypeName);
        if (classMetadata == null)
        {
            return false;
        }

        foreach (var interfaceName in classMetadata.InterfaceNames.Concat(classMetadata.ImplementsInterfaces))
        {
            if (InterfaceReaches(interfaceName, constraintTypeName, new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        if (string.Equals(classMetadata.BaseClassName, constraintTypeName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return classMetadata.BaseClassName is not null &&
               IsLanguageTypeAssignableCore(classMetadata.BaseClassName, constraintTypeName, visited);
    }

    /// <summary>
    /// 判断接口（含父接口闭包）是否到达目标类型名。
    /// </summary>
    private bool InterfaceReaches(string interfaceName, string targetName, HashSet<string> visited)
    {
        if (!visited.Add(interfaceName))
        {
            return false;
        }

        if (string.Equals(interfaceName, targetName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var interfaceMetadata = _compiler.GetInterfaceMetadata(interfaceName);
        if (interfaceMetadata == null)
        {
            return false;
        }

        return interfaceMetadata.ParentInterfaces.Any(parent =>
            InterfaceReaches(parent, targetName, visited));
    }

    /// <summary>
    /// 验证接口约束（鸭子类型检查）
    /// 检查类是否实现了接口的所有方法
    /// </summary>
    private void ValidateInterfaceConstraint(string interfaceName, string actualTypeName, string genericParamName,
        IOldLangTree node)
    {
        // 获取接口的所有方法（包括父接口的方法）
        var requiredMethods = _compiler.GetAllInterfaceMethods(interfaceName);
        if (requiredMethods.Count == 0)
        {
            // 接口没有方法，任何类型都满足约束
            return;
        }

        // 获取类的元数据
        var classMetadata = _compiler.GetClassMetadata(actualTypeName);
        if (classMetadata == null)
        {
            // 内建类型不可能实现用户声明的接口，直接判定不满足；
            // 未知类型（模块/尚未解析的类型）保持保守跳过。
            if (IsKnownNonClassTypeName(actualTypeName))
            {
                throw new ArgumentException(
                    $"类型 '{actualTypeName}' 不满足泛型参数 '{genericParamName}' 的约束 '{interfaceName}'：类型没有实现接口或继承自该基类");
            }

            // 类不存在，无法验证
            // 可能是基本类型或尚未定义的类型，跳过验证
            return;
        }

        // 收集类的所有可调用方法名（含父类继承的方法，与运行期方法查找一致）
        var classMethods = new HashSet<string>();
        CollectClassMethodNames(actualTypeName, classMethods, new HashSet<string>(StringComparer.Ordinal));

        // 检查类是否实现了接口的所有方法
        var missingMethods = requiredMethods.Where(m => !classMethods.Contains(m)).ToList();
        if (missingMethods.Count > 0)
        {
            throw new TypeError(node,
                $"类型 '{actualTypeName}' 不满足泛型参数 '{genericParamName}' 的接口约束 '{interfaceName}'：" +
                $"缺少方法 {string.Join(", ", missingMethods)}");
        }
    }

    /// <summary>
    /// 收集类可调用的全部方法名（含父类继承的方法）。
    /// </summary>
    private void CollectClassMethodNames(string className, HashSet<string> methodNames, HashSet<string> visited)
    {
        if (!visited.Add(className))
        {
            return;
        }

        var metadata = _compiler.GetClassMetadata(className);
        if (metadata == null)
        {
            return;
        }

        foreach (var method in metadata.Methods)
        {
            methodNames.Add(method.Name);
        }

        foreach (var method in metadata.StaticMethods)
        {
            methodNames.Add(method.Name);
        }

        if (metadata.BaseClassName is not null)
        {
            CollectClassMethodNames(metadata.BaseClassName, methodNames, visited);
        }
    }

    /// <summary>
    /// 判断类型名是否已解析到具体类型（内建类型、已声明的类或接口）。
    /// </summary>
    private bool IsResolvableLanguageType(string typeName)
    {
        return IsValueType(typeName) ||
               NormalizeStaticTypeName(typeName) is "string" or "object" or "any" ||
               _compiler.GetClassMetadata(typeName) != null ||
               _compiler.GetInterfaceMetadata(typeName) != null;
    }

    /// <summary>
    /// 判断类型名是否是已知的内建非类类型（不可能实现用户声明的接口）。
    /// </summary>
    private bool IsKnownNonClassTypeName(string typeName)
    {
        if (IsValueType(typeName))
        {
            return true;
        }

        return NormalizeStaticTypeName(typeName) is
            "string" or "object" or "list" or "dict" or "dictionary" or "tuple" or "array" or "function" or "any" or "null";
    }

    /// <summary>
    /// 创建方法的特化版本（替换类型参数）
    /// </summary>
    private FuncLangValue CreateSpecializedMethod(FuncLangValue originalMethod, Dictionary<string, string> typeMapping)
    {
        // 如果没有类型映射，直接返回原始方法
        if (typeMapping.Count == 0)
            return originalMethod;

        // 创建新的参数列表，替换类型参数
        List<LangId>? newIds = null;
        if (originalMethod.Ids != null)
        {
            newIds = new List<LangId>();
            foreach (var param in originalMethod.Ids)
            {
                var paramType = ReplaceTypeParameters(param.AssumptionType ?? "", typeMapping);
                // 创建新的参数，使用替换后的类型
                var newParam = new LangId(param.IdName, paramType, param.DefaultValue, param.IsParams, param.Position);
                newIds.Add(newParam);
            }
        }

        // 替换返回类型
        var returnType = ReplaceTypeParameters(originalMethod.Id?.AssumptionType ?? "", typeMapping);

        // 创建新的函数值，使用替换后的参数和返回类型
        var newId = originalMethod.Id != null
            ? new LangId(originalMethod.Id.IdName, returnType, originalMethod.Id.DefaultValue, originalMethod.Id.IsParams, originalMethod.Id.Position)
            : null;

        return new FuncLangValue(newId, newIds ?? [], originalMethod.BlockStatement);
    }

    /// <summary>创建泛型类异步方法的特化版本（替换参数与返回类型中的类型参数）。</summary>
    private AsyncFuncLangValue CreateSpecializedAsyncMethod(AsyncFuncLangValue originalMethod,
        Dictionary<string, string> typeMapping)
    {
        if (typeMapping.Count == 0)
            return originalMethod;

        List<LangId>? newIds = null;
        if (originalMethod.Ids is not null)
        {
            newIds = [];
            foreach (var param in originalMethod.Ids)
            {
                var paramType = ReplaceTypeParameters(param.AssumptionType ?? "", typeMapping);
                newIds.Add(new LangId(param.IdName, paramType, param.DefaultValue, param.IsParams, param.Position));
            }
        }

        var returnType = ReplaceTypeParameters(originalMethod.Id?.AssumptionType ?? "", typeMapping);
        var newId = originalMethod.Id is not null
            ? new LangId(originalMethod.Id.IdName, returnType, originalMethod.Id.DefaultValue,
                originalMethod.Id.IsParams, originalMethod.Id.Position)
            : null;
        return new AsyncFuncLangValue(newId, newIds ?? [], originalMethod.BlockStatement,
            originalMethod.Position)
        {
            DocComment = originalMethod.DocComment,
            Decorators = originalMethod.Decorators
        };
    }

    /// <summary>
    /// 解析简单类型名称
    /// </summary>
    private string ResolveSimpleTypeName(string typeName)
    {
        // 将Old8Lang类型名称转换为字节码表示
        return typeName.ToLowerInvariant() switch
        {
            "int" => "int",
            "string" => "string",
            "double" => "double",
            "bool" => "bool",
            "char" => "char",
            "void" => "void",
            "object" => "object",
            _ => typeName
        };
    }

    /// <summary>
    /// 替换类型字符串中的类型参数（支持嵌套泛型）
    /// 例如：SortedList&lt;T> + {T: Number} => SortedList&lt;Number>
    /// </summary>
    private string ReplaceTypeParameters(string typeName, Dictionary<string, string> typeMapping)
    {
        if (string.IsNullOrEmpty(typeName) || typeMapping.Count == 0)
            return typeName;

        // 可空注解 T?：先替换基础类型再补回 ?，否则 T? 整体匹配不到映射
        if (typeName.EndsWith('?'))
        {
            var replacedBase = ReplaceTypeParameters(typeName[..^1].Trim(), typeMapping);
            return replacedBase.EndsWith('?') ? replacedBase : replacedBase + "?";
        }

        // 如果类型名称不包含泛型参数标记，直接检查是否需要替换
        if (!typeName.Contains('<') && !typeName.Contains('$'))
        {
            return typeMapping.TryGetValue(typeName, out var mappedType) ? mappedType : typeName;
        }

        // 处理泛型类型：ClassName<T1, T2, ...>
        if (typeName.Contains('<'))
        {
            var genericStart = typeName.IndexOf('<');
            var genericEnd = typeName.LastIndexOf('>');

            if (genericStart > 0 && genericEnd > genericStart)
            {
                var baseName = typeName.Substring(0, genericStart);
                var typeArgs = typeName.Substring(genericStart + 1, genericEnd - genericStart - 1);

                // 分割类型参数并递归替换
                var typeArgList = SplitGenericTypeArgs(typeArgs);
                var replacedTypeArgs = typeArgList.Select(arg => ReplaceTypeParameters(arg.Trim(), typeMapping)).ToArray();

                return $"{baseName}<{string.Join(", ", replacedTypeArgs)}>";
            }
        }

        // 处理特化类型：ClassName$T1_T2_...
        if (typeName.Contains('$'))
        {
            var dollarIndex = typeName.IndexOf('$');
            var baseName = typeName.Substring(0, dollarIndex);
            var typeArgs = typeName.Substring(dollarIndex + 1);

            // 分割类型参数并替换
            var typeArgList = typeArgs.Split('_');
            var replacedTypeArgs = typeArgList.Select(arg =>
                typeMapping.TryGetValue(arg, out var mappedType) ? mappedType : arg
            ).ToArray();

            return $"{baseName}${string.Join("_", replacedTypeArgs)}";
        }

        return typeName;
    }
}
