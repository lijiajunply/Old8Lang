using System.Collections;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译扩展方法的会话级注册与回退分派（按 IRuntimeContext 隔离）。</summary>
public static class IlExtensionBridge
{
    private sealed record Registration(
        IlCallable Callable,
        string TargetTypeName,
        string[] TargetGenericNames,
        string[] TargetConstraints,
        string[] ParameterNames,
        string?[] ParameterTypes,
        bool[] Optional,
        bool HasParams,
        string? ReturnAnnotation);

    private static readonly ConditionalWeakTable<IRuntimeContext, Dictionary<(string Type, string Method), Registration>>
        Registrations = new();

    public static void Register(
        IRuntimeContext manager,
        string targetTypeName,
        string methodName,
        IlCallable callable,
        string[]? targetGenericNames = null,
        string[]? targetConstraints = null,
        string[]? parameterNames = null,
        string?[]? parameterTypes = null,
        bool[]? optional = null,
        bool hasParams = false,
        string? returnAnnotation = null)
    {
        var table = Registrations.GetValue(manager,
            static _ => new Dictionary<(string Type, string Method), Registration>());
        var normalized = NormalizeTypeName(targetTypeName);
        var registration = new Registration(
            callable,
            targetTypeName,
            targetGenericNames ?? [],
            targetConstraints ?? [],
            parameterNames ?? [],
            parameterTypes ?? [],
            optional ?? [],
            hasParams,
            returnAnnotation);
        lock (table)
        {
            table[(normalized, methodName)] = registration;
            table[(targetTypeName, methodName)] = registration;
        }
    }

    public static bool TryInvoke(IRuntimeContext? manager, object? receiver, string methodName,
        object?[] arguments, SourcePosition position, out object? result)
    {
        result = null;
        if (manager is null || receiver is null) return false;
        if (!Registrations.TryGetValue(manager, out var table)) return false;
        var typeName = ResolveReceiverTypeName(receiver);
        Registration? registration;
        lock (table)
        {
            if (!table.TryGetValue((typeName, methodName), out registration) &&
                !table.TryGetValue(("object", methodName), out registration))
            {
                return false;
            }
        }

        var mapping = ResolveTargetGenericMapping(registration, receiver, manager, position);
        ValidateParameters(registration, arguments, mapping, position);
        var callArguments = new object?[arguments.Length + 1];
        callArguments[0] = receiver;
        Array.Copy(arguments, 0, callArguments, 1, arguments.Length);
        result = registration.Callable.Invoke(callArguments, [], position);
        ValidateReturn(registration, result, mapping, position);
        return true;
    }

    private static Dictionary<string, string> ResolveTargetGenericMapping(
        Registration registration,
        object receiver,
        IRuntimeContext manager,
        SourcePosition position)
    {
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = registration.TargetGenericNames;
        if (names.Length == 0) return mapping;

        var observed = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var name in names) observed[name] = [];
        var target = NormalizeTypeName(registration.TargetTypeName);
        if (target is "list" or "array")
        {
            foreach (var item in ExtractListItems(receiver))
            {
                AddObserved(observed, names[0], IlTypeIntrinsics.DescribeType(item));
            }
        }
        else if (target is "dict")
        {
            foreach (var (key, value) in ExtractDictionaryEntries(receiver))
            {
                if (names.Length > 0) AddObserved(observed, names[0], IlTypeIntrinsics.DescribeType(key));
                if (names.Length > 1) AddObserved(observed, names[1], IlTypeIntrinsics.DescribeType(value));
            }
        }

        foreach (var name in names)
        {
            var types = observed[name];
            if (types.Count > 0) mapping[name] = types[0];
        }

        if (mapping.Count == 0) return mapping;
        var typeInfoMapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
        foreach (var (name, type) in mapping)
        {
            typeInfoMapping[name] = new PrimitiveTypeInfo(type);
        }

        for (var index = 0; index < names.Length; index++)
        {
            var name = names[index];
            var rawConstraints = index < registration.TargetConstraints.Length
                ? registration.TargetConstraints[index]
                : string.Empty;
            if (string.IsNullOrWhiteSpace(rawConstraints)) continue;
            var parsed = rawConstraints.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => GenericConstraint.Parse(part, names.ToHashSet(StringComparer.Ordinal), position))
                .ToList();
            var parameter = new GenericParameter(name, parsed, position, false);
            var actualTypes = observed[name];
            if (actualTypes.Count == 0)
            {
                actualTypes = [mapping.TryGetValue(name, out var mapped) ? mapped : "object"];
            }

            var referenced = names.Where(other => other != name &&
                    ContainsTypeToken(rawConstraints, other)).ToArray();
            foreach (var actualType in actualTypes)
            {
                var validation = GenericConstraintValidator.Validate(parameter,
                    new PrimitiveTypeInfo(actualType), typeInfoMapping, manager.ToLegacyManager());
                if (!validation.IsValid)
                {
                    throw new TypeError(position, validation.ErrorMessage ?? "泛型目标类型不满足约束");
                }

                foreach (var other in referenced)
                {
                    foreach (var otherType in observed[other])
                    {
                        var otherMapping = new Dictionary<string, ITypeInfo>(typeInfoMapping, StringComparer.Ordinal)
                        {
                            [other] = new PrimitiveTypeInfo(otherType)
                        };
                        var crossValidation = GenericConstraintValidator.Validate(parameter,
                            new PrimitiveTypeInfo(actualType), otherMapping, manager.ToLegacyManager());
                        if (!crossValidation.IsValid)
                        {
                            throw new TypeError(position,
                                crossValidation.ErrorMessage ?? "泛型目标类型不满足约束");
                        }
                    }
                }
            }
        }

        return mapping;
    }

    private static bool ContainsTypeToken(string annotation, string token)
    {
        var index = 0;
        while (index <= annotation.Length - token.Length)
        {
            var found = annotation.IndexOf(token, index, StringComparison.Ordinal);
            if (found < 0) return false;
            var before = found == 0 || !IsIdentifierChar(annotation[found - 1]);
            var afterIndex = found + token.Length;
            var after = afterIndex >= annotation.Length || !IsIdentifierChar(annotation[afterIndex]);
            if (before && after) return true;
            index = found + 1;
        }

        return false;
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    private static void AddObserved(Dictionary<string, List<string>> observed, string name, string typeName)
    {
        var list = observed[name];
        if (!list.Contains(typeName, StringComparer.OrdinalIgnoreCase)) list.Add(typeName);
    }

    private static void ValidateParameters(
        Registration registration,
        object?[] arguments,
        Dictionary<string, string> mapping,
        SourcePosition position)
    {
        if (registration.ParameterNames.Length == 0) return;
        var bound = new object?[registration.ParameterNames.Length];
        var provided = new bool[registration.ParameterNames.Length];
        var limit = registration.HasParams
            ? Math.Min(arguments.Length, Math.Max(0, registration.ParameterNames.Length - 1))
            : Math.Min(arguments.Length, registration.ParameterNames.Length);
        for (var index = 0; index < limit; index++)
        {
            bound[index] = arguments[index];
            provided[index] = true;
        }

        if (registration.HasParams && registration.ParameterNames.Length > 0)
        {
            var restStart = registration.ParameterNames.Length - 1;
            var rest = new object?[Math.Max(0, arguments.Length - restStart)];
            for (var index = 0; index < rest.Length; index++) rest[index] = arguments[restStart + index];
            bound[restStart] = rest;
            provided[restStart] = true;
        }

        for (var index = 0; index < registration.ParameterNames.Length; index++)
        {
            if (!provided[index]) continue;
            var annotation = index < registration.ParameterTypes.Length ? registration.ParameterTypes[index] : null;
            if (string.IsNullOrWhiteSpace(annotation)) continue;
            var resolved = Substitute(annotation, mapping);
            if (IlTypeIntrinsics.Matches(bound[index], resolved)) continue;
            throw new TypeError(position, resolved, IlTypeIntrinsics.DescribeType(bound[index]),
                $"扩展方法 '{registration.Callable.Name}' 参数 '{registration.ParameterNames[index]}' 类型不匹配");
        }
    }

    private static void ValidateReturn(
        Registration registration,
        object? result,
        Dictionary<string, string> mapping,
        SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(registration.ReturnAnnotation)) return;
        var resolved = Substitute(registration.ReturnAnnotation, mapping);
        if (string.IsNullOrWhiteSpace(resolved) || resolved is "any" or "object" or "void") return;
        if (ContainsUnresolvedGeneric(resolved, registration.TargetGenericNames)) return;
        if (IlTypeIntrinsics.Matches(result, resolved)) return;
        throw new TypeError(position, resolved, IlTypeIntrinsics.DescribeType(result),
            $"扩展方法 '{registration.Callable.Name}' 返回值类型不匹配");
    }

    private static bool ContainsUnresolvedGeneric(string annotation, string[] genericNames)
    {
        foreach (var name in genericNames)
        {
            if (annotation.Contains(name, StringComparison.Ordinal)) return true;
        }

        return false;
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

    private static IEnumerable<object?> ExtractListItems(object receiver)
    {
        switch (receiver)
        {
            case LangValueType langValue:
            {
                var unwrapped = IlValueBridge.Unwrap(langValue);
                if (unwrapped is not null && !ReferenceEquals(unwrapped, receiver) &&
                    unwrapped is not LangValueType)
                {
                    foreach (var item in ExtractListItems(unwrapped)) yield return item;
                    yield break;
                }

                break;
            }
            case string:
                yield break;
            case Array array:
                foreach (var item in array) yield return item;
                yield break;
            case IList list:
                foreach (var item in list) yield return item;
                yield break;
            case IEnumerable enumerable:
                foreach (var item in enumerable) yield return item;
                yield break;
        }
    }

    private static IEnumerable<(object? Key, object? Value)> ExtractDictionaryEntries(object receiver)
    {
        switch (receiver)
        {
            case LangValueType langValue:
            {
                var unwrapped = IlValueBridge.Unwrap(langValue);
                if (unwrapped is not null && !ReferenceEquals(unwrapped, receiver) &&
                    unwrapped is not LangValueType)
                {
                    foreach (var pair in ExtractDictionaryEntries(unwrapped)) yield return pair;
                    yield break;
                }

                break;
            }
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary) yield return (entry.Key, entry.Value);
                yield break;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                {
                    if (item is null) continue;
                    var type = item.GetType();
                    var keyProperty = type.GetProperty("Key");
                    var valueProperty = type.GetProperty("Value");
                    if (keyProperty is null || valueProperty is null) continue;
                    yield return (keyProperty.GetValue(item), valueProperty.GetValue(item));
                }

                yield break;
        }
    }

    private static string ResolveReceiverTypeName(object receiver)
    {
        if (receiver is LangValueType langValue)
        {
            return NormalizeTypeName(langValue.TypeToString());
        }

        return receiver switch
        {
            int => "int",
            long => "int",
            double => "double",
            float => "double",
            bool => "bool",
            string => "string",
            char => "char",
            IDictionary => "dict",
            Array => "array",
            IList => "list",
            IlClassInstance instance => instance.ClassName,
            _ => receiver.GetType().Name
        };
    }

    private static string NormalizeTypeName(string typeName)
    {
        var trimmed = typeName.Trim();
        if (trimmed.EndsWith("?<", StringComparison.Ordinal) || trimmed.EndsWith('<'))
        {
            trimmed = trimmed[..trimmed.IndexOf('<')];
        }

        return trimmed.ToLowerInvariant() switch
        {
            "int" or "integer" => "int",
            "double" or "float" => "double",
            "bool" or "boolean" => "bool",
            "string" => "string",
            "char" => "char",
            "array" => "array",
            "list" => "list",
            "dict" or "dictionary" => "dict",
            "tuple" => "tuple",
            _ => trimmed
        };
    }
}
