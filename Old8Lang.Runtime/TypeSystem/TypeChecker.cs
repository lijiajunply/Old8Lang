using System.Collections.Concurrent;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using System.Globalization;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 全局类型检查器，提供统一的类型验证和转换功能
/// 支持类型假注、多态家族和类名称注解
/// </summary>
public static partial class TypeChecker
{
    /// <summary>
    /// 类型假注管理器实例
    /// </summary>
    [ThreadStatic]
    private static TypeAnnotationManager? _annotationManager;

    /// <summary>
    /// 跟踪 const 变量的集合（线程隔离，避免并行测试互相污染）
    /// </summary>
    [field: ThreadStatic]
    private static HashSet<string> ConstVariables => field ??= [];

    /// <summary>
    /// 初始化类型检查器
    /// </summary>
    /// <param name="globalManager">全局变量管理器</param>
    public static void Initialize(VariateManager globalManager)
    {
        _annotationManager = new TypeAnnotationManager(globalManager);
        ConstVariables.Clear();
    }

    /// <summary>
    /// 获取类型假注管理器
    /// </summary>
    public static TypeAnnotationManager GetAnnotationManager()
    {
        if (_annotationManager is null)
            throw new InvalidOperationException("TypeChecker not initialized. Call Initialize() first.");
        return _annotationManager;
    }

    /// <summary>
    /// 验证函数调用时的参数类型匹配
    /// </summary>
    /// <param name="argumentExpressions">传入的参数表达式列表</param>
    /// <param name="argumentValues">计算后的参数值列表</param>
    /// <param name="parameters">函数参数定义列表</param>
    /// <param name="typeArgumentMapping">泛型类型参数映射（可选）</param>
    /// <exception cref="TypeError">当参数类型不匹配时抛出</exception>
    public static void ValidateParameterTypes(
        List<IOldLangTree> argumentExpressions,
        List<LangValueType> argumentValues,
        List<LangId> parameters,
        Dictionary<string, ITypeInfo>? typeArgumentMapping = null)
    {
        for (int i = 0; i < Math.Min(argumentValues.Count, parameters.Count); i++)
        {
            var parameter = parameters[i];
            var argumentValue = argumentValues[i];

            // 只对有类型注解的参数进行类型检查
            if (!string.IsNullOrEmpty(parameter.AssumptionType))
            {
                var originalExpectedType = parameter.AssumptionType;
                var expectedType = TypeAliasRuntime.ExpandAnnotation(originalExpectedType);

                // 如果是泛型类型参数，尝试解析为实际类型。
                // 可空泛型参数写成 T?，查映射时要用去掉问号的 T，
                // 解析回实际类型后再把 ? 补上，才能同时接受 T 和 null。
                expectedType = ResolveGenericTypeAnnotation(expectedType, typeArgumentMapping);

                var coercedArgument = CoerceNumericForAnnotation(expectedType, argumentValue);
                TypeAliasRuntime.ValidateValue(originalExpectedType, coercedArgument, argumentExpressions[i],
                    $"参数 '{parameter.IdName}'");
                var actualType = GetLangValueType(coercedArgument);

                // 使用赋值方向的兼容性检查（基础类型按 int -> double 严格提升），
                // 联合类型和交叉类型仍走多态检查。
                // 泛型实参合并后 T 可能是更宽的类型（f<T>(a:T,b:T) 传 int 与 double → T=double），
                // 此时 int 实参按数值提升规则可接受，不报类型错误。
                if (!MatchesAssignment(expectedType, actualType, coercedArgument) &&
                    !(coercedArgument is DistinctValueLangValue distinctValue &&
                      TypeAliasRuntime.MatchesDistinctIdentity(expectedType, distinctValue.TypeIdentity)) &&
                    !(typeArgumentMapping is not null && IsNumericWidening(actualType, expectedType)))
                {
                    throw new TypeError(
                        argumentExpressions[i],
                        expectedType,
                        actualType,
                        $"参数 '{parameter.IdName}' 类型不匹配"
                    );
                }

                if (argumentExpressions[i] is IOldLangTree argumentTree)
                    ValidateGenericCollectionRuntimeElements(expectedType, coercedArgument, argumentTree,
                        $"参数 '{parameter.IdName}'");

                // 形参注解是明确的类型证据（包括空集合/字面量和函数签名），写入运行时值元数据，
                // 供后续泛型调用与跨函数推断复用，避免仅依赖实参字面量当时的推断结果。
                argumentValues[i] = ApplyDeclaredTypeMetadata(
                    ResolveGenericTypeAnnotation(originalExpectedType, typeArgumentMapping),
                    coercedArgument);
            }
        }
    }

    /// <summary>
    /// 判断实际类型能否按数值提升隐式转换成目标类型（int → double / char → int、double）。
    /// </summary>
    private static bool IsNumericWidening(string sourceTypeName, string targetTypeName)
    {
        return (sourceTypeName, targetTypeName) switch
        {
            ("int", "double") => true,
            ("char", "int") => true,
            ("char", "double") => true,
            _ => false
        };
    }

    /// <summary>
    /// 把类型注解中的泛型参数解析为实际类型。
    /// </summary>
    /// <remarks>
    /// 可空泛型参数写作 <c>T?</c>：查映射时按 <c>T</c> 查，解析出实际类型后再把 <c>?</c> 补回去，
    /// 这样 <c>T?</c> 既能接受 <c>T</c> 的值也能接受 null。
    /// </remarks>
    public static string ResolveGenericTypeAnnotation(
        string typeAnnotation,
        Dictionary<string, ITypeInfo>? typeArgumentMapping)
    {
        if (typeArgumentMapping is null)
        {
            return typeAnnotation;
        }

        var prefix = "";
        var body = typeAnnotation;
        if (body.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            prefix = body[..6];
            body = body[6..].Trim();
        }

        // 统一递归替换：T、T?、list<T>、function<A, B> 等嵌套注解都按同一映射解析。
        var replaced = FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(body, typeArgumentMapping);
        return string.IsNullOrWhiteSpace(replaced) ? typeAnnotation : prefix + replaced;
    }

    /// <summary>
    /// 获取 Old8Lang 值的类型名称
    /// </summary>
    /// <param name="value">Old8Lang 值</param>
    /// <returns>类型名称</returns>
    public static string GetLangValueType(LangValueType value)
    {
        return value switch
        {
            EnumLangValue enumValue => enumValue.EnumTypeName,
            IntLangValue => "int",
            DoubleLangValue => "double",
            StringLangValue => "string",
            BoolLangValue => "bool",
            CharLangValue => "char",
            ArrayLangValue array => array.ElementType is not null ? $"array<{array.ElementType}>" : "array",
            ListLangValue list => list.ElementType is not null ? $"list<{list.ElementType}>" : "list",
            DictionaryLangValue dict => (dict.KeyType is not null && dict.ValueType is not null)
                ? $"dict<{dict.KeyType}, {dict.ValueType}>"
                : "dict",
            FuncLangValue funcValue => GetFunctionTypeString(funcValue),
            AsyncFuncLangValue => "async_func",
            GeneratorLangValue => "generator",
            AsyncGeneratorLangValue => "async_generator",
            AnyLangValue any => any.ClassId.IdName,
            NullLangValue => "null",
            TupleLangValue => "tuple",
            VoidLangValue => "void",
            TaskLangValue => "task",
            TaskClassLangValue => "task_static",
            ThreadLangValue => "thread",
            TypeTemplate => "class",
            TypeLangValue => "type",
            ErrorLangValue => "error",
            DistinctValueLangValue distinct => distinct.TypeName,
            NativeAnyLangValue nativeAny => nativeAny.GetNativeObject() switch
            {
                Old8Lang.Bytecode.Metadata.BytecodeObjectInstance vmObject => vmObject.ClassName,
                Old8Lang.Runtime.IlSupport.IlClassInstance ilObject => ilObject.ClassName,
                _ => "object"
            },
            _ => "object"
        };
    }

    /// <summary>
    /// 获取函数值的完整类型字符串
    /// 格式: function&lt;param1, param2, ..., returnType>
    /// 规则: 最后一个泛型参数是返回值类型，前面的都是参数类型
    /// </summary>
    private static string GetFunctionTypeString(FuncLangValue funcValue)
        => FunctionTypeDescription.Describe(funcValue);

    /// <summary>
    /// 检查类型是否兼容
    /// </summary>
    /// <param name="expectedType">期望类型</param>
    /// <param name="actualType">实际类型</param>
    /// <returns>是否兼容</returns>
    public static bool IsTypeCompatible(string expectedType, string actualType)
    {
        expectedType = NormalizeBracketArrayType(TypeAliasRuntime.ExpandAnnotation(expectedType));
        actualType = TypeAliasRuntime.ExpandAnnotation(actualType);
        if (TypeAliasRuntime.AreSameDistinctAlias(expectedType.Trim(), actualType.Trim()))
            return true;
        // 处理可空类型
        // 如果期望类型是可空的（如 int?），则非空类型（如 int）和 null 都可以赋值
        if (expectedType.EndsWith("?"))
        {
            var baseExpectedType = expectedType.Substring(0, expectedType.Length - 1);
            // null 可以赋值给任何可空类型
            if (actualType == "null")
            {
                return true;
            }
            // 非空类型可以赋值给对应的可空类型（如 int 可以赋值给 int?）
            if (actualType == baseExpectedType)
            {
                return true;
            }
            // 可空类型可以赋值给对应的可空类型（如 int? 可以赋值给 int?）
            if (actualType == expectedType)
            {
                return true;
            }
            // 递归检查基础类型的兼容性（如 int 可以赋值给 double?）
            if (IsTypeCompatible(baseExpectedType, actualType))
            {
                return true;
            }
        }

        // 处理 const 类型假注
        if (expectedType.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            // const 类型假注的格式：const <基础类型>
            var constInnerType = expectedType.Substring(6).Trim(); // 移除 "const " 前缀
            return IsTypeCompatible(constInnerType, actualType);
        }

        // 处理单独的 const 修饰符
        if (expectedType.Equals("const", StringComparison.OrdinalIgnoreCase))
        {
            // const 可以接受任何类型
            return true;
        }

        // 完全匹配
        if (expectedType == actualType) return true;

        // any 类型可以匹配任何类型
        if (expectedType == "any") return true;

        // object 类型可以匹配任何类型（类似于 any）
        if (expectedType == "object") return true;

        // dict / dictionary 是同一容器的两个拼写，注解与运行期名义类型互相接受。
        if (IsDictionaryTypeAnnotation(expectedType) && IsDictionaryTypeAnnotation(actualType)) return true;

        // null 可以赋值给引用类型；非可空值类型（int/double/bool/char/byte 等）与无法解析的类型名拒绝
        if (actualType == "null" && AcceptsNullAnnotation(expectedType)) return true;

        // 数值类型的兼容性（int 可以隐式转换为 double，但反之不行）
        if (expectedType == "double" && actualType == "int") return true; // int 可以隐式转换为 double

        // 泛型集合类型兼容性（解释器模式下）
        // 允许非泛型集合（如 "list"）匹配泛型集合类型注解（如 "list<int>"）
        if (IsGenericCollectionCompatible(expectedType, actualType))
        {
            return true;
        }

        // 处理函数类型兼容性
        if (IsFunctionTypeCompatible(expectedType, actualType))
        {
            return true;
        }

        // 严格类型检查：不允许字符串到数字的自动转换
        // 这是测试期望的行为

        // 检查接口实现兼容性
        // 只在明确知道这是一个类型检查的上下文中才进行接口检查
        if (_annotationManager is not null && expectedType != actualType &&
            IsInterfaceImplementation(expectedType, actualType))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 赋值/传参方向的兼容性：基础类型严格按 int -> double 提升（与 VM 局部类型守卫一致），
    /// 联合、交叉、类与接口等注解回退到多态兼容检查。
    /// </summary>
    /// <remarks>
    /// 类型族的 <c>PrimitiveTypeInfo</c> 数值规则方向与此相反，不能用于基础类型的赋值校验；
    /// 这里先用 <see cref="IsTypeCompatible"/> 覆盖基础类型与集合/函数/接口，再回退到多态检查。
    /// </remarks>
    public static bool IsAssignmentCompatible(string expectedType, string actualType)
    {
        var expected = NormalizeBracketArrayType(TypeAliasRuntime.ExpandAnnotation(expectedType)).Trim();
        if (IsTypeCompatible(expected, actualType)) return true;

        if (expected.Contains('|'))
        {
            var unionParts = TypeTextSplitter.SplitTopLevel(expected, '|');
            if (unionParts.Count > 1)
                return unionParts.Any(part => IsAssignmentCompatible(part.Trim(), actualType));
        }

        if (expected.Contains('&'))
        {
            var intersectionParts = TypeTextSplitter.SplitTopLevel(expected, '&');
            if (intersectionParts.Count > 1)
                return intersectionParts.All(part => IsAssignmentCompatible(part.Trim(), actualType));
        }

        var baseExpected = expected.EndsWith('?') ? expected[..^1].Trim() : expected;
        if (baseExpected is "int" or "double" or "string" or "bool" or "char" or "null")
        {
            return false;
        }

        return IsPolymorphicCompatible(actualType, expected);
    }

    /// <summary>
    /// 检查泛型集合类型兼容性
    /// </summary>
    /// <param name="expectedType">期望类型（如 "list&lt;int&gt;"）</param>
    /// <param name="actualType">实际类型（如 "list" 或 "list&lt;int&gt;"）</param>
    /// <returns>是否兼容</returns>
    private static bool IsGenericCollectionCompatible(string expectedType, string actualType)
    {
        // 提取基础类型名（不含泛型参数）
        var expectedBase = GetBaseTypeName(expectedType);
        var actualBase = GetBaseTypeName(actualType);

        // 如果基础类型不匹配，不兼容（集合类型名与泛型注解解析一致，大小写不敏感）
        if (!string.Equals(expectedBase, actualBase, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // 如果期望类型不是泛型（如 "list"），而实际类型是泛型（如 "list<int>"），也允许
        if (!IsGenericType(expectedType) && IsGenericType(actualType))
        {
            return true;
        }

        // 如果期望类型是泛型（如 "list<int>"），而实际类型不是泛型（如 "list"）
        // 在解释器模式下允许（因为解释器模式不强制类型检查）
        if (IsGenericType(expectedType) && !IsGenericType(actualType))
        {
            // 只检查基础类型是否匹配，已在上面检查过
            return true;
        }

        // 如果两者都是泛型，需要完全匹配（在 IsTypeCompatible 的完全匹配中处理）
        return false;
    }

    /// <summary>
    /// 获取类型的基础名称（不含泛型参数）
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <returns>基础类型名称</returns>
    private static string GetBaseTypeName(string typeName)
    {
        var genericStart = typeName.IndexOf('<');
        return genericStart > 0 ? typeName.Substring(0, genericStart) : typeName;
    }

    /// <summary>
    /// 检查是否为泛型类型
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <returns>是否为泛型类型</returns>
    private static bool IsGenericType(string typeName)
    {
        return typeName.Contains('<') && typeName.Contains('>');
    }

    /// <summary>
    /// 解析函数类型的泛型参数
    /// 例如: "function&lt;int, string, bool>" -> ["int", "string", "bool"]
    /// </summary>
    private static List<string>? ParseFunctionTypeParams(string functionType)
    {
        var genericStart = functionType.IndexOf('<');
        if (genericStart < 0)
        {
            return null;
        }

        var genericEnd = FindMatchingBracket(functionType, genericStart);
        if (genericEnd < 0)
        {
            return null;
        }

        var paramsPart = functionType.Substring(genericStart + 1, genericEnd - genericStart - 1);
        return SplitTopLevel(paramsPart, ',');
    }

    /// <summary>
    /// 查找匹配的右尖括号
    /// </summary>
    private static int FindMatchingBracket(string text, int startIndex)
    {
        int depth = 0;
        for (int i = startIndex; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (TypeTextSplitter.IsCloseAngle(text, i)) depth--;
            if (depth == 0) return i;
        }
        return -1;
    }

    /// <summary>
    /// 按顶层分隔符分割（不分割泛型括号内的内容）
    /// </summary>
    private static List<string> SplitTopLevel(string text, char separator) =>
        TypeTextSplitter.SplitTopLevel(text, separator);

    /// <summary>
    /// 检查一个类是否实现了指定的接口
    /// </summary>
    /// <param name="interfaceName">接口名称</param>
    /// <param name="className">类名称</param>
    /// <returns>是否实现该接口</returns>
    private static bool IsInterfaceImplementation(string interfaceName, string className)
    {
        if (_annotationManager is null)
            return false;

        try
        {
            // 确保接口确实是一个接口，类确实是一个类
            if (_annotationManager.GetGlobalManager().GetAny(new LangId(interfaceName)) is not TypeTemplate interfaceType || !interfaceType.IsInterface || _annotationManager.GetGlobalManager().GetAny(new LangId(className)) is not TypeTemplate classType || classType.IsInterface)
                return false;

            // 检查类是否直接实现了该接口
            if (classType.ImplementsNames.Contains(interfaceName))
                return true;

            // 递归检查父类是否实现了该接口
            if (!string.IsNullOrEmpty(classType.ParentClassName))
            {
                if (IsInterfaceImplementation(interfaceName, classType.ParentClassName))
                    return true;
            }

            // 递归检查接口继承（如果接口继承其他接口）
            foreach (var parentInterfaceName in interfaceType.ImplementsNames)
            {
                if (IsInterfaceImplementation(parentInterfaceName, className))
                    return true;
            }

            return false;
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 如果发生任何异常，则不认为实现了接口
            return false;
        }
    }

    /// <summary>
    /// 校验类型注解是否指名字典（<c>dict</c> / <c>dictionary</c>）。
    /// </summary>
    /// <remarks>
    /// 与 IL 侧空字面量补全（Roslyn 转译器的空花括号分支）
    /// 接受的注解集合保持一致，避免只在一端放宽。
    /// </remarks>
    public static bool IsDictionaryTypeAnnotation(string? typeAnnotation)
    {
        if (string.IsNullOrWhiteSpace(typeAnnotation)) return false;

        var trimmed = typeAnnotation.Trim();
        if (trimmed.EndsWith('?')) trimmed = trimmed[..^1].Trim();

        return trimmed.Equals("dict", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("dictionary", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 空集合字面量 <c>{}</c> 在注解为 dict 时按空字典解释。
    /// </summary>
    /// <remarks>
    /// <c>{}</c> 在语法层是空列表字面量（非空花括号才是字典字面量），
    /// 只有「注解要求字典 + 字面量本身为空」这一种组合是无歧义的，此时按注解补全类型，
    /// 使 <c>d:dict &lt;- {}</c> 与 IL 的静态类型判定一致。
    /// 非空字面量和来自变量的空列表都不做转换，避免放宽既有类型规则。
    /// </remarks>
    public static LangValueType CoerceEmptyCollectionLiteral(string? expectedType,
        LangExpression? valueExpression, LangValueType actualValue)
    {
        if (!IsDictionaryTypeAnnotation(expectedType)) return actualValue;
        if (valueExpression is not ListLiteralExpression { Elements.Count: 0 }) return actualValue;

        return new DictionaryLangValue(position: actualValue.Position);
    }

    /// <summary>
    /// 验证变量赋值的类型兼容性
    /// </summary>
    /// <param name="expectedType">期望的类型注解（可以为空）</param>
    /// <param name="actualValue">实际的值</param>
    /// <param name="node">AST节点，用于错误报告</param>
    /// <param name="variableName">变量名</param>
    /// <param name="isInitialAssignment">是否为首次赋值（声明时赋值）</param>
    /// <exception cref="TypeError">当类型不匹配时抛出</exception>
    public static LangValueType ValidateVariableAssignment(
        string? expectedType,
        LangValueType actualValue,
        IOldLangTree node,
        string variableName,
        bool isInitialAssignment = false)
    {
        if (string.IsNullOrEmpty(expectedType)) return actualValue; // 没有类型注解，跳过检查

        TypeAliasRuntime.ValidateValue(expectedType, actualValue, node, $"变量 '{variableName}'");
        var originalExpectedType = expectedType;
        expectedType = TypeAliasRuntime.ExpandAnnotation(expectedType);
        var actualType = GetLangValueType(actualValue);
        var isConstDeclaration = expectedType.StartsWith("const ", StringComparison.OrdinalIgnoreCase) ||
                                 expectedType.Equals("const", StringComparison.OrdinalIgnoreCase);

        // 检查 const 变量规则
        if (isConstDeclaration)
        {
            if (!isInitialAssignment)
            {
                throw new TypeError(
                    node,
                    expectedType,
                    actualType,
                    $"const 变量 '{variableName}' 只能初始化赋值，不能修改"
                );
            }

            // 首次声明 const 变量，将其加入 const 集合
            ConstVariables.Add(variableName);
        }
        else
        {
            // 非 const 声明，检查是否在修改 const 变量
            if (!isInitialAssignment && ConstVariables.Contains(variableName))
            {
                throw new TypeError(
                    node,
                    expectedType,
                    actualType,
                    $"不能修改 const 变量 '{variableName}'"
                );
            }
        }

        // 对于 const 变量，跳过进一步的类型兼容性检查
        if (isConstDeclaration)
        {
            return actualValue;
        }

        actualValue = CoerceNumericForAnnotation(expectedType, actualValue);
        actualType = GetLangValueType(actualValue);
        if (!MatchesAssignment(expectedType, actualType, actualValue))
        {
            throw new TypeError(
                node,
                expectedType,
                actualType,
                $"变量 '{variableName}' 赋值类型不匹配"
            );
        }

        // 对显式泛型集合注解（list<T> / array<T> / dict<K, V>）递归校验实际元素类型，
        // 使解释器与 IL / VM 的集合元素类型约束保持一致。
        ValidateGenericCollectionRuntimeElements(expectedType, actualValue, node, variableName);
        return ApplyDeclaredTypeMetadata(originalExpectedType, actualValue);
    }

    /// <summary>
    /// 按声明注解做赋值方向校验并返回转换后的值：int 隐式提升为 double 并写入运行时表示。
    /// </summary>
    public static LangValueType ValidateAssignmentValue(
        string? expectedType,
        LangValueType actualValue,
        SourcePosition position,
        string contextName,
        string mismatchMessage)
    {
        if (string.IsNullOrWhiteSpace(expectedType)) return actualValue;
        var expanded = TypeAliasRuntime.ExpandAnnotation(expectedType);
        var coerced = CoerceNumericForAnnotation(expanded, actualValue);
        TypeAliasRuntime.ValidateValueAt(expectedType, coerced, position, contextName);
        var actualType = GetLangValueType(coerced);
        var distinctMatches = coerced is DistinctValueLangValue distinct &&
                              (TypeAliasRuntime.MatchesDistinctIdentity(expectedType, distinct.TypeIdentity) ||
                               TypeAliasRuntime.MatchesDistinctIdentity(expanded, distinct.TypeIdentity));
        if (!MatchesAssignment(expanded, actualType, coerced) && !distinctMatches)
            throw new TypeError(position, expanded, actualType, mismatchMessage);
        ValidateGenericCollectionRuntimeElements(expanded, coerced, position, contextName);
        return ApplyDeclaredTypeMetadata(expectedType.Trim(), coerced);
    }

    /// <summary>
    /// 按注解将整数规范化为 double（包括可空 double 与泛型集合的 double 元素）。
    /// </summary>
    private static void ValidateGenericCollectionRuntimeElements(
        string expectedType,
        LangValueType actualValue,
        SourcePosition position,
        string contextName) =>
        ValidateGenericCollectionRuntimeElementsCore(expectedType, actualValue, position, contextName);

    /// <summary>
    /// 把显式绑定注解中的类型证据写入运行时值：集合保留元素类型，函数值保留完整签名，
    /// 嵌套结构递归应用；函数值返回带签名的新闭包副本，避免共享闭包被跨调用污染。
    /// </summary>
    public static LangValueType ApplyDeclaredTypeMetadata(string? expectedType, LangValueType actualValue)
    {
        if (string.IsNullOrWhiteSpace(expectedType)) return actualValue;
        var trimmed = expectedType.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[6..].Trim();
        }
        trimmed = TypeAliasRuntime.ExpandSignature(trimmed).Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[6..].Trim();
        }
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
        {
            if (actualValue is NullLangValue) return actualValue;
            trimmed = trimmed[..^1].Trim();
        }
        if (actualValue is NullLangValue) return actualValue;

        if (actualValue is FuncLangValue funcValue &&
            FunctionTypeCompatibility.TryParseShape(trimmed, out _))
        {
            return funcValue.Method is null
                ? funcValue.WithDeclaredFunctionType(trimmed)
                : actualValue;
        }

        var unionParts = TypeTextSplitter.SplitTopLevel(trimmed, '|');
        if (unionParts.Count > 1)
        {
            foreach (var rawPart in unionParts)
            {
                var part = rawPart.Trim();
                if (!AnnotationCanAcceptValue(part, actualValue)) continue;
                try
                {
                    ValidateGenericCollectionRuntimeElementsCore(part, actualValue, default, "value");
                    return ApplyDeclaredTypeMetadata(part, actualValue);
                }
                catch (TypeError)
                {
                    // 该联合分支不匹配，继续尝试下一个分支。
                }
            }

            return actualValue;
        }

        if (!TryGetSingleGeneric(trimmed, out var baseName, out var innerSpec))
            return actualValue;

        switch (actualValue)
        {
            case ListLangValue listVal when baseName == "list":
                listVal.ElementType = innerSpec;
                for (var i = 0; i < listVal.Values.Count; i++)
                {
                    listVal.Values[i] = ApplyDeclaredTypeMetadata(innerSpec, listVal.Values[i]);
                }
                break;
            case ArrayLangValue arrayVal when baseName == "array":
                arrayVal.ElementType = innerSpec;
                for (var i = 0; i < arrayVal.RunResult.Length; i++)
                {
                    arrayVal.RunResult[i] = ApplyDeclaredTypeMetadata(innerSpec, arrayVal.RunResult[i]);
                }
                break;
            case DictionaryLangValue dictVal when baseName is "dict" or "dictionary":
            {
                var typeArgs = SplitTopLevelGenericArgs(innerSpec);
                if (typeArgs.Count != 2) break;
                dictVal.KeyType = typeArgs[0];
                dictVal.ValueType = typeArgs[1];
                for (var i = 0; i < dictVal.Value.Count; i++)
                {
                    var (key, value) = dictVal.Value[i];
                    dictVal.Value[i] = (
                        ApplyDeclaredTypeMetadata(typeArgs[0], key),
                        ApplyDeclaredTypeMetadata(typeArgs[1], value));
                }
                break;
            }
        }

        return actualValue;
    }

    /// <summary>
    /// 从完整的函数类型签名中提取调用返回类型（可选校验实参个数）。
    /// </summary>
    public static bool TryGetFunctionReturnType(
        string? functionType,
        int? argumentCount,
        out string returnType)
    {
        returnType = string.Empty;
        if (!FunctionTypeDescription.TryParseInvocationSignature(
                functionType,
                out var parameters,
                out var parsedReturn))
        {
            return false;
        }

        if (argumentCount.HasValue && parameters.Count != argumentCount.Value)
        {
            return false;
        }

        returnType = parsedReturn;
        return true;
    }

    private static void ValidateGenericCollectionRuntimeElements(
        string expectedType,
        LangValueType actualValue,
        IOldLangTree node,
        string variableName) =>
        ValidateGenericCollectionRuntimeElementsCore(expectedType, actualValue, node.Position, variableName);

    private static void ValidateGenericCollectionRuntimeElementsCore(
        string expectedType,
        LangValueType actualValue,
        SourcePosition position,
        string variableName)
    {
        var trimmed = expectedType.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        trimmed = TypeAliasRuntime.ExpandSignature(trimmed).Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();

        var unionParts = TypeTextSplitter.SplitTopLevel(trimmed, '|');
        if (unionParts.Count > 1)
        {
            TypeError? firstError = null;
            var triedAny = false;
            foreach (var rawPart in unionParts)
            {
                var part = rawPart.Trim();
                if (!AnnotationCanAcceptValue(part, actualValue)) continue;
                triedAny = true;
                try
                {
                    ValidateGenericCollectionRuntimeElementsCore(part, actualValue, position, variableName);
                    return;
                }
                catch (TypeError error)
                {
                    firstError ??= error;
                }
            }

            if (triedAny && firstError is not null) throw firstError;
            return;
        }

        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
        {
            if (actualValue is NullLangValue) return;
            trimmed = trimmed[..^1].Trim();
        }

        if (TypeTextSplitter.SplitTopLevel(trimmed, '&').Count > 1) return;

        if (!TryGetSingleGeneric(trimmed, out var baseName, out var innerSpec)) return;

        if (baseName == "list" && actualValue is ListLangValue listVal)
        {
            for (int i = 0; i < listVal.Values.Count; i++)
            {
                var elem = listVal.Values[i];
                var elemType = GetLangValueType(elem);
                if (!IsPolymorphicCompatible(elemType, innerSpec))
                {
                    throw new TypeError(
                        position,
                        innerSpec,
                        elemType,
                        $"变量 '{variableName}' 列表元素类型不匹配: 第 {i} 个元素期望 {innerSpec}，实际 {elemType}");
                }
                ValidateGenericCollectionRuntimeElementsCore(innerSpec, elem, position, $"{variableName}[{i}]");
            }
        }
        else if (baseName == "array" && actualValue is ArrayLangValue arrayVal)
        {
            for (int i = 0; i < arrayVal.RunResult.Length; i++)
            {
                var elem = arrayVal.RunResult[i];
                var elemType = GetLangValueType(elem);
                if (!IsPolymorphicCompatible(elemType, innerSpec))
                {
                    throw new TypeError(
                        position,
                        innerSpec,
                        elemType,
                        $"变量 '{variableName}' 数组元素类型不匹配: 第 {i} 个元素期望 {innerSpec}，实际 {elemType}");
                }
                ValidateGenericCollectionRuntimeElementsCore(innerSpec, elem, position, $"{variableName}[{i}]");
            }
        }
        else if (baseName == "tuple" && actualValue is TupleLangValue tupleVal)
        {
            var typeArgs = SplitTopLevelGenericArgs(innerSpec);
            if (typeArgs.Count != tupleVal.ItemValues.Count)
            {
                throw new TypeError(position, trimmed, "tuple",
                    $"变量 '{variableName}' 元组元素数量不匹配：期望 {typeArgs.Count}，实际 {tupleVal.ItemValues.Count}");
            }

            for (var i = 0; i < tupleVal.ItemValues.Count; i++)
            {
                var elem = tupleVal.ItemValues[i];
                var elemType = GetLangValueType(elem);
                var expectedElement = typeArgs[i];
                if (!IsAssignmentCompatible(expectedElement, elemType))
                {
                    throw new TypeError(position, expectedElement, elemType,
                        $"变量 '{variableName}' 元组元素类型不匹配: 第 {i} 个元素期望 {expectedElement}，实际 {elemType}");
                }
                ValidateGenericCollectionRuntimeElementsCore(expectedElement, elem, position, $"{variableName}[{i}]");
            }
        }
        else if (baseName is "dict" or "dictionary" && actualValue is DictionaryLangValue dictVal)
        {
            var typeArgs = SplitTopLevelGenericArgs(innerSpec);
            if (typeArgs.Count != 2) return;
            var keyExpected = typeArgs[0];
            var valExpected = typeArgs[1];

            for (int i = 0; i < dictVal.Value.Count; i++)
            {
                var (k, v) = dictVal.Value[i];
                var kType = GetLangValueType(k);
                if (!IsPolymorphicCompatible(kType, keyExpected))
                {
                    throw new TypeError(
                        position,
                        keyExpected,
                        kType,
                        $"变量 '{variableName}' 字典键类型不匹配: 第 {i} 个键期望 {keyExpected}，实际 {kType}");
                }
                ValidateGenericCollectionRuntimeElementsCore(keyExpected, k, position, $"{variableName}.key[{i}]");

                var vType = GetLangValueType(v);
                if (!IsPolymorphicCompatible(vType, valExpected))
                {
                    throw new TypeError(
                        position,
                        valExpected,
                        vType,
                        $"变量 '{variableName}' 字典值类型不匹配: 第 {i} 个值期望 {valExpected}，实际 {vType}");
                }
                ValidateGenericCollectionRuntimeElementsCore(valExpected, v, position, $"{variableName}.value[{i}]");
            }
        }
    }

    private static List<string> SplitTopLevelGenericArgs(string spec)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < spec.Length; i++)
        {
            char c = spec[i];
            if (c == '<') depth++;
            else if (TypeTextSplitter.IsCloseAngle(spec, i)) depth--;
            else if (c == ',' && depth == 0)
            {
                result.Add(spec[start..i].Trim());
                start = i + 1;
            }
        }
        if (start < spec.Length)
        {
            result.Add(spec[start..].Trim());
        }
        return result;
    }

    /// <summary>
    /// 检查变量是否为 const
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <returns>是否为 const 变量</returns>
    public static bool IsConstVariable(string variableName)
    {
        return ConstVariables.Contains(variableName);
    }

    /// <summary>
    /// 清除 const 变量记录（用于新作用域等）
    /// </summary>
    public static void ClearConstVariables()
    {
        ConstVariables.Clear();
    }

    /// <summary>
    /// 验证返回值的类型兼容性，并在需要时进行类型转换
    /// </summary>
    /// <param name="expectedReturnType">期望的返回类型（可以为空）</param>
    /// <param name="actualReturnValue">实际的返回值（可能被转换）</param>
    /// <param name="returnStatement">return 语句节点，用于错误报告</param>
    /// <param name="functionName">函数名</param>
    /// <param name="typeArgumentMapping">泛型类型参数映射（可选）</param>
    /// <returns>转换后的返回值（如果需要转换）或原始值</returns>
    /// <exception cref="TypeError">当类型不匹配且无法转换时抛出</exception>
    public static LangValueType ValidateAndConvertReturnType(
        string? expectedReturnType,
        LangValueType actualReturnValue,
        IOldLangTree returnStatement,
        string functionName,
        Dictionary<string, ITypeInfo>? typeArgumentMapping = null)
    {
        if (string.IsNullOrEmpty(expectedReturnType)) return actualReturnValue;
        var resolvedType = ResolveGenericTypeAnnotation(expectedReturnType, typeArgumentMapping);
        return ValidateAssignmentValue(resolvedType, actualReturnValue, returnStatement.Position,
            $"函数 '{functionName}' 返回值", $"函数 '{functionName}' 返回值类型不匹配");
    }

    /// <summary>
    /// 验证返回值的类型兼容性（保持向后兼容的旧方法）
    /// </summary>
    /// <param name="expectedReturnType">期望的返回类型（可以为空）</param>
    /// <param name="actualReturnValue">实际的返回值</param>
    /// <param name="returnStatement">return 语句节点，用于错误报告</param>
    /// <param name="functionName">函数名</param>
    /// <exception cref="TypeError">当类型不匹配时抛出</exception>
    public static void ValidateReturnType(
        string? expectedReturnType,
        LangValueType actualReturnValue,
        IOldLangTree returnStatement,
        string functionName)
    {
        // 调用新方法但忽略返回值（仅用于类型检查）
        ValidateAndConvertReturnType(expectedReturnType, actualReturnValue, returnStatement, functionName);
    }

    /// <summary>
    /// 尝试将值转换为目标类型
    /// </summary>
    /// <param name="value">要转换的值</param>
    /// <param name="targetType">目标类型</param>
    /// <returns>转换后的值，如果无法转换则返回 null</returns>
    private static LangValueType? TryConvertType(LangValueType value, string targetType)
    {
        try
        {
            // 转换为 string 类型
            if (targetType.Equals("string", StringComparison.OrdinalIgnoreCase))
            {
                return StringLangValue.Create(value.ToString());
            }

            // 转换为 int 类型
            if (targetType.Equals("int", StringComparison.OrdinalIgnoreCase))
            {
                if (value is StringLangValue strValue && int.TryParse(strValue.Value, out var intVal))
                {
                    return IntLangValue.Create(intVal);
                }

                if (value is DoubleLangValue dblValue)
                {
                    return IntLangValue.Create((int)dblValue.Value);
                }
            }

            // 转换为 double 类型
            if (targetType.Equals("double", StringComparison.OrdinalIgnoreCase))
            {
                if (value is IntLangValue intValue)
                {
                    return DoubleLangValue.Create(intValue.Value);
                }

                if (value is StringLangValue strValue && double.TryParse(strValue.Value,CultureInfo.InvariantCulture,  out var dblVal))
                {
                    return DoubleLangValue.Create(dblVal);
                }
            }

            // 转换为 bool 类型
            if (targetType.Equals("bool", StringComparison.OrdinalIgnoreCase))
            {
                if (value is StringLangValue strValue && bool.TryParse(strValue.Value, out var boolVal))
                {
                    return BoolLangValue.Create(boolVal);
                }

                if (value is IntLangValue intValue)
                {
                    return BoolLangValue.Create(intValue.Value != 0);
                }
            }

            return null; // 无法转换
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return null; // 转换失败
        }
    }

    /// <summary>
    /// 注册类类型到类型假注系统
    /// </summary>
    /// <param name="className">类名称</param>
    /// <param name="baseClassName">基类名称（可选）</param>
    /// <param name="interfaceNames">实现的接口列表（可选）</param>
    public static void RegisterClassType(string className, string? baseClassName = null,
        List<string>? interfaceNames = null)
    {
        if (_annotationManager is null)
            throw new InvalidOperationException("TypeChecker not initialized. Call Initialize() first.");

        _annotationManager.RegisterClassType(className, baseClassName, interfaceNames);
    }

    /// <summary>
    /// 注册接口类型到类型假注系统
    /// </summary>
    /// <param name="interfaceName">接口名称</param>
    /// <param name="parentInterfaceNames">父接口列表（可选）</param>
    public static void RegisterInterfaceType(string interfaceName, List<string>? parentInterfaceNames = null)
    {
        if (_annotationManager is null)
            throw new InvalidOperationException("TypeChecker not initialized. Call Initialize() first.");

        _annotationManager.RegisterInterfaceType(interfaceName, parentInterfaceNames);
    }

    /// <summary>
    /// 注册枚举类型到类型假注系统
    /// </summary>
    /// <param name="enumName">枚举名称</param>
    /// <param name="members">枚举成员名称列表</param>
    public static void RegisterEnumType(string enumName, List<string> members)
    {
        if (_annotationManager is null)
            throw new InvalidOperationException("TypeChecker not initialized. Call Initialize() first.");

        _annotationManager.RegisterEnumType(enumName, members);
    }

    /// <summary>
    /// 注解的基础类型是否为不可空值类型：这类声明与后续写入都不接受 null。
    /// </summary>
    /// <remarks>
    /// 可空注解（T?）与引用类型返回 false；联合/交叉类型要求所有分支都是不可空值类型；
    /// const 前缀只取基础类型部分判断。
    /// </remarks>
    public static bool IsNonNullableValueTypeAnnotation(string? annotation)
    {
        var trimmed = annotation?.Trim() ?? "";
        if (trimmed.Length == 0) return false;
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        else if (trimmed.Equals("const", StringComparison.OrdinalIgnoreCase))
            return false;
        if (trimmed.EndsWith('?')) return false;

        var unionParts = SplitTopLevel(trimmed, '|');
        if (unionParts.Count > 1)
        {
            return unionParts.All(IsNonNullableValueTypeAnnotation);
        }

        var intersectionParts = SplitTopLevel(trimmed, '&');
        if (intersectionParts.Count > 1)
        {
            return intersectionParts.All(IsNonNullableValueTypeAnnotation);
        }

        return trimmed.ToLowerInvariant() is "int" or "double" or "bool" or "char"
            or "byte" or "sbyte" or "short" or "ushort" or "uint" or "long" or "ulong"
            or "float" or "decimal";
    }

    /// <summary>
    /// 注解是否接受 null（G1 契约）：可空注解、可识别引用类型与含可空分支的联合类型接受；
    /// 非可空值类型与无法解析的未知类型名不接受（保留类型解析错误）。
    /// </summary>
    /// <param name="annotation">类型注解</param>
    /// <param name="isKnownCustomType">解析用户自定义类型名的回调；为空时通过注解管理器全局作用域解析</param>
    public static bool AcceptsNullAnnotation(string? annotation, Func<string, bool>? isKnownCustomType = null)
    {
        var trimmed = annotation?.Trim() ?? "";
        if (trimmed.Length == 0) return true;
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        else if (trimmed.Equals("const", StringComparison.OrdinalIgnoreCase))
            return true;
        if (trimmed.EndsWith('?')) return true;

        // 联合类型任一分支接受 null 即可；交叉类型要求所有分支都接受。
        // 简单类型名不含组合符时跳过拆分，避免热路径为每个 null 赋值分配临时列表。
        if (trimmed.IndexOf('|') >= 0)
        {
            var unionParts = SplitTopLevel(trimmed, '|');
            if (unionParts.Count > 1)
            {
                return unionParts.Any(part => AcceptsNullAnnotation(part, isKnownCustomType));
            }
        }

        if (trimmed.IndexOf('&') >= 0)
        {
            var intersectionParts = SplitTopLevel(trimmed, '&');
            if (intersectionParts.Count > 1)
            {
                return intersectionParts.All(part => AcceptsNullAnnotation(part, isKnownCustomType));
            }
        }

        if (IsNonNullableValueTypeAnnotation(trimmed)) return false;

        var baseName = GetBaseTypeName(trimmed).Trim();
        if (IsKnownReferenceTypeName(baseName)) return true;

        if (isKnownCustomType is not null)
        {
            return isKnownCustomType(trimmed) || isKnownCustomType(baseName);
        }

        return IsKnownCustomTypeAnnotation(trimmed);
    }

    /// <summary>
    /// 注解是否可解析为已声明类型：内置标量/容器/函数类型、可空后缀、联合/交叉分支、
    /// 数组后缀与泛型实参都按结构递归判定；自定义类型名交由回调与全局作用域解析。
    /// </summary>
    /// <remarks>
    /// 用于声明赋值点的注解校验：无法解析的类型名不能被静默当成 <c>object</c> 放行
    /// （解释器与虚拟机都会在声明处报类型不匹配）。注解管理器缺失时保持宽松，
    /// 与 <see cref="IsKnownCustomTypeAnnotation"/> 的既有回退一致。
    /// </remarks>
    public static bool IsResolvableAnnotation(string? annotation, Func<string, bool>? isKnownCustomType = null)
    {
        var trimmed = annotation?.Trim() ?? "";
        if (trimmed.Length == 0) return true;
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        else if (trimmed.Equals("const", StringComparison.OrdinalIgnoreCase))
            return true;
        if (trimmed.EndsWith('?')) trimmed = trimmed[..^1].Trim();
        if (trimmed.Length == 0) return false;

        // 联合/交叉类型：所有分支都必须可解析。
        var unionParts = SplitTopLevel(trimmed, '|');
        if (unionParts.Count > 1)
        {
            return unionParts.All(part => IsResolvableAnnotation(part, isKnownCustomType));
        }

        var intersectionParts = SplitTopLevel(trimmed, '&');
        if (intersectionParts.Count > 1)
        {
            return intersectionParts.All(part => IsResolvableAnnotation(part, isKnownCustomType));
        }

        // 函数类型：`(int) -> int` 与 `function<...>` 都按结构接受（签名差异由调用点校验）。
        if (trimmed.Contains("->", StringComparison.Ordinal)) return true;

        // 数组后缀 `T[]`。
        if (trimmed.EndsWith("[]", StringComparison.Ordinal))
        {
            return IsResolvableAnnotation(trimmed[..^2], isKnownCustomType);
        }

        // 泛型：容器名已知即可（实参单独由集合校验器判定），否则按自定义泛型类解析。
        if (trimmed.Contains('<') && trimmed.EndsWith('>'))
        {
            var genericBase = GetBaseTypeName(trimmed).Trim();
            return IsKnownReferenceTypeName(genericBase) ||
                   IsResolvableCustomTypeName(genericBase, isKnownCustomType);
        }

        if (IsBuiltinAnnotationName(trimmed)) return true;

        return IsResolvableCustomTypeName(trimmed, isKnownCustomType) ||
               IsResolvableCustomTypeName(GetBaseTypeName(trimmed).Trim(), isKnownCustomType);
    }

    private static bool IsBuiltinAnnotationName(string typeName)
    {
        return typeName.ToLowerInvariant() is "int" or "double" or "bool" or "char" or "void"
            or "null" or "byte" or "sbyte" or "short" or "ushort" or "uint" or "long" or "ulong"
            or "float" or "decimal" or "task" or "generator" or "async_generator" or "thread"
            or "type" or "error" or "class" || IsKnownReferenceTypeName(typeName);
    }

    private static bool IsResolvableCustomTypeName(string typeName, Func<string, bool>? isKnownCustomType)
    {
        if (string.IsNullOrEmpty(typeName)) return false;
        return (isKnownCustomType?.Invoke(typeName) ?? false) || IsKnownCustomTypeAnnotation(typeName);
    }

    private static bool IsKnownReferenceTypeName(string baseName)
    {
        return baseName.ToLowerInvariant() is "string" or "object" or "any" or "void" or "null"
            or "list" or "array" or "dict" or "dictionary" or "tuple"
            or "function" or "async_func" or "cancellationtoken" or "cancellationtokensource";
    }

    /// <summary>
    /// 通过注解管理器解析用户类/接口/枚举等自定义类型名。管理器缺失（异步执行线程等）
    /// 时无法解析，保持原有宽松行为。
    /// </summary>
    private static bool IsKnownCustomTypeAnnotation(string typeName)
    {
        if (_annotationManager is null)
        {
            return true;
        }

        try
        {
            var manager = _annotationManager.GetGlobalManager();
            var value = manager.GetValue(new LangId(typeName));
            if (value is TypeTemplate or EnumTemplate or NativeAnyLangValue or NativeStaticAny)
            {
                return true;
            }

            if (manager.GetAny(new LangId(typeName)) is TypeTemplate or EnumTemplate)
            {
                return true;
            }
        }
        catch (Exception caughtException) when (caughtException is Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
            // 作用域查找失败不改变结论：继续按静态类型注册表判定。
        }

        // 解释器把类模板登记在静态注册表而不是某个作用域值里，
        // 返回声明与赋值点的 null 兼容判定需要借助它识别用户类。
        if (TypeTemplate.FindType(typeName) is not null) return true;

        var baseName = GetBaseTypeName(typeName).Trim();
        return baseName.Length > 0 && baseName != typeName && TypeTemplate.FindType(baseName) is not null;
    }

    /// <summary>
    /// 检查类型是否兼容（支持多态）
    /// </summary>
    /// <param name="sourceTypeName">源类型名称</param>
    /// <param name="targetTypeName">目标类型名称</param>
    /// <returns>是否兼容</returns>
    public static bool IsPolymorphicCompatible(string sourceTypeName, string targetTypeName)
    {
        if (IsFunctionTypeCompatible(targetTypeName, sourceTypeName))
        {
            return true;
        }

        // 如果目标类型涉及 const，使用基本兼容性检查
        if (targetTypeName.StartsWith("const ", StringComparison.OrdinalIgnoreCase) ||
            targetTypeName.Equals("const", StringComparison.OrdinalIgnoreCase))
        {
            return IsTypeCompatible(targetTypeName, sourceTypeName);
        }

        // 注解管理器缺失时（如异步体在独立线程执行：_annotationManager 是 ThreadStatic）
        // 回退到基础兼容检查，注意 IsTypeCompatible 的参数顺序是 (expected, actual)。
        return _annotationManager?.IsTypeCompatible(sourceTypeName, targetTypeName) ??
               IsTypeCompatible(targetTypeName, sourceTypeName);
    }

    /// <summary>
    /// 获取类型的所有成员
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>成员字典</returns>
    public static ConcurrentDictionary<string, LangValueType> GetTypeMembers(string typeName, VariateManager manager)
    {
        if (_annotationManager is null)
            return new ConcurrentDictionary<string, LangValueType>();

        return _annotationManager.GetTypeMembers(typeName, manager);
    }
}
