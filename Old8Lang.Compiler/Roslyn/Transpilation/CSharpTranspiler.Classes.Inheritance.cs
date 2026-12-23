using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void ClassifyColonBaseReferences(ClassDecl decl)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in decl.Node.Syntax.BaseTypeReferences)
        {
            var name = NormalizeBaseName(reference.Name);
            if (name == decl.Name)
            {
                throw new TypeError(reference.Position,
                    $"检测到循环继承：类 '{decl.Name}' 直接或间接继承了自身");
            }

            if (!seen.Add(name))
            {
                throw new TypeError(reference.Position, $"类型 '{name}' 重复出现在继承列表中");
            }

            if (name == "LangObject" && !decl.IsInterface && !decl.IsMixin)
            {
                if (decl.ParentName is not null)
                {
                    throw new TypeError(reference.Position,
                        $"类 '{decl.Name}' 不能同时继承多个基类：'{decl.ParentName}' 与 '{name}'");
                }

                decl.ParentName = name;
                continue;
            }

            if (!TryResolveClassMetadata(name, out var target, decl.ModulePrefix))
            {
                if (!decl.IsInterface && !decl.IsMixin && LangErrorTypes.IsSubclassable(name))
                {
                    if (decl.ParentName is not null)
                    {
                        throw new TypeError(reference.Position,
                            $"类 '{decl.Name}' 不能同时继承多个基类：'{decl.ParentName}' 与 '{name}'");
                    }

                    decl.ParentName = name;
                    continue;
                }

                if (IsBuiltinNonInheritable(name))
                {
                    throw new TypeError(reference.Position, $"类型 '{name}' 不可作为基类");
                }

                throw new TypeError(reference.Position, $"未知类型 '{name}'");
            }

            var canonical = target.Name;
            if (target.IsInterface)
            {
                if (decl.IsMixin)
                {
                    throw new TypeError(reference.Position,
                        $"mixin '{decl.Name}' 只能继承 mixin，不能继承接口 '{name}'");
                }
                decl.Interfaces.Add(canonical);
            }
            else if (target.IsMixin)
            {
                if (decl.IsInterface)
                {
                    throw new TypeError(reference.Position,
                        $"接口 '{decl.Name}' 只能继承接口，不能继承 mixin '{name}'");
                }
                decl.Mixins.Add(canonical);
            }
            else
            {
                if (decl.IsInterface)
                {
                    throw new TypeError(reference.Position,
                        $"接口 '{decl.Name}' 只能继承接口，不能继承类 '{name}'");
                }
                if (decl.IsMixin)
                {
                    throw new TypeError(reference.Position,
                        $"mixin '{decl.Name}' 只能继承 mixin，不能继承类 '{name}'");
                }
                if (decl.ParentName is not null)
                {
                    throw new TypeError(reference.Position,
                        $"类 '{decl.Name}' 不能同时继承多个基类：'{decl.ParentName}' 与 '{name}'");
                }

                ValidateBareGenericParent(decl, target, reference.Position);
                decl.ParentName = target.IsExternal ? target.ModulePrefix + target.Name : canonical;
            }
        }
    }

    private static void ValidateBareGenericParent(ClassDecl decl, ClassDecl? parentDecl,
        SourcePosition position)
    {
        if (parentDecl is null) return;
        var parentGeneric = parentDecl.Node.Syntax.GenericParameters;
        if (parentGeneric is not { Count: > 0 }) return;
        var hasExplicitParentArgs = decl.Node.Syntax.ParentGenericTypeParameters is { Count: > 0 };
        if (hasExplicitParentArgs) return;
        var constraints = parentGeneric.Select(parameter =>
        {
            var parts = parameter.StructuredConstraints is { Count: > 0 }
                ? parameter.StructuredConstraints.Select(static constraint => constraint.ToString())
                : parameter.Constraints ?? [];
            return string.Join('|', parts);
        }).ToArray();
        if (constraints.All(string.IsNullOrWhiteSpace)) return;
        var names = parentGeneric.Select(static parameter => parameter.Name).ToArray();
        Old8Lang.Runtime.IlSupport.IlGenericIntrinsics.WithDefaultObjectSpecialization(
            parentDecl.Name, names, constraints, null, position, static () => null);
    }
}
