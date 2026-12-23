using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.Runtime;

/// <summary>if/elif 条件模式的共享匹配语义：成功一次性返回绑定，失败不泄漏。</summary>
public static class IfPatternRuntime
{
    public static bool TryMatch(PatternConditionExpression node, object? value, VariateManager? manager,
        out object?[] bindings)
    {
        bindings = [];
        if (node.Structure is not null)
        {
            var matched = StructuralPatternRuntime.TryMatch(node.Structure, value,
                name => ResolveUnionPatternType(manager, name), manager);
            if (matched is null)
                return false;
            var names = StructuralPatternRuntime.CollectBindingNames(node.Structure);
            bindings = new object?[names.Length];
            for (var i = 0; i < names.Length; i++)
                bindings[i] = matched.TryGetValue(names[i], out var bound) ? bound : null;
            return true;
        }

        if (node.TypeName is null || !IsTypeMatch(value, node.TypeName, manager))
            return false;

        if (!string.IsNullOrEmpty(node.BindingName) && node.BindingName != "_")
            bindings = [value];
        return true;
    }

    public static object?[] Encode(PatternConditionExpression node)
    {
        if (node.Structure is not null)
            return ["s", StructuralPatternDescriptor.Encode(node.Structure)];
        return ["t", node.TypeName, node.BindingName];
    }

    public static object?[]? TryMatchDescriptor(object?[] descriptor, object? value,
        VariateManager? manager = null)
    {
        if (descriptor.Length < 2 || descriptor[0] is not string kind)
            return null;
        if (kind == "s" && descriptor[1] is object?[] structural)
            return StructuralPatternDescriptor.TryMatch(structural, value,
                name => ResolveUnionPatternType(manager, name), manager);
        if (kind == "t")
        {
            var typeName = descriptor[1] as string ?? "";
            var bindingName = descriptor.Length > 2 ? descriptor[2] as string : null;
            if (!IsTypeMatch(value, typeName, manager ?? RuntimeGlobalWriter.CurrentManager))
                return null;
            if (!string.IsNullOrEmpty(bindingName) && bindingName != "_")
                return [value];
            return [];
        }
        return null;
    }

    /// <summary>把模式中的 union 类型名解析到当前执行上下文可见的声明身份。</summary>
    private static UnionPatternResolution? ResolveUnionPatternType(VariateManager? manager, string typeName)
    {
        if (manager is not null)
        {
            var segments = typeName.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length > 0)
            {
                LangValueType? current = manager.GetValue(new LangId(segments[0]));
                for (var i = 1; i < segments.Length && current is not null; i++)
                {
                    current = current is AST.Expression.ModuleObjects.UnifiedModule module
                        ? module.GetSymbol(segments[i])
                        : null;
                }

                if (current is TypeTemplate template)
                    return new UnionPatternResolution(template.DeclarationIdentity, template.ClassName);

                if (segments.Length == 1 && manager.ResolveTypeTemplate(typeName) is { } resolved)
                    return new UnionPatternResolution(resolved.DeclarationIdentity, resolved.ClassName);
            }
        }

        return VMContext.CurrentVM?.ResolveUnionPatternType(typeName);
    }

    public static bool TryMatchById(int id, object? value, out object?[] bindings)
    {
        bindings = [];
        var node = IfPatternRegistry.Get(id);
        if (node is null)
            return false;
        return TryMatch(node, value, RuntimeGlobalWriter.CurrentManager, out bindings);
    }

    /// <summary>供惰性序列 OfType 等复用 is 语义的类型匹配入口。</summary>
    public static bool IsTypeMatch(object? value, string typeName, VariateManager? manager = null) =>
        TypeSystem.TypeAliasRuntime.MatchInstance(typeName, value,
            baseType => IsTypeMatch(value, baseType, manager)) ?? MatchesType(value, typeName, manager);

    private static bool MatchesType(object? value, string typeName, VariateManager? manager)
    {
        var raw = value;
        if (raw is NativeAnyLangValue native)
            raw = native.GetNativeObject() ?? raw;

        switch (typeName.ToLowerInvariant())
        {
            case "int": return raw is int or long or short or byte or sbyte or IntLangValue;
            case "double": return raw is double or float or decimal or DoubleLangValue;
            case "string": return raw is string or StringLangValue;
            case "bool": return raw is bool or BoolLangValue;
            case "char": return raw is char or CharLangValue;
            case "list":
                return raw is ListLangValue or
                       IList and not Array;
            case "array":
                return raw is ArrayLangValue or Array;
            case "dictionary":
            case "dict": return raw is DictionaryLangValue or IDictionary;
            case "tuple": return raw is Tuple<object?, object?> || VmTupleShape.TryGetElements(raw, out _);
            case "any":
            case "object": return true;
            case "null": return raw is null or NullLangValue;
        }

        if (raw is Old8Lang.Runtime.IlSupport.IlClassInstance classInstance)
            return classInstance.IsAssignableTo(typeName);
        if (raw is BytecodeObjectInstance vmObject)
            return (vmObject.Layout is { } layout && layout.IsAssignableTo(typeName)) ||
                   ClassNameMatches(vmObject.ClassName, typeName);
        if (IlInterfaceRegistry.IsInstanceOf(raw, typeName))
            return true;
        if (raw is AnyLangValue any)
            return ClassNameMatches(any.ClassId.IdName, typeName) ||
                   (manager is not null && OperationRuntimeExtensions.CheckIsInstance(any, typeName, manager));
        if (raw is LangValueType langValue)
            return manager is not null && OperationRuntimeExtensions.CheckIsInstance(langValue, typeName, manager);
        if (raw is null)
            return false;

        for (var type = raw.GetType(); type is not null; type = type.BaseType)
        {
            if (type.Name == typeName)
                return true;
            foreach (var iface in type.GetInterfaces())
            {
                if (iface.Name == typeName)
                    return true;
            }
        }
        return false;
    }

    private static bool ClassNameMatches(string actual, string expected) => actual == expected;
}
