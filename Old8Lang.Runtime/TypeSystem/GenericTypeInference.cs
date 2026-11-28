using Old8Lang.Syntax;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;

using Old8Lang.AST.Visitor;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 泛型类型推断引擎
/// 从函数调用参数自动推断泛型类型参数
/// </summary>
public class GenericTypeInference(TypeAnnotationManager typeAnnotationManager)
{
    /// <summary>
    /// 从函数调用参数推断泛型类型
    /// </summary>
    /// <param name="funcValue">泛型函数</param>
    /// <param name="callArguments">调用参数</param>
    /// <param name="manager">变量管理器</param>
    /// <param name="position">源代码位置</param>
    /// <returns>推断出的类型参数映射，如果失败则返回 null</returns>
    public Dictionary<string, ITypeInfo>? InferFunctionTypeArguments(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        Interpreter.VariateManager manager,
        SourcePosition position)
    {
        if (!funcValue.IsGeneric)
        {
            return null;
        }

        return InferTypeArgumentsFromParameters(
            funcValue.GenericParameters!,
            funcValue.Ids,
            callArguments,
            manager);
    }

    /// <summary>
    /// 从参数列表与实参推断泛型类型（泛型函数与泛型类构造函数共用）。
    /// </summary>
    /// <param name="genericParameters">泛型参数定义</param>
    /// <param name="parameters">形参列表</param>
    /// <param name="callArguments">调用参数</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>推断出的类型参数映射，如果失败则返回 null</returns>
    private Dictionary<string, ITypeInfo>? InferTypeArgumentsFromParameters(
        IReadOnlyList<GenericParameter> genericParameters,
        IReadOnlyList<LangId>? parameters,
        List<LangExpression> callArguments,
        Interpreter.VariateManager manager)
    {
        if (parameters is null)
        {
            return null;
        }

        // 检查参数数量是否匹配（考虑默认参数）
        var requiredParamCount = parameters.Count(id => id.DefaultValue is null);
        var totalParamCount = parameters.Count;

        if (callArguments.Count < requiredParamCount || callArguments.Count > totalParamCount)
        {
            return null; // 参数数量不匹配，无法推断
        }

        // 创建类型参数映射
        var typeArgMapping = new Dictionary<string, ITypeInfo>();

        // 遍历函数参数，尝试从调用参数推断类型
        for (int i = 0; i < callArguments.Count && i < totalParamCount; i++)
        {
            var paramId = parameters[i];
            var callArg = callArguments[i];

            // 获取参数的类型注解
            var paramTypeAnnotation = paramId.AssumptionType;
            if (string.IsNullOrEmpty(paramTypeAnnotation))
            {
                continue; // 没有类型注解，跳过
            }

            // 解析参数类型注解，提取泛型参数
            var genericParamsInType = ExtractGenericParametersFromType(paramTypeAnnotation);
            if (genericParamsInType.Count == 0)
            {
                continue; // 没有泛型参数，跳过
            }

            // 推断调用参数的类型
            var argType = InferArgumentType(callArg, manager);
            if (argType is null)
            {
                continue; // 无法推断参数类型，跳过
            }

            // 匹配泛型参数
            if (!MatchTypePattern(paramTypeAnnotation, argType, typeArgMapping))
            {
                return null; // 类型不匹配，推断失败
            }
        }

        // 检查是否所有泛型参数都已推断
        foreach (var genericParam in genericParameters)
        {
            if (!typeArgMapping.ContainsKey(genericParam.Name))
            {
                // 无法推断所有类型参数
                return null;
            }
        }

        return typeArgMapping;
    }

    /// <summary>
    /// 从类型注解字符串中提取泛型参数名称
    /// 例如: "List&lt;T>" -> ["T"], "Dictionary&lt;K, V>" -> ["K", "V"]
    /// </summary>
    private HashSet<string> ExtractGenericParametersFromType(string typeAnnotation)
    {
        var result = new HashSet<string>();

        // 简单解析：查找 < 和 > 之间的内容
        var startIndex = typeAnnotation.IndexOf('<');
        var endIndex = typeAnnotation.LastIndexOf('>');

        if (startIndex == -1 || endIndex == -1 || startIndex >= endIndex)
        {
            // 检查是否是单个类型参数（如 "T"）
            if (char.IsUpper(typeAnnotation[0]) && typeAnnotation.Length <= 3)
            {
                result.Add(typeAnnotation);
            }

            return result;
        }

        // 提取 < > 之间的内容
        var genericPart = typeAnnotation.Substring(startIndex + 1, endIndex - startIndex - 1);

        // 按逗号分割（需要考虑嵌套泛型）
        var parts = SplitGenericArguments(genericPart);

        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            // 递归提取嵌套泛型参数
            var nested = ExtractGenericParametersFromType(trimmed);
            foreach (var n in nested)
            {
                result.Add(n);
            }
        }

        return result;
    }

    /// <summary>
    /// 分割泛型参数（考虑嵌套）
    /// 例如: "T, List&lt;U>" -> ["T", "List&lt;U>"]
    /// </summary>
    private List<string> SplitGenericArguments(string args)
    {
        var result = new List<string>();
        var current = "";
        var depth = 0;

        foreach (var ch in args)
        {
            if (ch == '<')
            {
                depth++;
                current += ch;
            }
            else if (ch == '>')
            {
                depth--;
                current += ch;
            }
            else if (ch == ',' && depth == 0)
            {
                result.Add(current.Trim());
                current = "";
            }
            else
            {
                current += ch;
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.Trim());
        }

        return result;
    }

    /// <summary>
    /// 推断表达式的类型
    /// </summary>
    private ITypeInfo? InferArgumentType(LangExpression expr, Interpreter.VariateManager manager)
    {
        // 调用语法在类型推断内部统一按运行时 Instance 处理（与 Dot/静态类分派保持一致）。
        if (expr is CallExpression callExpression) expr = callExpression.ToInstance();

        try
        {
            // 对于字面量，直接返回其类型
            switch (expr)
            {
                case ScalarLiteralExpression literal:
                    var typeName = literal.Kind switch
                    {
                        LiteralKind.Int => "int",
                        LiteralKind.Double => "double",
                        LiteralKind.String => "string",
                        LiteralKind.Bool => "bool",
                        LiteralKind.Char => "char",
                        _ => null
                    };
                    return typeName is null ? null : typeAnnotationManager.GetTypeFamily().GetType(typeName);

                case IntLangValue:
                    return typeAnnotationManager.GetTypeFamily().GetType("int");

                case DoubleLangValue:
                    return typeAnnotationManager.GetTypeFamily().GetType("double");

                case StringLangValue:
                    return typeAnnotationManager.GetTypeFamily().GetType("string");

                case BoolLangValue:
                    return typeAnnotationManager.GetTypeFamily().GetType("bool");

                case CharLangValue:
                    return typeAnnotationManager.GetTypeFamily().GetType("char");

                case NullLangValue:
                    // null 可以匹配任何引用类型
                    return null;

                case LangId id:
                    // 查找变量类型
                    var value = manager.GetValue(id);
                    if (value is not null)
                    {
                        return GetTypeInfoFromValue(value);
                    }

                    return null;

                case Instance instance:
                    // 类实例化：直接按类名推断，避免为了推断类型而把构造函数执行两次
                    var calleeValue = manager.GetValue(instance.Id) ?? manager.GetAny(instance.Id);
                    if (calleeValue is TypeTemplate typeTemplate)
                    {
                        return new ClassTypeInfo(typeTemplate.ClassName);
                    }

                    // 函数调用只按返回注解静态推断。这里不再「试执行」实参表达式：
                    // 实参会被求值两次（推断一次、真正调用一次），带副作用的表达式会出错。
                    var funcValue = calleeValue as FuncLangValue;
                    var returnTypeAnnotation = funcValue?.Id?.AssumptionType;
                    if (!string.IsNullOrEmpty(returnTypeAnnotation))
                    {
                        // 返回类型注解可能写作 "int"，也可能带箭头 "-> int"
                        var arrowIndex = returnTypeAnnotation.IndexOf("->", StringComparison.Ordinal);
                        var returnTypePart = arrowIndex != -1
                            ? returnTypeAnnotation.Substring(arrowIndex + 2).Trim()
                            : returnTypeAnnotation.Trim();
                        var returnType = typeAnnotationManager.GetTypeFamily().GetType(returnTypePart);
                        if (returnType is not null)
                        {
                            return returnType;
                        }

                        // 返回注解本身是泛型参数（如 identity<T>(x:T) -> T）：
                        // 先按该函数自己的实参推断出映射，再把 T 换成具体类型。
                        if (funcValue is { IsGeneric: true } &&
                            funcValue.GenericParameters!.Any(parameter => parameter.Name == returnTypePart))
                        {
                            var innerMapping = InferFunctionTypeArguments(
                                funcValue, instance.Ids ?? [], manager, instance.Position);
                            if (innerMapping is not null && innerMapping.TryGetValue(returnTypePart, out var mappedType))
                            {
                                return mappedType;
                            }
                        }
                    }

                    return null;

                default:
                    // 对于复杂表达式，尝试执行并获取结果类型
                    // 注意：这可能有副作用，需要谨慎使用
                    return null;
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 从运行时值获取类型信息
    /// </summary>
    private ITypeInfo? GetTypeInfoFromValue(LangValueType value)
    {
        return value switch
        {
            IntLangValue => typeAnnotationManager.GetTypeFamily().GetType("int"),
            DoubleLangValue => typeAnnotationManager.GetTypeFamily().GetType("double"),
            StringLangValue => typeAnnotationManager.GetTypeFamily().GetType("string"),
            BoolLangValue => typeAnnotationManager.GetTypeFamily().GetType("bool"),
            CharLangValue => typeAnnotationManager.GetTypeFamily().GetType("char"),
            // 用户定义类的实例：类型族里通常没有登记，直接按类名构造类型信息
            AnyLangValue anyValue => new ClassTypeInfo(anyValue.ClassId.IdName),
            TypeTemplate template => new ClassTypeInfo(template.ClassName),
            _ => null
        };
    }

    /// <summary>
    /// 两个数值类型取更宽的那个（int + double → double），非数值类型返回 null。
    /// </summary>
    private static ITypeInfo? PromoteNumeric(ITypeInfo left, ITypeInfo right)
    {
        static int Rank(string name) => name switch
        {
            "int" or "char" or "long" or "short" or "byte" => 1,
            "float" or "double" => 2,
            _ => 0
        };

        var leftRank = Rank(left.Name);
        var rightRank = Rank(right.Name);
        if (leftRank == 0 || rightRank == 0)
        {
            return null;
        }

        return leftRank >= rightRank ? left : right;
    }

    /// <summary>
    /// 匹配类型模式
    /// 例如: 模式 "T" 匹配 "int" -> {T: int}
    ///       模式 "List&lt;T>" 匹配 "List&lt;int>" -> {T: int}
    /// </summary>
    private bool MatchTypePattern(
        string pattern,
        ITypeInfo actualType,
        Dictionary<string, ITypeInfo> typeArgMapping)
    {
        // 可空泛型参数写作 T?：匹配时按去掉问号的 T 建立映射
        var trimmedPattern = pattern.Trim();
        if (trimmedPattern.EndsWith('?'))
        {
            trimmedPattern = trimmedPattern[..^1];
        }

        // 检查是否是单个类型参数
        if (trimmedPattern.Length > 0 && trimmedPattern.Length <= 3 &&
            char.IsUpper(trimmedPattern[0]) && !trimmedPattern.Contains('<'))
        {
            // 这是一个类型参数
            if (typeArgMapping.TryGetValue(trimmedPattern, out var existingType))
            {
                if (existingType.Name == actualType.Name)
                {
                    return true;
                }

                // 多个实参给出不同数值类型时取提升后的类型（int + double → double），
                // 与多分支 return / 集合元素合并的规则保持一致。
                var promoted = PromoteNumeric(existingType, actualType);
                if (promoted is not null)
                {
                    typeArgMapping[trimmedPattern] = promoted;
                    return true;
                }

                return false;
            }
            else
            {
                // 添加新的映射
                typeArgMapping[trimmedPattern] = actualType;
                return true;
            }
        }

        // 检查是否是泛型类型
        var patternGenericStart = pattern.IndexOf('<');
        if (patternGenericStart != -1)
        {
            // 提取基础类型名称
            var patternBaseName = pattern.Substring(0, patternGenericStart);

            // 检查实际类型是否也是同样的泛型类型
            if (!actualType.Name.StartsWith(patternBaseName))
            {
                return false;
            }

            // 提取泛型参数
            var patternGenericEnd = pattern.LastIndexOf('>');
            var patternGenericArgs = pattern.Substring(patternGenericStart + 1,
                patternGenericEnd - patternGenericStart - 1);

            var patternArgs = SplitGenericArguments(patternGenericArgs);

            // 从实际类型中提取泛型参数进行匹配
            var actualGenericArgs = ExtractGenericArgumentsFromType(actualType);
            if (actualGenericArgs is null || actualGenericArgs.Count != patternArgs.Count)
            {
                return false; // 泛型参数数量不匹配
            }

            // 递归匹配每个泛型参数
            for (int i = 0; i < patternArgs.Count; i++)
            {
                var patternArg = patternArgs[i].Trim();
                var actualArg = actualGenericArgs[i];

                if (!MatchTypePattern(patternArg, actualArg, typeArgMapping))
                {
                    return false;
                }
            }

            return true;
        }

        // 简单类型匹配
        return pattern == actualType.Name;
    }

    /// <summary>
    /// 从类实例化参数推断泛型类型。
    /// </summary>
    /// <remarks>
    /// Old8Lang 的构造函数是用户定义的 init 方法，因此按 init 的形参注解推断：
    /// <c>class Box&lt;T?&gt; { init(v: T?) }</c> + <c>Box(123)</c> → <c>{T: int}</c>。
    /// </remarks>
    public Dictionary<string, ITypeInfo>? InferClassTypeArguments(
        TypeTemplate typeTemplate,
        List<LangExpression> constructorArguments,
        Interpreter.VariateManager manager,
        SourcePosition position)
    {
        if (!typeTemplate.IsGeneric)
        {
            return null;
        }

        // 找到用户定义的 init 构造函数
        FuncLangValue? init = null;
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (memberId.IdName == "init" && memberExpr is FuncLangValue funcValue)
            {
                init = funcValue;
                break;
            }
        }

        if (init?.Ids is null)
        {
            return null;
        }

        return InferTypeArgumentsFromParameters(
            typeTemplate.GenericParameters!,
            init.Ids,
            constructorArguments,
            manager);
    }

    /// <summary>
    /// 从 ITypeInfo 中提取泛型参数列表
    /// 例如: GenericTypeInfo(List&lt;int>) -> [int的TypeInfo]
    /// </summary>
    /// <param name="typeInfo">要提取的类型</param>
    /// <returns>泛型参数列表，如果不是泛型类型或提取失败则返回 null</returns>
    private List<ITypeInfo>? ExtractGenericArgumentsFromType(ITypeInfo typeInfo)
    {
        // 如果是 GenericTypeInfo 实例，直接从 TypeArguments 中提取
        if (typeInfo is GenericTypeInfo genericTypeInfo)
        {
            if (genericTypeInfo is { IsGenericInstance: true, TypeArguments: not null })
            {
                // 返回泛型参数列表（按照 TypeParameters 的顺序）
                var result = new List<ITypeInfo>();
                foreach (var paramName in genericTypeInfo.TypeParameters)
                {
                    if (genericTypeInfo.TypeArguments.TryGetValue(paramName, out var argType))
                    {
                        result.Add(argType);
                    }
                    else
                    {
                        // 参数缺失，返回 null
                        return null;
                    }
                }
                return result;
            }
        }

        // 如果类型名称包含泛型信息（例如 "List<int>"），尝试从名称中解析
        var typeName = typeInfo.Name;
        var genericStart = typeName.IndexOf('<');
        if (genericStart != -1)
        {
            var genericEnd = typeName.LastIndexOf('>');
            if (genericEnd > genericStart)
            {
                var genericPart = typeName.Substring(genericStart + 1, genericEnd - genericStart - 1);
                var argNames = SplitGenericArguments(genericPart);

                var result = new List<ITypeInfo>();
                foreach (var argName in argNames)
                {
                    var trimmedName = argName.Trim();
                    // 尝试从 TypeFamily 获取类型
                    var argType = typeAnnotationManager.GetTypeFamily().GetType(trimmedName);
                    result.Add(argType ??
                               // 如果找不到类型，创建一个基本类型
                               new PrimitiveTypeInfo(trimmedName));
                }

                if (result.Count > 0)
                {
                    return result;
                }
            }
        }

        // 不是泛型类型或无法提取
        return null;
    }
}