using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Runtime;

/// <summary>nameof 名称解析：只查声明与绑定，不执行 getter、模块加载或用户代码。</summary>
public static class NameOfResolver
{
    public static string Resolve(VariateManager manager, NameOfExpression node)
    {
        var segments = node.Segments;
        var firstName = segments[0].IdName;
        var owner = ResolveFirst(manager, node, firstName, out var found);
        if (!found)
            throw new NameError(node, firstName);
        if (segments.Count == 1)
            return firstName;

        var dotted = firstName;
        for (var i = 1; i < segments.Count; i++)
        {
            var memberName = segments[i].IdName;
            dotted += "." + memberName;
            if (owner is null || !HasMember(manager, owner, memberName, out var memberOwner))
                throw new NameError(node, dotted);

            if (i == segments.Count - 1)
                return memberName;

            owner = memberOwner;
            if (owner is null)
                throw new NameError(node, dotted + "." + segments[i + 1].IdName);
        }

        return segments[^1].IdName;
    }

    private static object? ResolveFirst(VariateManager manager, NameOfExpression node, string name, out bool found)
    {
        for (var i = manager.Scopes.Count - 1; i >= 0; i--)
        {
            if (manager.Scopes[i].TryGetValue(name, out var value))
            {
                found = true;
                return value;
            }
        }

        var imported = manager.GetAny(new LangId(name, position: node.Position));
        if (imported is not null)
        {
            found = true;
            return imported;
        }

        if (manager.TryGetPendingClassSyntax(name, out var syntax) && syntax is not null)
        {
            found = true;
            return ClassSyntaxRuntimeFactory.Create(syntax);
        }

        found = false;
        return null;
    }

    private static bool HasMember(VariateManager manager, object owner, string memberName, out object? memberOwner)
    {
        memberOwner = null;
        switch (owner)
        {
            case TypeTemplate template:
                return TypeTemplateHasMember(manager, template, memberName, ref memberOwner);
            case AnyLangValue any:
                return AnyHasMember(manager, any, memberName, ref memberOwner);
            case TypeLangValue typeValue:
            {
                var template = ResolveTemplate(manager, typeValue.Name);
                return template is not null &&
                       TypeTemplateHasMember(manager, template, memberName, ref memberOwner);
            }
            case ClassInit classInit:
                return TypeTemplateHasMember(manager, classInit.GetTypeTemplate(), memberName, ref memberOwner);
            case EnumTemplate enumTemplate:
                return enumTemplate.HasMember(memberName);
            default:
                return false;
        }
    }

    private static bool AnyHasMember(VariateManager manager, AnyLangValue any, string memberName,
        ref object? memberOwner)
    {
        var template = manager.GetAny(any.ClassId) as TypeTemplate
                       ?? ResolveTemplate(manager, any.ClassId.IdName);
        if (template is not null &&
            TypeTemplateHasMember(manager, template, memberName, ref memberOwner))
            return true;

        var metadata = any.Metadata;
        var field = metadata.FieldTable.LookupField(memberName);
        if (field is not null)
        {
            memberOwner = ResolveAnnotationTemplate(manager, field.TypeAnnotation);
            return true;
        }

        var methods = metadata.MethodTable.LookupMethod(memberName);
        if (methods is not { Count: > 0 })
            methods = metadata.MethodTable.LookupMethod(PropertyRuntime.GetterName(memberName));
        if (methods is { Count: > 0 })
        {
            memberOwner = ResolveMethodOwner(manager, methods.Select(m => m.Implementation));
            return true;
        }

        if (metadata.StaticMemberNames.Contains(memberName))
            return true;

        return false;
    }

    private static bool TypeTemplateHasMember(VariateManager manager, TypeTemplate template, string memberName,
        ref object? memberOwner)
    {
        foreach (var pair in template.Variates)
        {
            if (pair.Key.IdName != memberName &&
                pair.Key.IdName != PropertyRuntime.GetterName(memberName))
                continue;

            memberOwner = ResolveDeclaredMemberOwner(manager, pair.Key, pair.Value);
            return true;
        }

        foreach (var pair in template.StaticVariates)
        {
            if (pair.Key.IdName != memberName &&
                pair.Key.IdName != PropertyRuntime.GetterName(memberName))
                continue;

            memberOwner = ResolveDeclaredMemberOwner(manager, pair.Key, pair.Value);
            return true;
        }

        if (template.ParentClassName is not null)
        {
            var parent = ResolveTemplate(manager, template.ParentClassName);
            if (parent is not null && TypeTemplateHasMember(manager, parent, memberName, ref memberOwner))
                return true;
        }

        foreach (var mixinName in template.MixinNames)
        {
            var mixin = ResolveTemplate(manager, mixinName);
            if (mixin is not null && TypeTemplateHasMember(manager, mixin, memberName, ref memberOwner))
                return true;
        }

        foreach (var interfaceName in template.ImplementsNames)
        {
            var iface = ResolveTemplate(manager, interfaceName);
            if (iface is not null && TypeTemplateHasMember(manager, iface, memberName, ref memberOwner))
                return true;
        }

        return false;
    }

    private static object? ResolveDeclaredMemberOwner(VariateManager manager, ClassMemberId memberId,
        LangExpression value)
    {
        switch (value)
        {
            case TypeTemplate nested:
                return nested;
            case FuncLangValue function:
                return ResolveAnnotationTemplate(manager, function.Id?.AssumptionType);
            case MethodOverloadList overloads:
                return ResolveMethodOwner(manager, overloads.Overloads);
        }

        return ResolveAnnotationTemplate(manager, memberId.AssumptionType);
    }

    private static object? ResolveMethodOwner(VariateManager manager, IEnumerable<FuncLangValue> methods)
    {
        TypeTemplate? resolved = null;
        foreach (var method in methods)
        {
            var annotation = NormalizeTypeAnnotation(method.Id?.AssumptionType);
            if (annotation is null)
                continue;
            var template = ResolveTemplate(manager, annotation);
            if (template is null)
                return null;
            if (resolved is not null && !ReferenceEquals(resolved, template))
                return null;
            resolved = template;
        }

        return resolved;
    }

    private static TypeTemplate? ResolveAnnotationTemplate(VariateManager manager, string? annotation)
    {
        var normalized = NormalizeTypeAnnotation(annotation);
        return normalized is null ? null : ResolveTemplate(manager, normalized);
    }

    private static string? NormalizeTypeAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
            return null;

        var normalized = annotation.Trim();
        if (normalized.StartsWith("const", StringComparison.Ordinal) && normalized.Length > 5 &&
            char.IsWhiteSpace(normalized[5]))
            normalized = normalized[5..].Trim();

        if (normalized.EndsWith('?'))
            normalized = normalized[..^1].Trim();

        if (normalized.Length == 0)
            return null;

        foreach (var ch in normalized)
        {
            if (!(char.IsLetterOrDigit(ch) || ch is '_' or '.' or '$'))
                return null;
        }

        return normalized;
    }

    private static TypeTemplate? ResolveTemplate(VariateManager manager, string name)
    {
        var normalized = NormalizeTypeAnnotation(name);
        if (normalized is null)
            return null;

        var dot = normalized.IndexOf('.');
        if (dot >= 0)
        {
            var owner = ResolveTemplate(manager, normalized[..dot]);
            if (owner is null)
                return null;

            var memberName = normalized[(dot + 1)..];
            foreach (var pair in owner.Variates)
                if (pair.Key.IdName == memberName && pair.Value is TypeTemplate nested)
                    return nested;
            foreach (var pair in owner.StaticVariates)
                if (pair.Key.IdName == memberName && pair.Value is TypeTemplate nested)
                    return nested;
            return null;
        }

        for (var i = manager.Scopes.Count - 1; i >= 0; i--)
        {
            if (manager.Scopes[i].TryGetValue(normalized, out var value) && value is TypeTemplate visible)
                return visible;
        }

        if (manager.GetAny(new LangId(normalized)) is TypeTemplate imported)
            return imported;

        if (manager.TryGetPendingClassSyntax(normalized, out var syntax) && syntax is not null)
            return ClassSyntaxRuntimeFactory.Create(syntax);

        return TypeTemplate.FindType(normalized);
    }
}
