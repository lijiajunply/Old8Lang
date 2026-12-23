using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitNameOf(NameOfExpression node)
    {
        var segments = node.Segments;
        if (segments.Count == 0) return "\"\"";
        var first = segments[0].IdName;
        if (!IsNameOfVisibleBinding(first))
        {
            throw new NameError(node, first);
        }

        if (segments.Count > 1)
        {
            var owner = ResolveNameOfOwnerType(first);
            var dotted = first;
            foreach (var segment in segments.Skip(1))
            {
                dotted += "." + segment.IdName;
                if (owner is null || !TryFindNameOfMember(owner, segment.IdName, out var nextOwner))
                {
                    throw new NameError(node, dotted);
                }

                owner = nextOwner;
            }
        }

        return CSharpLiteralEncoder.String(node.LastName);
    }

    private bool IsNameOfVisibleBinding(string name)
    {
        if (FindLocal(name) is not null) return true;
        if (_plan.TopLevel.ContainsKey(name)) return true;
        if (FindFunctions(name).Count > 0) return true;
        if (_classes.ContainsKey(name) || _imports.Classes.ContainsKey(name)) return true;
        if (_imports.Variables.ContainsKey(name)) return true;
        if (_imports.Functions.ContainsKey(name)) return true;
        if (_imports.Enums.ContainsKey(name)) return true;
        return false;
    }

    private ClassDecl? ResolveNameOfOwnerType(string name)
    {
        if (FindLocal(name) is { } local)
        {
            if (!string.IsNullOrWhiteSpace(local.AnnotationText) &&
                TryResolveNameOfTypeName(local.AnnotationText!, out var localClass))
            {
                return localClass;
            }

            return null;
        }

        if (_topLevelClassTypes.TryGetValue(name, out var tracked) &&
            TryResolveNameOfTypeName(tracked, out var trackedClass))
        {
            return trackedClass;
        }

        if (_topLevelAnnotations.TryGetValue(name, out var annotation) &&
            !string.IsNullOrWhiteSpace(annotation) &&
            TryResolveNameOfTypeName(annotation!, out var annotatedClass))
        {
            return annotatedClass;
        }

        if (TryResolveNameOfTypeName(name, out var classDecl))
        {
            return classDecl;
        }

        return null;
    }

    private bool TryResolveNameOfTypeName(string typeName, out ClassDecl classDecl)
    {
        var normalized = NormalizeNameOfTypeName(typeName);
        if (normalized.Length == 0)
        {
            classDecl = null!;
            return false;
        }

        if (TryResolveClassMetadata(normalized, out classDecl)) return true;
        if (_classes.TryGetValue(normalized, out classDecl!) && (classDecl.IsClass || classDecl.IsMixin))
        {
            return true;
        }

        classDecl = null!;
        return false;
    }

    private static string NormalizeNameOfTypeName(string typeName)
    {
        var trimmed = typeName.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["const ".Length..].Trim();
        }

        while (trimmed.EndsWith('?')) trimmed = trimmed[..^1].Trim();
        var genericIndex = trimmed.IndexOf('<');
        if (genericIndex >= 0) trimmed = trimmed[..genericIndex].Trim();
        return trimmed;
    }

    private bool TryFindNameOfMember(ClassDecl owner, string memberName, out ClassDecl? nextOwner)
    {
        nextOwner = null;
        if (!TryFindMember(owner, memberName, out var field, out var method, out _) &&
            !TryFindMember(owner, PropertyRuntime.GetterName(memberName), out field, out method, out _))
        {
            return false;
        }

        if (field is not null)
        {
            if (!string.IsNullOrWhiteSpace(field.Annotation) &&
                TryResolveNameOfTypeName(field.Annotation!, out var fieldOwner))
            {
                nextOwner = fieldOwner;
            }

            return true;
        }

        if (method is not null)
        {
            var returnAnnotation = method.Syntax.Id?.AssumptionType;
            if (!string.IsNullOrWhiteSpace(returnAnnotation) &&
                TryResolveNameOfTypeName(returnAnnotation!, out var methodOwner))
            {
                nextOwner = methodOwner;
            }

            return true;
        }

        return false;
    }
}
