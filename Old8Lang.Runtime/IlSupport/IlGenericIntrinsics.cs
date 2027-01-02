using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端的显式泛型调用校验：按类型实参替换形参注解、检查类型实参约束，
/// 并校验泛型类默认 object 特化是否满足约束。
/// </summary>
public static class IlGenericIntrinsics
{
    // 从已求值的实参推断，命名参数按声明位置匹配，校验与调用复用同一个参数包。
    public static object? InvokeInferred(
        string name, string[] genericParameters, string[] defaults, string[] constraints,
        string[] parameterNames, string?[] parameterTypes, bool[] optional, bool hasParams,
        IlCallArguments call, IRuntimeContext? manager, SourcePosition position,
        string returnAnnotation, Func<IlCallArguments, object?> target)
    {
        var declarations = genericParameters.Select((key, i) =>
            new GenericParameter(key) { DefaultType = defaults[i] }).ToArray();
        List<LangId> parameters = [];
        List<LangExpression> arguments = [];
        List<ITypeInfo?> fallback = [];
        void Add(int index, object? value)
        {
            if (index < 0 || index >= parameterNames.Length) return;
            parameters.Add(new LangId(parameterNames[index], parameterTypes[index] ?? ""));
            arguments.Add(IlValueBridge.Wrap(value));
            fallback.Add(new PrimitiveTypeInfo(IlTypeIntrinsics.DescribeType(value)));
        }

        for (var i = 0; i < call.Positional.Length; i++)
            Add(hasParams ? Math.Min(i, parameterNames.Length - 1) : i, call.Positional[i]);
        foreach (var pair in call.Named)
            Add(Array.IndexOf(parameterNames, pair.Key), pair.Value);

        var inference = new GenericTypeInference(new TypeAnnotationManager(manager ?? RuntimeContexts.CreateIsolated()));
        var mapping = inference.InferTypeArgumentsFromSyntax(declarations, parameters, arguments, manager?.ToLegacyManager(), fallback)
            ?? throw new TypeError(position, "一致的泛型实参", "无法推断", $"无法推断泛型函数 '{name}' 的类型实参");
        var types = genericParameters.Select(key => mapping[key] is GenericTypeInfo generic
            ? generic.GetFullName() : mapping[key].Name).ToArray();
        ValidateCall(name, genericParameters, types, constraints, parameterNames, parameterTypes, optional,
            hasParams, call, manager, position);
        return CompleteResult(name, returnAnnotation, target(call), genericParameters, types, position);
    }

    public static IlCallArguments ValidateCall(
        string name,
        string[] genericParameters,
        string[] typeArguments,
        string[] constraints,
        string[] parameterNames,
        string?[] parameterTypes,
        bool[] optional,
        bool hasParams,
        IlCallArguments call,
        IRuntimeContext? manager,
        SourcePosition position)
    {
        var mapping = ValidateMapping(name, genericParameters, typeArguments, constraints, manager, position);
        ValidateArguments(name, parameterNames, parameterTypes, optional, hasParams, call, mapping, position);
        return call;
    }

    public static IlCallArguments ValidateConstructor(
        string className,
        string[] genericParameters,
        string[] typeArguments,
        string[] constraints,
        string[] parameterNames,
        string?[] parameterTypes,
        bool[] optional,
        bool hasParams,
        IlCallArguments call,
        IRuntimeContext? manager,
        SourcePosition position)
    {
        var mapping = ValidateMapping(className, genericParameters, typeArguments, constraints, manager, position);
        ValidateArguments(className, parameterNames, parameterTypes, optional, hasParams, call, mapping, position);
        return call;
    }

    public static object? WithTypeArguments(
        string name,
        string[] genericParameters,
        string[] typeArguments,
        string[] constraints,
        IRuntimeContext? manager,
        SourcePosition position,
        Func<object?> action)
    {
        ValidateMapping(name, genericParameters, typeArguments, constraints, manager, position);
        return action();
    }

    public static object? WithDefaultObjectSpecialization(
        string className,
        string[] genericParameters,
        string[] constraints,
        IRuntimeContext? manager,
        SourcePosition position,
        Func<object?> action)
    {
        if (genericParameters.Length == 0 || constraints.All(string.IsNullOrWhiteSpace))
        {
            return action();
        }

        var objectType = new PrimitiveTypeInfo("object");
        var mapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
        foreach (var parameter in genericParameters) mapping[parameter] = objectType;
        foreach (var parameter in genericParameters)
        {
            var genericParameter = BuildGenericParameter(parameter, constraints, genericParameters, position);
            var validation = GenericConstraintValidator.Validate(genericParameter, objectType, mapping, manager?.ToLegacyManager());
            if (!validation.IsValid)
            {
                throw new TypeError(position,
                    $"泛型类 '{className}' 的泛型约束不接受默认 object 特化；" +
                    $"请显式写出类型实参，例如 {className}<int>（{validation.ErrorMessage}）");
            }
        }

        return action();
    }

    public static object? CompleteResult(
        string name,
        string? annotation,
        object? value,
        string[] genericParameters,
        string[] typeArguments,
        SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < Math.Min(genericParameters.Length, typeArguments.Length); index++)
        {
            mapping[genericParameters[index]] = typeArguments[index];
        }

        var resolved = Substitute(annotation.Trim(), mapping);
        if (IlTypeIntrinsics.ContainsUnresolvedGenericParameter(resolved)) return value;
        if (resolved.Equals("void", StringComparison.OrdinalIgnoreCase) ||
            resolved is "any" or "object" or "function")
        {
            return value;
        }

        if (value is Old8Lang.AST.Expression.Intermediates.VoidLangValue)
        {
            return IlDynamicIntrinsics.DefaultReturnValue(resolved);
        }

        return ValidateGenericReturn(name, annotation, value, genericParameters, typeArguments, null, position);
    }

    public static object? ValidateGenericReturn(
        string name,
        string? annotation,
        object? value,
        string[] genericParameters,
        string[] typeArguments,
        IRuntimeContext? manager,
        SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < Math.Min(genericParameters.Length, typeArguments.Length); index++)
        {
            mapping[genericParameters[index]] = typeArguments[index];
        }

        var resolved = Substitute(annotation, mapping);
        if (IlTypeIntrinsics.ContainsUnresolvedGenericParameter(resolved)) return value;
        if (IlTypeIntrinsics.Matches(value, resolved)) return value;
        throw new TypeError(position, resolved, IlTypeIntrinsics.DescribeType(value),
            $"{name} 返回值类型不匹配");
    }

    private static Dictionary<string, string> ValidateMapping(
        string name,
        string[] genericParameters,
        string[] typeArguments,
        string[] constraints,
        IRuntimeContext? manager,
        SourcePosition position)
    {
        if (genericParameters.Length != typeArguments.Length)
        {
            throw new TypeError(position,
                $"{genericParameters.Length} 个类型参数", $"{typeArguments.Length} 个类型实参",
                $"泛型 '{name}' 的类型实参数量不匹配");
        }

        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < genericParameters.Length; index++)
        {
            mapping[genericParameters[index]] = typeArguments[index];
        }

        var typeInfoMapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
        foreach (var (key, value) in mapping)
        {
            typeInfoMapping[key] = new PrimitiveTypeInfo(value);
        }

        for (var index = 0; index < genericParameters.Length; index++)
        {
            if (index >= constraints.Length || string.IsNullOrWhiteSpace(constraints[index])) continue;
            if (IlTypeIntrinsics.ContainsUnresolvedGenericParameter(typeArguments[index])) continue;
            var parameter = BuildGenericParameter(genericParameters[index], constraints[index],
                genericParameters, position);
            var actual = new PrimitiveTypeInfo(typeArguments[index]);
            var validation = GenericConstraintValidator.Validate(parameter, actual, typeInfoMapping, manager?.ToLegacyManager());
            if (!validation.IsValid)
            {
                throw new TypeError(position, validation.ErrorMessage ?? $"泛型 '{name}' 的类型实参不满足约束");
            }
        }

        return mapping;
    }

    private static GenericParameter BuildGenericParameter(
        string name,
        string[] constraints,
        string[] genericParameters,
        SourcePosition position)
    {
        var index = Array.IndexOf(genericParameters, name);
        var raw = index >= 0 && index < constraints.Length ? constraints[index] : string.Empty;
        var parsed = raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => GenericConstraint.Parse(part, genericParameters.ToHashSet(StringComparer.Ordinal), position))
            .ToList();
        return new GenericParameter(name, parsed, position, false);
    }

    private static GenericParameter BuildGenericParameter(
        string name,
        string rawConstraints,
        string[] genericParameters,
        SourcePosition position)
    {
        var parsed = rawConstraints.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => GenericConstraint.Parse(part, genericParameters.ToHashSet(StringComparer.Ordinal), position))
            .ToList();
        return new GenericParameter(name, parsed, position, false);
    }

    private static void ValidateArguments(
        string name,
        string[] parameterNames,
        string?[] parameterTypes,
        bool[] optional,
        bool hasParams,
        IlCallArguments call,
        Dictionary<string, string> mapping,
        SourcePosition position)
    {
        var bound = new object?[parameterNames.Length];
        var provided = new bool[parameterNames.Length];
        var limit = hasParams
            ? Math.Min(call.Positional.Length, Math.Max(0, parameterNames.Length - 1))
            : Math.Min(call.Positional.Length, parameterNames.Length);
        for (var index = 0; index < limit; index++)
        {
            bound[index] = call.Positional[index];
            provided[index] = true;
        }

        if (hasParams && parameterNames.Length > 0)
        {
            var restStart = parameterNames.Length - 1;
            var rest = new object?[Math.Max(0, call.Positional.Length - restStart)];
            for (var index = 0; index < rest.Length; index++)
            {
                rest[index] = call.Positional[restStart + index];
            }

            bound[restStart] = rest;
            provided[restStart] = true;
        }

        foreach (var named in call.Named)
        {
            var index = Array.IndexOf(parameterNames, named.Key);
            if (index < 0) continue;
            bound[index] = named.Value;
            provided[index] = true;
        }

        for (var index = 0; index < parameterNames.Length; index++)
        {
            if (!provided[index]) continue;
            var annotation = index < parameterTypes.Length ? parameterTypes[index] : null;
            if (string.IsNullOrWhiteSpace(annotation)) continue;
            var resolved = Substitute(annotation, mapping);
            if (IlTypeIntrinsics.ContainsUnresolvedGenericParameter(resolved)) continue;
            if (hasParams && index == parameterNames.Length - 1 && bound[index] is object?[] restValues)
            {
                var elementType = resolved.StartsWith("list<", StringComparison.OrdinalIgnoreCase)
                    ? resolved
                    : resolved;
                foreach (var item in restValues)
                {
                    if (IlTypeIntrinsics.Matches(item, elementType)) continue;
                    throw new TypeError(position, elementType, IlTypeIntrinsics.DescribeType(item),
                        $"{name} 参数 '{parameterNames[index]}' 类型不匹配");
                }

                continue;
            }

            if (IlTypeIntrinsics.Matches(bound[index], resolved)) continue;
            throw new TypeError(position, resolved, IlTypeIntrinsics.DescribeType(bound[index]),
                $"{name} 参数 '{parameterNames[index]}' 类型不匹配");
        }
    }

    private static string Substitute(string annotation, Dictionary<string, string> mapping)
    {
        if (mapping.Count == 0) return annotation;
        var builder = new System.Text.StringBuilder(annotation.Length);
        var index = 0;
        while (index < annotation.Length)
        {
            if (!char.IsLetter(annotation[index]) && annotation[index] != '_')
            {
                builder.Append(annotation[index++]);
                continue;
            }

            var start = index;
            while (index < annotation.Length && (char.IsLetterOrDigit(annotation[index]) || annotation[index] == '_'))
            {
                index++;
            }

            var token = annotation[start..index];
            builder.Append(mapping.TryGetValue(token, out var replacement) ? replacement : token);
        }

        return builder.ToString();
    }
}
