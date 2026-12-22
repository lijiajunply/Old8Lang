using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Compiler.Specialization;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 泛型类型解析器，用于将泛型参数解析为具体类型
/// </summary>
public class GenericTypeResolver(
    Dictionary<string, Type> typeMapping,
    LocalManager local,
    ILangInterpreter? interpreter = null,
    IReadOnlyDictionary<string, string>? sourceTypeNames = null,
    TypeTemplate? currentTemplate = null)
{
    /// <summary>
    /// 按特化映射替换注解里的类型参数（T -> int），保留可空、泛型与联合结构。
    /// 没有可替换的参数时原样返回。
    /// </summary>
    public string? ResolveAnnotation(string? annotation)
    {
        if (string.IsNullOrEmpty(annotation))
            return annotation;

        var languageTypes = typeMapping.ToDictionary(
            pair => pair.Key,
            pair => (ITypeInfo)new PrimitiveTypeInfo(
                sourceTypeNames is not null && sourceTypeNames.TryGetValue(pair.Key, out var sourceName)
                    ? sourceName
                    : IlTypeErrors.TypeName(pair.Value)));
        return FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(annotation, languageTypes);
    }

    /// <summary>
    /// 解析类型文本对应的源码类型名：把当前泛型上下文中的类型参数（或引用它们的组合类型）
    /// 替换为实际类型名，供嵌套泛型调用的特化键与注解保持一致。
    /// </summary>
    public string ResolveSourceTypeName(string typeName)
    {
        var trimmed = typeName.Trim();
        if (typeMapping.TryGetValue(trimmed, out var mapped))
        {
            return sourceTypeNames is not null && sourceTypeNames.TryGetValue(trimmed, out var sourceName)
                ? sourceName
                : IlTypeErrors.TypeName(mapped);
        }

        var resolved = ResolveAnnotation(trimmed);
        return string.IsNullOrWhiteSpace(resolved) ? trimmed : resolved;
    }

    /// <summary>
    /// 解析类型，如果是泛型参数则替换为具体类型
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <returns>解析后的Type</returns>
    public Type ResolveType(string typeName)
    {
        // 如果是泛型参数，从映射中获取
        if (typeMapping.TryGetValue(typeName, out var mappedType))
        {
            return mappedType;
        }

        // 常用集合类型映射（IL 模式需要具体运行时类型，而不是 object）
        // 注意：这里既支持 list，也支持 list<T> 等形式（统一映射到运行时容器类型）
        var loweredTypeName = typeName.Trim();
        var loweredBase = loweredTypeName;
        var genericStart = loweredTypeName.IndexOf('<');
        if (genericStart > 0)
        {
            loweredBase = loweredTypeName[..genericStart].Trim();
        }

        switch (loweredBase.ToLowerInvariant())
        {
            case "list":
                return typeof(List<object>);
            case "array":
                return typeof(object[]);
            case "dict":
                return typeof(Dictionary<object, object>);
        }

        // 自定义泛型类型保留实际类型参数，并复用正在生成的特化。
        TypeTemplate? genericTemplate = null;
        if (currentTemplate is not null &&
            string.Equals(currentTemplate.ClassName, loweredBase, StringComparison.Ordinal))
        {
            genericTemplate = currentTemplate;
        }
        else if (local.GenericClasses.TryGetValue(loweredBase, out var localTemplate))
        {
            genericTemplate = localTemplate;
        }

        if (genericStart > 0 && loweredTypeName.EndsWith('>') &&
            genericTemplate?.GenericParameters is not null)
        {
            var template = genericTemplate;
            var arguments = SplitGenericArguments(loweredTypeName[(genericStart + 1)..^1]);
            if (arguments.Count != template.GenericParameters.Count)
            {
                throw new ArgumentException($"泛型类型 {loweredBase} 的类型参数数量不匹配");
            }

            var mapping = new Dictionary<string, Type>();
            for (var i = 0; i < arguments.Count; i++)
            {
                mapping[template.GenericParameters[i].Name] = ResolveType(arguments[i]);
            }
            return CompilerIlSpecialization.CreateGenericClassSpecialization(template, mapping, local);
        }

        // 否则尝试从类型注解管理器获取
        var typeInfo = interpreter?.TypeAnnotationManager.GetTypeFamily().GetType(typeName);
        if (typeInfo != null)
        {
            // 这里需要将ITypeInfo转换为System.Type
            // 暂时使用基本的类型映射
            var resolved = typeName.ToLowerInvariant() switch
            {
                "int" => typeof(int),
                "string" => typeof(string),
                "double" => typeof(double),
                "bool" => typeof(bool),
                "char" => typeof(char),
                "void" => typeof(void),
                "object" => typeof(object),
                _ => null
            };
            if (resolved != null) return resolved;

            // 尝试解析常用系统接口
            if (typeName == "IComparable") return typeof(IComparable);
            if (typeName == "IDisposable") return typeof(IDisposable);
            if (typeName == "IEnumerable") return typeof(System.Collections.IEnumerable);
        }

        // 尝试从 LocalManager 获取已编译的类
        if (local.ClassVar.TryGetValue(typeName, out var classType))
        {
            return classType;
        }

        // 尝试从 LocalManager 获取泛型类模板（递归特化）
        // 注意：这里我们可能无法直接返回一个特化的Type，因为缺少泛型参数
        // 但如果只是类名引用（如 MyClass），它应该在 ClassVar 中
        // 如果 MyClass 还没有被编译（顺序问题），这可能是一个问题
        // 但编译器通常会预先扫描所有类定义

        // 基本类型映射
        return typeName.ToLowerInvariant() switch
        {
            "int" => typeof(int),
            "string" => typeof(string),
            "double" => typeof(double),
            "bool" => typeof(bool),
            "char" => typeof(char),
            "void" => typeof(void),
            _ => typeof(object)
        };
    }

    private static List<string> SplitGenericArguments(string text)
    {
        var arguments = new List<string>();
        var start = 0;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>') depth--;
            else if (text[i] == ',' && depth == 0)
            {
                arguments.Add(text[start..i].Trim());
                start = i + 1;
            }
        }
        arguments.Add(text[start..].Trim());
        return arguments;
    }

    /// <summary>
    /// 解析参数类型数组
    /// </summary>
    /// <param name="parameters">参数ID列表</param>
    /// <returns>解析后的类型数组</returns>
    public Type[] ResolveParameterTypes(List<LangId> parameters)
    {
        var types = new Type[parameters.Count];
        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            if (!string.IsNullOrEmpty(param.AssumptionType))
            {
                types[i] = ResolveType(param.AssumptionType);
            }
            else
            {
                types[i] = typeof(object);
            }
        }

        return types;
    }

    /// <summary>
    /// 解析返回类型
    /// </summary>
    /// <param name="returnTypeAnnotation">返回类型注解</param>
    /// <returns>解析后的返回类型</returns>
    public Type ResolveReturnType(string? returnTypeAnnotation)
    {
        if (string.IsNullOrEmpty(returnTypeAnnotation))
        {
            return typeof(void);
        }

        var trimmed = returnTypeAnnotation.Trim();
        if (trimmed.EndsWith('?') && !trimmed.Contains('|') && !trimmed.Contains('&'))
        {
            var baseResolved = ResolveType(trimmed[..^1].Trim());
            return baseResolved.IsValueType ? typeof(object) : baseResolved;
        }

        return ResolveType(trimmed);
    }

    /// <summary>
    /// 解析返回类型注解中的泛型参数（如将 <c>T?</c> 替换为 <c>int?</c>），供运行期可空返回校验使用。
    /// </summary>
    public string? ResolveReturnTypeAnnotation(string? returnTypeAnnotation)
    {
        if (string.IsNullOrWhiteSpace(returnTypeAnnotation))
        {
            return null;
        }

        var trimmed = returnTypeAnnotation.Trim();
        if (trimmed.EndsWith('?') && !trimmed.Contains('|') && !trimmed.Contains('&'))
        {
            var baseAnnotation = ResolveAnnotation(trimmed[..^1].Trim()) ?? trimmed[..^1].Trim();
            var baseResolved = ResolveType(baseAnnotation);
            if (baseResolved == typeof(object))
            {
                return null;
            }

            return $"{baseAnnotation}?";
        }

        return ResolveAnnotation(trimmed) ?? trimmed;
    }
}
