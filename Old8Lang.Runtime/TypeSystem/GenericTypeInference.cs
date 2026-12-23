using Old8Lang.Syntax;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LangParser;

using Old8Lang.Semantic;
using Old8Lang.AST.Visitor;
using Old8Lang.AST.Statement;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 泛型类型推断引擎
/// 从函数调用参数自动推断泛型类型参数
/// </summary>
public class GenericTypeInference(TypeAnnotationManager typeAnnotationManager)
{
    /// <summary>可选成员类型解析器（由调用后端提供类/record 元数据来源）。</summary>
    public Func<ITypeInfo, string, ITypeInfo?>? MemberTypeResolver { get; init; }

    /// <summary>可选类名解析器（IL/VM 等无解释器变量表的后端登记已知类）。</summary>
    public Func<string, ITypeInfo?>? ClassTypeResolver { get; init; }

    /// <summary>可选标识符类型解析器（IL 等后端从局部注解/逻辑类型提供源类型名）。</summary>
    public Func<LangId, ITypeInfo?>? IdentifierTypeResolver { get; init; }

    /// <summary>可选泛型/用户函数解析器（IL/VM 后端从函数表提供 AST 声明）。</summary>
    public Func<string, FuncLangValue?>? FunctionResolver { get; init; }

    /// <summary>可选用函数调用返回类型解析器（后端按既有元数据补充非内置函数的返回注解）。</summary>
    public Func<string, IReadOnlyList<LangExpression>, IReadOnlyDictionary<string, ITypeInfo>?, ITypeInfo?>? CallReturnTypeResolver { get; init; }

    /// <summary>
    /// 从函数调用参数推断泛型类型
    /// </summary>
    /// <param name="outerLocals">参数。</param>
    /// <param name="funcValue">泛型函数</param>
    /// <param name="callArguments">调用参数</param>
    /// <param name="manager">变量管理器</param>
    /// <param name="position">源代码位置</param>
    /// <returns>推断出的类型参数映射，如果失败则返回 null</returns>
    public Dictionary<string, ITypeInfo>? InferFunctionTypeArguments(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        Interpreter.VariateManager? manager,
        SourcePosition position,
        IReadOnlyDictionary<string, ITypeInfo>? outerLocals = null)
    {
        if (!funcValue.IsGeneric)
        {
            return null;
        }

        return InferTypeArgumentsFromParameters(
            funcValue.GenericParameters!,
            funcValue.Ids,
            callArguments,
            manager,
            outerLocals: outerLocals);
    }

    /// <summary>
    /// 供 execution 后端直接基于调用 AST 推断泛型参数，可接收 CLR 侧兜底类型。
    /// </summary>
    public Dictionary<string, ITypeInfo>? InferTypeArgumentsFromSyntax(
        IReadOnlyList<GenericParameter> genericParameters,
        IReadOnlyList<LangId>? parameters,
        List<LangExpression> callArguments,
        Interpreter.VariateManager? manager = null,
        IReadOnlyList<ITypeInfo?>? fallbackArgumentTypes = null,
        IReadOnlyDictionary<string, ITypeInfo>? outerLocals = null) =>
        InferTypeArgumentsFromParameters(genericParameters, parameters, callArguments, manager,
            fallbackArgumentTypes, outerLocals);

    /// <summary>
    /// 解析函数类型模式（如 function&lt;list&lt;T&gt;, U&gt;）的形参类型，并用已推断的类型实参替换。
    /// 供 IL/VM 将调用点的函数签名上下文传回 Lambda 形参元数据，保持各后端同一套模式解析。
    /// </summary>
    public static List<string>? ResolveFunctionParameterTypes(
        string? functionTypePattern,
        IReadOnlyDictionary<string, ITypeInfo>? typeArguments = null)
    {
        if (string.IsNullOrWhiteSpace(functionTypePattern) ||
            !TryParseFunctionPattern(functionTypePattern, out var parameters, out _))
        {
            return null;
        }

        if (typeArguments is not { Count: > 0 })
        {
            return parameters;
        }

        var mapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
        foreach (var (name, type) in typeArguments)
        {
            mapping[name] = type;
        }

        return [.. parameters.Select(parameter => FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(parameter.Trim(), mapping))];
    }

    /// <summary>提取集合类型（list&lt;T&gt; / array&lt;T&gt;）的元素类型文本；非集合形状返回 null。</summary>
    public static string? ResolveCollectionElementType(string? collectionType)
    {
        if (string.IsNullOrWhiteSpace(collectionType))
        {
            return null;
        }

        var trimmed = collectionType.Trim();
        if (trimmed.EndsWith('?'))
        {
            trimmed = trimmed[..^1].Trim();
        }

        var open = trimmed.IndexOf('<');
        if (open <= 0 || !trimmed.EndsWith('>'))
        {
            return null;
        }

        var baseName = trimmed[..open].Trim();
        if (!baseName.Equals("list", StringComparison.OrdinalIgnoreCase) &&
            !baseName.Equals("array", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var inner = trimmed[(open + 1)..^1].Trim();
        return inner.Length == 0 ? null : inner;
    }

    /// <summary>
    /// 从参数列表与实参推断泛型类型（泛型函数与泛型类构造函数共用）。
    /// </summary>
    /// <param name="fallbackArgumentTypes">参数。</param>
    /// <param name="outerLocals">参数。</param>
    /// <param name="genericParameters">泛型参数定义</param>
    /// <param name="parameters">形参列表</param>
    /// <param name="callArguments">调用参数</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>推断出的类型参数映射，如果失败则返回 null</returns>
    private Dictionary<string, ITypeInfo>? InferTypeArgumentsFromParameters(
        IReadOnlyList<GenericParameter> genericParameters,
        IReadOnlyList<LangId>? parameters,
        List<LangExpression> callArguments,
        Interpreter.VariateManager? manager,
        IReadOnlyList<ITypeInfo?>? fallbackArgumentTypes = null,
        IReadOnlyDictionary<string, ITypeInfo>? outerLocals = null)
    {
        if (parameters is null)
        {
            var defaultsOnly = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
            return TryApplyGenericDefaults(genericParameters, defaultsOnly) ? defaultsOnly : null;
        }

        // 检查参数数量是否匹配（考虑默认参数）
        var requiredParamCount = parameters.Count(id => id.DefaultValue is null);
        var totalParamCount = parameters.Count;

        if (callArguments.Count < requiredParamCount || callArguments.Count > totalParamCount)
        {
            return null; // 参数数量不匹配，无法推断
        }

        // 创建类型参数映射；先约束所有非 Lambda 实参，再基于已确定的映射推断 Lambda 签名。
        // 这样依赖顺序（例如 MapRev(f:function<T, U>, item:T)）不再受形参书写顺序影响。
        var typeArgMapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
        var genericParameterNames = genericParameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var argCount = Math.Min(callArguments.Count, totalParamCount);

        bool TryApplyConstraint(int index, bool lambdaPass)
        {
            var paramId = parameters[index];
            var callArg = callArguments[index];
            var paramTypeAnnotation = paramId.AssumptionType;
            if (string.IsNullOrEmpty(paramTypeAnnotation))
            {
                return true;
            }

            if (ExtractGenericParametersFromType(paramTypeAnnotation, genericParameterNames).Count == 0)
            {
                return true;
            }

            ITypeInfo? argType;
            if (callArg is LambdaExpression lambdaArg)
            {
                if (!lambdaPass)
                {
                    return true;
                }

                argType = InferLambdaArgumentType(lambdaArg, paramTypeAnnotation, typeArgMapping, manager,
                    outerLocals);
                if (argType is null && fallbackArgumentTypes is not null && index < fallbackArgumentTypes.Count)
                {
                    argType = fallbackArgumentTypes[index];
                }
            }
            else
            {
                if (lambdaPass)
                {
                    return true;
                }

                argType = InferArgumentType(callArg, manager, outerLocals);
                if (argType is null && fallbackArgumentTypes is not null && index < fallbackArgumentTypes.Count)
                {
                    argType = fallbackArgumentTypes[index];
                }
            }

            if (argType is null)
            {
                return true;
            }

            // 单条约束在副本上试验，只有完整匹配成功才提交，避免部分嵌套映射污染后续约束。
            var trialMapping = new Dictionary<string, ITypeInfo>(typeArgMapping, StringComparer.Ordinal);
            if (!MatchTypePattern(paramTypeAnnotation, argType, trialMapping))
            {
                return false;
            }

            typeArgMapping.Clear();
            foreach (var pair in trialMapping)
            {
                typeArgMapping[pair.Key] = pair.Value;
            }

            return true;
        }

        for (var i = 0; i < argCount; i++)
        {
            if (callArguments[i] is LambdaExpression)
            {
                continue;
            }

            if (!TryApplyConstraint(i, lambdaPass: false))
            {
                return null;
            }
        }

        for (var i = 0; i < argCount; i++)
        {
            if (callArguments[i] is not LambdaExpression)
            {
                continue;
            }

            if (!TryApplyConstraint(i, lambdaPass: true))
            {
                return null;
            }
        }

        // 缺失的尾部泛型参数（或全部）按声明默认类型补齐；引用前面类型参数时使用已确定的映射。
        if (!TryApplyGenericDefaults(genericParameters, typeArgMapping))
        {
            return null;
        }

        return typeArgMapping;
    }

    private bool TryApplyGenericDefaults(IReadOnlyList<GenericParameter> genericParameters,
        Dictionary<string, ITypeInfo> mapping)
    {
        foreach (var parameter in genericParameters)
        {
            if (mapping.ContainsKey(parameter.Name))
                continue;
            if (string.IsNullOrWhiteSpace(parameter.DefaultType))
                return false;
            var defaultText = parameter.DefaultType!;
            var replaced = false;
            foreach (var earlier in genericParameters)
            {
                if (earlier.Name == parameter.Name || !mapping.TryGetValue(earlier.Name, out var earlierType))
                    continue;
                var before = defaultText;
                defaultText = FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(
                    defaultText, new Dictionary<string, ITypeInfo> { [earlier.Name] = earlierType });
                replaced |= before != defaultText;
            }

            _ = replaced;
            var resolved = ResolveNamedType(defaultText);
            if (resolved is null)
                return false;
            mapping[parameter.Name] = resolved;
        }

        return genericParameters.All(parameter => mapping.ContainsKey(parameter.Name));
    }

    /// <summary>
    /// 从类型注解字符串中提取泛型参数名称
    /// 例如: "List&lt;T>" -> ["T"], "Dictionary&lt;K, V>" -> ["K", "V"]
    /// </summary>
    private HashSet<string> ExtractGenericParametersFromType(string typeAnnotation,
        IReadOnlySet<string>? genericParameterNames = null)
    {
        var result = new HashSet<string>();
        var trimmedAnnotation = typeAnnotation.Trim();
        if (trimmedAnnotation.Length == 0)
        {
            return result;
        }

        string RemoveNullable(string text)
        {
            var t = text.Trim();
            return t.EndsWith('?') ? t[..^1].Trim() : t;
        }

        var normalized = RemoveNullable(trimmedAnnotation);
        if (genericParameterNames is not null
                ? genericParameterNames.Contains(normalized)
                : normalized.Length > 0 && char.IsUpper(normalized[0]) && normalized.Length <= 3)
        {
            result.Add(normalized);
            return result;
        }

        // 简单解析：查找 < 和 > 之间的内容
        var startIndex = trimmedAnnotation.IndexOf('<');
        var endIndex = trimmedAnnotation.LastIndexOf('>');

        if (startIndex == -1 || endIndex == -1 || startIndex >= endIndex)
        {
            return result;
        }

        // 提取 < > 之间的内容
        var genericPart = trimmedAnnotation.Substring(startIndex + 1, endIndex - startIndex - 1);

        // 按逗号分割（需要考虑嵌套泛型）
        var parts = SplitGenericArguments(genericPart);

        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            // 递归提取嵌套泛型参数
            var nested = ExtractGenericParametersFromType(trimmed, genericParameterNames);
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
    private List<string> SplitGenericArguments(string args) => GenericArgumentTextSplitter.Split(args);

    /// <summary>
    /// 推断表达式的类型
    /// </summary>
    private ITypeInfo? InferArgumentType(LangExpression expr, Interpreter.VariateManager? manager,
        IReadOnlyDictionary<string, ITypeInfo>? locals = null)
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
                        LiteralKind.RawString => "string",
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

                // 容器字面量递归保留元素类型（list<User>、list<list<int>> 等）；
                // 空集合或无法统一元素类型时只返回基础名，由明确注解/运行时元数据补充证据。
                case ArrayLiteralExpression arrayLiteral:
                    return InferCollectionLiteralType("array", arrayLiteral.Elements, manager, locals);

                case ListLiteralExpression listLiteral:
                    return InferCollectionLiteralType("list", listLiteral.Elements, manager, locals);

                case DictionaryLiteralExpression dictLiteral:
                    return InferDictionaryLiteralType(dictLiteral, manager, locals);

                case ListLangValue or ArrayLangValue or DictionaryLangValue or TupleLangValue:
                    var literalValueType = expr;
                    return GetTypeInfoFromValue((LangValueType)literalValueType);

                // 二元/一元运算按操作数的已知类型静态推断结果类型；
                // 不执行表达式，避免带副作用的实参被求值两次。
                case Operation operation:
                    if (operation.Opera == LangTokenType.Dot && operation.Left is not null &&
                        operation.Right is LangId memberId)
                    {
                        var ownerType = InferArgumentType(operation.Left, manager, locals);
                        return ownerType is null
                            ? null
                            : ResolveMemberType(ownerType, memberId.IdName, manager);
                    }

                    return InferOperationType(operation, manager, locals);

                case NullLangValue:
                    // null 可以匹配任何引用类型
                    return null;

                case LangId id:
                    // 局部（Lambda 形参）优先于运行时变量表
                    if (locals is not null && locals.TryGetValue(id.IdName, out var localType))
                    {
                        return localType;
                    }

                    if (IdentifierTypeResolver?.Invoke(id) is { } declaredType)
                    {
                        return declaredType;
                    }

                    // 查找变量类型
                    var value = manager?.GetValue(id);
                    if (value is not null)
                    {
                        return GetTypeInfoFromValue(value);
                    }

                    return null;

                case Instance instance:
                    // 类实例化：直接按类名推断，避免为了推断类型而把构造函数执行两次
                    var calleeValue = manager?.GetValue(instance.Id) ?? manager?.GetAny(instance.Id);
                    if (calleeValue is TypeTemplate typeTemplate)
                    {
                        return new ClassTypeInfo(typeTemplate.ClassName);
                    }

                    if (calleeValue is null)
                    {
                        if (ClassTypeResolver?.Invoke(instance.Id.IdName) is { } resolvedClass)
                        {
                            return resolvedClass;
                        }

                        if (TypeTemplate.FindType(instance.Id.IdName) is { } registeredTemplate)
                        {
                            return new ClassTypeInfo(registeredTemplate.ClassName);
                        }
                    }

                    // 函数调用只按返回注解静态推断。这里不再「试执行」实参表达式：
                    // 实参会被求值两次（推断一次、真正调用一次），带副作用的表达式会出错。
                    var funcValue = calleeValue as FuncLangValue ?? FunctionResolver?.Invoke(instance.Id.IdName);
                    var callArguments = instance.Ids ?? [];

                    // 函数类型变量/形参/闭包携带的完整签名是调用返回类型的直接证据：
                    // function<A, B> 绑定到 fn 后，fn(x) 的返回类型按签名解析为 B 的实参。
                    // 优先采用显式绑定元数据（locals/静态注解/运行时闭包签名），不执行表达式。
                    if (TryGetCallableSignatureTypeInfo(instance, calleeValue, funcValue, locals) is { } signatureType &&
                        TypeChecker.TryGetFunctionReturnType(signatureType.Name, callArguments.Count, out var signatureReturn))
                    {
                        var resolvedSignatureReturn = ResolveNamedType(signatureReturn);
                        if (resolvedSignatureReturn is not null)
                        {
                            return resolvedSignatureReturn;
                        }
                    }

                    var returnTypeAnnotation = funcValue?.Id?.AssumptionType;
                    if (!string.IsNullOrEmpty(returnTypeAnnotation))
                    {
                        // 返回类型注解可能写作 "int"，也可能带箭头 "-> int"
                        var arrowIndex = returnTypeAnnotation.IndexOf("->", StringComparison.Ordinal);
                        var returnTypePart = arrowIndex != -1
                            ? returnTypeAnnotation.Substring(arrowIndex + 2).Trim()
                            : returnTypeAnnotation.Trim();
                        var genericNames = funcValue?.GenericParameters?
                            .Select(parameter => parameter.Name)
                            .ToHashSet(StringComparer.Ordinal);
                        var returnContainsGeneric = genericNames is { Count: > 0 } &&
                            ExtractGenericParametersFromType(returnTypePart, genericNames).Count > 0;
                        if (!returnContainsGeneric)
                        {
                            var returnType = typeAnnotationManager.GetTypeFamily().GetType(returnTypePart);
                            if (returnType is not null)
                            {
                                return returnType;
                            }
                        }

                        // 返回注解引用泛型参数（如 identity<T>(x:T) -> T 或 map<T, U>(...) -> list<U>）：
                        // 先按该函数自己的实参推断出映射，再把注解中的类型参数替换为具体类型。
                        if (funcValue is { IsGeneric: true } && returnContainsGeneric)
                        {
                            var innerMapping = InferTypeArgumentsFromParameters(
                                funcValue.GenericParameters!, funcValue.Ids, callArguments, manager,
                                outerLocals: locals);
                            if (innerMapping is not null)
                            {
                                var substituted = FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(returnTypePart, innerMapping);
                                return ResolveNamedType(substituted);
                            }
                        }
                    }

                    if (CallReturnTypeResolver?.Invoke(instance.Id.IdName, callArguments, locals) is { } customReturn)
                    {
                        return customReturn;
                    }

                    if (RuntimeSemanticBridge.HasGlobalFunction(instance.Id.IdName))
                    {
                        var builtinReturn = RuntimeSemanticBridge.ResolveGlobalReturnType(instance.Id.IdName, callArguments);
                        if (!builtinReturn.IsUnknown && !builtinReturn.IsDynamic)
                        {
                            return builtinReturn.ToTypeInfo();
                        }
                    }

                    return null;

                default:
                    // 对于复杂表达式，尝试执行并获取结果类型
                    // 注意：这可能有副作用，需要谨慎使用
                    return null;
            }
        }
        catch (Exception caughtException) when (caughtException is Error.Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
            return null;
        }
    }

    private ITypeInfo InferCollectionLiteralType(
        string baseName,
        IReadOnlyList<LangExpression> elements,
        Interpreter.VariateManager? manager,
        IReadOnlyDictionary<string, ITypeInfo>? locals)
    {
        if (elements.Count == 0)
        {
            return GetNamedTypeInfo(baseName);
        }

        var commonElementType = InferCommonType(elements, manager, locals);
        return commonElementType is null
            ? GetNamedTypeInfo(baseName)
            : new PrimitiveTypeInfo($"{baseName}<{commonElementType.Name}>");
    }

    private ITypeInfo InferDictionaryLiteralType(
        DictionaryLiteralExpression literal,
        Interpreter.VariateManager? manager,
        IReadOnlyDictionary<string, ITypeInfo>? locals)
    {
        if (literal.Entries.Count == 0)
        {
            return GetNamedTypeInfo("dict");
        }

        var commonKeyType = InferCommonType([.. literal.Entries.Select(entry => entry.Key)], manager, locals);
        var commonValueType = InferCommonType([.. literal.Entries.Select(entry => entry.Value)], manager, locals);
        return commonKeyType is null || commonValueType is null
            ? GetNamedTypeInfo("dict")
            : new PrimitiveTypeInfo($"dict<{commonKeyType.Name}, {commonValueType.Name}>");
    }

    private ITypeInfo? InferCommonType(
        IReadOnlyList<LangExpression> expressions,
        Interpreter.VariateManager? manager,
        IReadOnlyDictionary<string, ITypeInfo>? locals)
    {
        ITypeInfo? common = null;
        foreach (var expression in expressions)
        {
            var inferred = InferArgumentType(expression, manager, locals);
            if (inferred is null)
            {
                return null;
            }

            if (common is null)
            {
                common = inferred;
                continue;
            }

            if (string.Equals(common.Name, inferred.Name, StringComparison.Ordinal))
            {
                continue;
            }

            var promoted = PromoteNumeric(common, inferred);
            if (promoted is null)
            {
                return null;
            }

            common = promoted;
        }

        return common;
    }

    /// <summary>
    /// 结合形参泛型模式（如 function&lt;T, U&gt;）静态推断 Lambda 的签名类型。
    /// 不执行 Lambda 或实参，避免重复副作用；无法确定时返回 null。
    /// </summary>
    private ITypeInfo? InferLambdaArgumentType(
        LambdaExpression lambda,
        string pattern,
        Dictionary<string, ITypeInfo> typeArgMapping,
        Interpreter.VariateManager? manager,
        IReadOnlyDictionary<string, ITypeInfo>? outerLocals = null)
    {
        var parameterTypes = new List<ITypeInfo>();
        ITypeInfo? expectedReturn = null;

        if (TryParseFunctionPattern(pattern, out var patternParameters, out var patternReturn))
        {
            if (patternParameters.Count != lambda.Parameters.Count)
            {
                return null;
            }

            foreach (var patternParameter in patternParameters)
            {
                var resolved = ResolvePatternType(patternParameter, typeArgMapping);
                if (resolved is null)
                {
                    return null;
                }

                parameterTypes.Add(resolved);
            }

            expectedReturn = ResolvePatternType(patternReturn, typeArgMapping);
        }

        var locals = outerLocals is null
            ? new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
            : new Dictionary<string, ITypeInfo>(outerLocals, StringComparer.Ordinal);
        for (var i = 0; i < lambda.Parameters.Count; i++)
        {
            var parameter = lambda.Parameters[i];
            if (!string.IsNullOrWhiteSpace(parameter.AssumptionType))
            {
                var annotated = ResolveNamedType(parameter.AssumptionType);
                if (annotated is null)
                {
                    return null;
                }

                locals[parameter.IdName] = annotated;
            }
            else if (i < parameterTypes.Count)
            {
                locals[parameter.IdName] = parameterTypes[i];
            }
            else
            {
                return null;
            }
        }

        var returnType = InferLambdaReturnType(lambda, locals, manager, expectedReturn);
        if (returnType is null)
        {
            return null;
        }

        var parameterPart = string.Join(", ", lambda.Parameters.Select(p => locals[p.IdName].Name));
        var functionTypeName = parameterPart.Length == 0
            ? $"function<{returnType.Name}>"
            : $"function<{parameterPart}, {returnType.Name}>";
        return new PrimitiveTypeInfo(functionTypeName);
    }

    private ITypeInfo? InferLambdaReturnType(
        LambdaExpression lambda,
        IReadOnlyDictionary<string, ITypeInfo> locals,
        Interpreter.VariateManager? manager,
        ITypeInfo? expectedReturn)
    {
        if (lambda.Id is { AssumptionType: { Length: > 0 } returnAnnotation })
        {
            return ResolvePatternType(returnAnnotation, new Dictionary<string, ITypeInfo>(), locals);
        }

        foreach (var statement in Enumerable.Reverse(lambda.Body.OtherStatements))
        {
            if (statement is ReturnStatement { Expression: not null } returnStatement)
            {
                var inferred = InferArgumentType(returnStatement.Expression, manager, locals);
                if (inferred is not null)
                {
                    return inferred;
                }

                return expectedReturn;
            }
        }

        return expectedReturn;
    }

    private static bool TryParseFunctionPattern(
        string pattern,
        out List<string> parameters,
        out string returnType)
    {
        parameters = [];
        returnType = string.Empty;
        var trimmed = pattern.Trim();
        if (!trimmed.StartsWith("function<", StringComparison.OrdinalIgnoreCase) || !trimmed.EndsWith('>'))
        {
            return false;
        }

        var genericPart = trimmed["function<".Length..^1];
        var parts = GenericArgumentTextSplitter.Split(genericPart);
        if (parts.Count < 2)
        {
            return false;
        }

        for (var i = 0; i < parts.Count - 1; i++)
        {
            parameters.Add(parts[i].Trim());
        }

        returnType = parts[^1].Trim();
        return true;
    }

    private ITypeInfo? ResolvePatternType(
        string pattern,
        Dictionary<string, ITypeInfo> typeArgMapping,
        IReadOnlyDictionary<string, ITypeInfo>? locals = null)
    {
        var trimmed = pattern.Trim();
        var nullable = trimmed.EndsWith('?');
        if (nullable)
        {
            trimmed = trimmed[..^1].Trim();
        }

        ITypeInfo? resolved;
        if (locals is not null && locals.TryGetValue(trimmed, out var localType))
        {
            resolved = localType;
        }
        else if (typeArgMapping.TryGetValue(trimmed, out var mapped))
        {
            resolved = mapped;
        }
        else if (IsGenericParameterPattern(trimmed))
        {
            return null;
        }
        else
        {
            resolved = ResolveNamedType(trimmed);
        }

        if (resolved is null)
        {
            return null;
        }

        return nullable ? new PrimitiveTypeInfo($"{resolved.Name}?") : resolved;
    }

    private static bool IsGenericParameterPattern(string typeName) =>
        typeName.Length > 0 && typeName.Length <= 3 && char.IsUpper(typeName[0]) &&
        !typeName.Contains('<');

    private ITypeInfo? ResolveNamedType(string typeName)
    {
        var trimmed = typeName.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        return typeAnnotationManager.GetTypeFamily().GetType(trimmed) ??
               new PrimitiveTypeInfo(trimmed);
    }

    private ITypeInfo? ResolveMemberType(
        ITypeInfo ownerType,
        string memberName,
        Interpreter.VariateManager? manager)
    {
        if (MemberTypeResolver?.Invoke(ownerType, memberName) is { } custom)
        {
            return custom;
        }

        var baseName = ownerType.Name;
        var genericIndex = baseName.IndexOf('<');
        if (genericIndex > 0)
        {
            baseName = baseName[..genericIndex];
        }

        var template = manager?.ResolveTypeTemplate(baseName) ?? TypeTemplate.FindType(baseName);
        if (template is null)
        {
            return null;
        }

        foreach (var field in template.RecordFields)
        {
            if (field.Name == memberName)
            {
                return string.IsNullOrWhiteSpace(field.Type) || field.Type == "Dynamic"
                    ? GetNamedTypeInfo("any")
                    : ResolveNamedType(field.Type);
            }
        }

        foreach (var (id, expr) in template.Variates)
        {
            if (id.IdName == memberName || id.IdName == PropertyRuntime.GetterName(memberName))
            {
                if (!string.IsNullOrWhiteSpace(id.AssumptionType) && id.AssumptionType != "Dynamic")
                {
                    return ResolveNamedType(id.AssumptionType);
                }

                if (expr is FuncLangValue { Id.AssumptionType: { Length: > 0 } returnType } &&
                    returnType != "Dynamic")
                {
                    return ResolveNamedType(returnType);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 推断二元/一元运算表达式的静态结果类型。
    /// </summary>
    /// <remarks>
    /// 只使用操作数的已知类型做静态推断，绝不在推断阶段执行表达式：
    /// 实参随后还会真正求值一次，执行会带来重复副作用。
    /// 静态判不准的组合（如 <c>^</c> 幂运算的 int/double 分歧）返回 null。
    /// </remarks>
    private ITypeInfo? InferOperationType(Operation operation, Interpreter.VariateManager? manager,
        IReadOnlyDictionary<string, ITypeInfo>? locals = null)
    {
        var leftType = operation.Left is null ? null : InferArgumentType(operation.Left, manager, locals);
        var rightType = operation.Right is null ? null : InferArgumentType(operation.Right, manager, locals);

        // 一元运算：! 得到 bool，负号保持操作数的数值类型
        if (operation.Left is null)
        {
            return operation.Opera switch
            {
                LangTokenType.Exclamation or LangTokenType.NullIdentityCheck => GetNamedTypeInfo("bool"),
                LangTokenType.Minus when IsIntOrDouble(rightType) => rightType,
                _ => null
            };
        }

        switch (operation.Opera)
        {
            // 比较、逻辑与成员判定都得到 bool，与操作数具体类型无关
            case LangTokenType.Equals:
            case LangTokenType.NotEquals:
            case LangTokenType.LessThan:
            case LangTokenType.GreaterThan:
            case LangTokenType.LessThanEquals:
            case LangTokenType.GreaterThanEquals:
            case LangTokenType.In:
            case LangTokenType.Is:
            case LangTokenType.IsNot:
            case LangTokenType.And:
            case LangTokenType.Or:
                return GetNamedTypeInfo("bool");

            // 布尔异或得到 bool；数值 ^ 是幂运算，结果可能是 int 也可能是 double，静态不判
            case LangTokenType.Xor:
                return leftType?.Name == "bool" && rightType?.Name == "bool"
                    ? GetNamedTypeInfo("bool")
                    : null;

            // 字符串拼接：左操作数是 string 时，Plus 对任何右操作数都做拼接
            case LangTokenType.Plus when leftType?.Name == "string":
                return GetNamedTypeInfo("string");

            // 右操作数是 string 时，只有 int/double/string 能与它拼接成 string
            case LangTokenType.Plus
                when rightType?.Name == "string" && leftType?.Name is "int" or "double" or "string":
                return GetNamedTypeInfo("string");

            // int/double 的加减乘除与取模按数值提升推断
            case LangTokenType.Plus:
            case LangTokenType.Minus:
            case LangTokenType.Star:
            case LangTokenType.Slash:
            case LangTokenType.Percent:
                return PromoteArithmeticOperands(leftType, rightType);

            default:
                return null;
        }
    }

    /// <summary>
    /// 按 int/double 的数值提升规则推断算术结果类型；出现其他类型时返回 null。
    /// </summary>
    private ITypeInfo? PromoteArithmeticOperands(ITypeInfo? left, ITypeInfo? right)
    {
        if (!IsIntOrDouble(left) || !IsIntOrDouble(right))
        {
            return null;
        }

        return left!.Name == "double" || right!.Name == "double"
            ? GetNamedTypeInfo("double")
            : GetNamedTypeInfo("int");
    }

    private static bool IsIntOrDouble(ITypeInfo? typeInfo) => typeInfo?.Name is "int" or "double";

    /// <summary>
    /// 按内置类型名取类型信息；类型族未登记的名字（如 tuple）用基本类型信息兜底。
    /// </summary>
    private ITypeInfo GetNamedTypeInfo(string typeName) =>
        typeAnnotationManager.GetTypeFamily().GetType(typeName) ?? new PrimitiveTypeInfo(typeName);

    /// <summary>
    /// 从运行时值获取类型信息
    /// </summary>
    private ITypeInfo? TryGetCallableSignatureTypeInfo(
        Instance instance,
        LangValueType? calleeValue,
        FuncLangValue? funcValue,
        IReadOnlyDictionary<string, ITypeInfo>? locals)
    {
        static bool IsDetailedFunctionType(ITypeInfo? typeInfo) =>
            typeInfo is not null &&
            FunctionTypeDescription.TryParseInvocationSignature(typeInfo.Name, out _, out _);

        var calleeName = instance.Id.IdName;
        if (locals is not null &&
            locals.TryGetValue(calleeName, out var localType) &&
            IsDetailedFunctionType(localType))
        {
            return localType;
        }

        if (!string.IsNullOrWhiteSpace(funcValue?.DeclaredFunctionType) &&
            FunctionTypeDescription.TryParseInvocationSignature(
                funcValue.DeclaredFunctionType, out _, out _))
        {
            return new PrimitiveTypeInfo(funcValue.DeclaredFunctionType.Trim());
        }

        if (calleeValue is FuncLangValue calleeFunc &&
            !string.IsNullOrWhiteSpace(calleeFunc.DeclaredFunctionType) &&
            FunctionTypeDescription.TryParseInvocationSignature(
                calleeFunc.DeclaredFunctionType, out _, out _))
        {
            return new PrimitiveTypeInfo(calleeFunc.DeclaredFunctionType.Trim());
        }

        if (IdentifierTypeResolver?.Invoke(instance.Id) is { } declaredType &&
            IsDetailedFunctionType(declaredType))
        {
            return declaredType;
        }

        // 注入了完整参数/返回注解的具名函数闭包也可作为调用签名证据；
        // 未实例化的泛型函数保留原有泛型推断路径，避免把裸类型参数当具体类型。
        if (funcValue is { IsGeneric: false } &&
            FunctionTypeDescription.TryParseInvocationSignature(
                FunctionTypeDescription.Describe(funcValue), out _, out _))
        {
            return new PrimitiveTypeInfo(FunctionTypeDescription.Describe(funcValue));
        }

        if (calleeValue is FuncLangValue { IsGeneric: false } calleeClosure &&
            FunctionTypeDescription.TryParseInvocationSignature(
                FunctionTypeDescription.Describe(calleeClosure), out _, out _))
        {
            return new PrimitiveTypeInfo(FunctionTypeDescription.Describe(calleeClosure));
        }

        return null;
    }

    private ITypeInfo? GetTypeInfoFromValue(LangValueType value)
    {
        return value switch
        {
            IntLangValue => typeAnnotationManager.GetTypeFamily().GetType("int"),
            FuncLangValue funcValue when !funcValue.IsGeneric &&
                !string.IsNullOrWhiteSpace(funcValue.DeclaredFunctionType) &&
                FunctionTypeDescription.TryParseInvocationSignature(
                    funcValue.DeclaredFunctionType, out _, out _) =>
                new PrimitiveTypeInfo(funcValue.DeclaredFunctionType.Trim()),
            DoubleLangValue => typeAnnotationManager.GetTypeFamily().GetType("double"),
            StringLangValue => typeAnnotationManager.GetTypeFamily().GetType("string"),
            BoolLangValue => typeAnnotationManager.GetTypeFamily().GetType("bool"),
            CharLangValue => typeAnnotationManager.GetTypeFamily().GetType("char"),
            // 容器值保留已登记的元素类型；未登记时按当前元素值推导公共类型，
            // 空集合仍退回基础名，等待显式注解/形参绑定补齐元数据。
            ListLangValue list => GetCollectionTypeInfo("list", list.ElementType,
                list.Values.Count > 0 ? list.Values.Select(v => (LangValueType?)v) : null),
            ArrayLangValue array => GetCollectionTypeInfo("array", array.ElementType,
                array.RunResult.Length > 0 ? array.RunResult.Select(v => (LangValueType?)v) : null),
            DictionaryLangValue dict => GetDictionaryTypeInfo(dict),
            TupleLangValue => GetNamedTypeInfo("tuple"),
            // 用户定义类的实例：类型族里通常没有登记，直接按类名构造类型信息
            AnyLangValue anyValue => new ClassTypeInfo(anyValue.ClassId.IdName),
            TypeTemplate template => new ClassTypeInfo(template.ClassName),
            _ => null
        };
    }

    private ITypeInfo GetCollectionTypeInfo(string baseName, string? declaredElementType,
        IEnumerable<LangValueType?>? elements)
    {
        if (!string.IsNullOrWhiteSpace(declaredElementType))
        {
            return new PrimitiveTypeInfo($"{baseName}<{declaredElementType.Trim()}>");
        }

        if (elements is null)
        {
            return GetNamedTypeInfo(baseName);
        }

        ITypeInfo? common = null;
        foreach (var element in elements)
        {
            if (element is null)
            {
                return GetNamedTypeInfo(baseName);
            }

            var elementType = GetTypeInfoFromValue(element);
            if (elementType is null)
            {
                return GetNamedTypeInfo(baseName);
            }

            if (common is null)
            {
                common = elementType;
                continue;
            }

            if (string.Equals(common.Name, elementType.Name, StringComparison.Ordinal))
            {
                continue;
            }

            var promoted = PromoteNumeric(common, elementType);
            if (promoted is null)
            {
                return GetNamedTypeInfo(baseName);
            }

            common = promoted;
        }

        return common is null
            ? GetNamedTypeInfo(baseName)
            : new PrimitiveTypeInfo($"{baseName}<{common.Name}>");
    }

    private ITypeInfo GetDictionaryTypeInfo(DictionaryLangValue dict)
    {
        if (!string.IsNullOrWhiteSpace(dict.KeyType) && !string.IsNullOrWhiteSpace(dict.ValueType))
        {
            return new PrimitiveTypeInfo($"dict<{dict.KeyType.Trim()}, {dict.ValueType.Trim()}>");
        }

        if (dict.Value.Count == 0)
        {
            return GetNamedTypeInfo("dict");
        }

        var keyType = GetCollectionTypeInfo("dict-key", null,
            dict.Value.Select(pair => (LangValueType?)pair.Key));
        var valueType = GetCollectionTypeInfo("dict-value", null,
            dict.Value.Select(pair => (LangValueType?)pair.Value));
        if (keyType.Name.StartsWith("dict-key<", StringComparison.Ordinal) &&
            valueType.Name.StartsWith("dict-value<", StringComparison.Ordinal))
        {
            return new PrimitiveTypeInfo(
                $"dict<{keyType.Name["dict-key<".Length..^1]}, {valueType.Name["dict-value<".Length..^1]}>");
        }

        return GetNamedTypeInfo("dict");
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
    /// 按既有泛型注解模式规则匹配并推断泛型实参，供不执行脚本的静态语义分析复用。
    /// </summary>
    public bool TryMatchTypePattern(
        string pattern,
        ITypeInfo actualType,
        Dictionary<string, ITypeInfo> typeArgMapping,
        out string reason)
    {
        if (MatchTypePattern(pattern, actualType, typeArgMapping))
        {
            reason = string.Empty;
            return true;
        }

        reason = $"类型模式 '{pattern}' 与实参类型 '{actualType.Name}' 不匹配";
        return false;
    }

    /// <summary>
    /// 从一组类型模式约束推断泛型参数映射；任一模式不匹配时返回 null。
    /// </summary>
    public Dictionary<string, ITypeInfo>? InferTypeArgumentsFromPatterns(
        IReadOnlyList<(string Pattern, ITypeInfo ActualType)> constraints,
        IReadOnlyDictionary<string, ITypeInfo>? seed = null)
    {
        var mapping = seed is null
            ? new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
            : new Dictionary<string, ITypeInfo>(seed, StringComparer.Ordinal);
        foreach (var (pattern, actualType) in constraints)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }

            if (!MatchTypePattern(pattern, actualType, mapping))
            {
                return null;
            }
        }

        return mapping;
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
