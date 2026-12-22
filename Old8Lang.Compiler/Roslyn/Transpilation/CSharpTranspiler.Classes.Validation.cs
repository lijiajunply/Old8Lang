using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static string NormalizeBaseName(string name)
    {
        var trimmed = name.Trim();
        var genericIndex = trimmed.IndexOf('<');
        if (genericIndex > 0) trimmed = trimmed[..genericIndex];
        return trimmed.Trim();
    }

    private static bool IsBuiltinNonInheritable(string name) =>
        name.ToLowerInvariant() is "int" or "integer" or "double" or "float" or "string" or "bool" or "boolean"
            or "char" or "list" or "array" or "dict" or "dictionary" or "tuple" or "function" or "null" or "void";

    private void CheckClassCycle(string name, HashSet<string> visiting, SourcePosition position)
    {
        if (!visiting.Add(name)) return;
        if (!_classes.TryGetValue(name, out var decl) || !decl.IsClass)
        {
            visiting.Remove(name);
            return;
        }

        if (decl.ParentName is { } parent)
        {
            if (parent == name || visiting.Contains(parent))
            {
                throw new TypeError(position,
                    $"检测到循环继承：类 '{name}' 直接或间接继承了自身");
            }

            CheckClassCycle(parent, visiting, position);
        }

        visiting.Remove(name);
    }

    private void CheckMixinCycle(string name, HashSet<string> visiting, SourcePosition position)
    {
        if (!visiting.Add(name)) return;
        if (!_classes.TryGetValue(name, out var decl) || !decl.IsMixin)
        {
            visiting.Remove(name);
            return;
        }

        foreach (var parent in decl.Mixins)
        {
            if (parent == name || visiting.Contains(parent))
            {
                throw new TypeError(position,
                    $"检测到循环继承：mixin '{name}' 直接或间接继承了自身");
            }

            CheckMixinCycle(parent, visiting, position);
        }

        visiting.Remove(name);
    }
}
