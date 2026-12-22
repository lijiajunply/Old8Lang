using Old8Lang.AST.Expression;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private bool IsMethodOverriddenInSubclasses(ClassDecl owner, string methodName)
    {
        foreach (var candidate in _classOrder)
        {
            if (!candidate.IsClass || candidate.IsExternal) continue;
            if (ReferenceEquals(candidate, owner)) continue;
            if (!IsDerivedFrom(candidate, owner)) continue;
            if (candidate.OwnMethods.Any(method => !method.IsStatic && method.Name == methodName))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsDerivedFrom(ClassDecl candidate, ClassDecl owner)
    {
        var current = candidate.ParentName;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(current) && visited.Add(current))
        {
            if (!_classes.TryGetValue(current, out var parent)) return false;
            if (ReferenceEquals(parent, owner) ||
                (string.Equals(parent.Name, owner.Name, StringComparison.Ordinal) &&
                 string.Equals(parent.ModulePrefix, owner.ModulePrefix, StringComparison.Ordinal)))
            {
                return true;
            }

            current = parent.ParentName;
        }

        return false;
    }
}
