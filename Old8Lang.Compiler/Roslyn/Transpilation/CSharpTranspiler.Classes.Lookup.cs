using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void ComputeEffectiveMembers(ClassDecl decl)
    {
        if (decl.EffectiveComputed) return;
        decl.EffectiveComputed = true;
        var fields = new Dictionary<string, ClassFieldDecl>(StringComparer.Ordinal);
        var methods = new Dictionary<string, List<ClassMethodDecl>>(StringComparer.Ordinal);
        var inheritedNames = new HashSet<string>(StringComparer.Ordinal);

        void MergeMethod(ClassMethodDecl method)
        {
            if (!methods.TryGetValue(method.Name, out var list))
            {
                list = [];
                methods[method.Name] = list;
            }

            var key = MethodSignatureKey(method);
            var existing = list.FindIndex(candidate =>
                candidate.IsStatic == method.IsStatic && MethodSignatureKey(candidate) == key);
            if (existing >= 0)
            {
                list[existing] = method;
            }
            else
            {
                list.Add(method);
            }
        }

        if (decl.IsClass)
        {
            if (decl.ParentName is { } parentName && _classes.TryGetValue(parentName, out var parent))
            {
                ComputeEffectiveMembers(parent);
                foreach (var field in parent.Fields) inheritedNames.Add(field.Name);
                foreach (var method in parent.Methods) inheritedNames.Add(method.Name);
            }

            var interfaceDefaults = new Dictionary<string, ClassMethodDecl>(StringComparer.Ordinal);
            CollectInterfaceDefaults(decl.Interfaces, new HashSet<string>(StringComparer.Ordinal), interfaceDefaults);
            foreach (var method in interfaceDefaults.Values)
            {
                if (!inheritedNames.Contains(method.Name)) MergeMethod(method);
            }

            foreach (var mixinName in decl.Mixins)
            {
                if (!_classes.TryGetValue(mixinName, out var mixin) || !mixin.IsMixin) continue;
                ComputeEffectiveMembers(mixin);
                foreach (var field in mixin.Fields) fields[field.Name] = field;
                foreach (var method in mixin.Methods) MergeMethod(method);
            }
        }
        else
        {
            foreach (var parentMixin in decl.Mixins)
            {
                if (!_classes.TryGetValue(parentMixin, out var mixin) || !mixin.IsMixin) continue;
                ComputeEffectiveMembers(mixin);
                foreach (var field in mixin.Fields) fields[field.Name] = field;
                foreach (var method in mixin.Methods) MergeMethod(method);
            }
        }

        foreach (var field in decl.OwnFields) fields[field.Name] = field;
        foreach (var method in decl.OwnMethods) MergeMethod(method);
        decl.Fields = [.. fields.Values];
        decl.Methods = [.. methods.Values.SelectMany(static list => list)];
    }

    private static string MethodSignatureKey(ClassMethodDecl method)
    {
        var parameters = string.Join("|", method.Syntax.Parameters.Select(parameter =>
            (NormalizeAnnotation(parameter.AssumptionType) ?? string.Empty).ToLowerInvariant()));
        var genericCount = method.Syntax.GenericParameters?.Count ?? 0;
        return parameters + "#" + genericCount;
    }

    private List<ClassMethodDecl> CollectClassMethods(ClassDecl classDecl, string methodName, bool isStatic)
    {
        var result = new List<ClassMethodDecl>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ClassDecl? current = classDecl;
        while (current is not null)
        {
            foreach (var method in current.Methods)
            {
                if (method.IsStatic != isStatic || method.Name != methodName) continue;
                if (seen.Add(MethodSignatureKey(method))) result.Add(method);
            }

            current = current.ParentName is { } parentName && _classes.TryGetValue(parentName, out var parent)
                ? parent
                : null;
        }

        return result;
    }

    private void CollectInterfaceDefaults(IEnumerable<string> interfaceNames, HashSet<string> visited,
        Dictionary<string, ClassMethodDecl> output)
    {
        foreach (var interfaceName in interfaceNames)
        {
            if (!visited.Add(interfaceName)) continue;
            if (!_classes.TryGetValue(interfaceName, out var interfaceDecl) || !interfaceDecl.IsInterface) continue;
            CollectInterfaceDefaults(interfaceDecl.Interfaces, visited, output);
            foreach (var method in interfaceDecl.OwnMethods)
            {
                if (!HasMethodBody(method.Syntax)) continue;
                output[method.Name] = method;
            }
        }
    }

    private static bool HasMethodBody(FunctionSyntax syntax) =>
        !syntax.IsDeclarationOnly || syntax.IsExpressionBody;

    /// <summary>收集类未实现的接口必需方法（声明无方法体的接口方法必须由类/父类/mixin/默认实现补齐）。</summary>
    private List<(string Interface, string Method)> FindMissingInterfaceMethods(ClassDecl decl)
    {
        var missing = new List<(string, string)>();
        if (!decl.IsClass) return missing;

        var requiredInterfaces = new List<string>();
        var implemented = new HashSet<string>(StringComparer.Ordinal);
        for (var current = decl; current is not null;)
        {
            requiredInterfaces.AddRange(current.Interfaces);
            foreach (var method in current.Methods)
            {
                if (!method.IsStatic && HasMethodBody(method.Syntax)) implemented.Add(method.Name);
            }

            if (current.ParentName is not null && _classes.TryGetValue(current.ParentName, out var parent) &&
                parent.IsClass)
            {
                current = parent;
                continue;
            }

            break;
        }
        if (requiredInterfaces.Count == 0) return missing;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        void Collect(string interfaceName)
        {
            if (!visited.Add(interfaceName)) return;
            if (!_classes.TryGetValue(interfaceName, out var iface) || !iface.IsInterface) return;
            foreach (var method in iface.OwnMethods)
            {
                if (method.IsStatic) continue;
                if (HasMethodBody(method.Syntax)) continue;
                if (!implemented.Contains(method.Name))
                    missing.Add((iface.Name, method.Name));
            }

            foreach (var parentInterface in iface.Interfaces)
                Collect(parentInterface);
        }

        foreach (var interfaceName in requiredInterfaces)
            Collect(interfaceName);
        return missing;
    }

    private ClassDecl ResolveDeclaringOwner(ClassDecl fallback, string? declaringClassName)
    {
        if (string.IsNullOrEmpty(declaringClassName)) return fallback;
        var declaring = _classOrder.FirstOrDefault(candidate =>
            string.Equals(candidate.ModulePrefix, fallback.ModulePrefix, StringComparison.Ordinal) &&
            string.Equals(candidate.Name, declaringClassName, StringComparison.Ordinal));
        if (declaring is not null) return declaring;
        if (_classes.TryGetValue(declaringClassName, out declaring) && !declaring.IsExternal)
            return declaring;
        return fallback;
    }

    private bool TryFindMember(ClassDecl classDecl, string memberName,
        out ClassFieldDecl? field, out ClassMethodDecl? method, out ClassDecl owner)
    {
        field = classDecl.Fields.FirstOrDefault(candidate => candidate.Name == memberName);
        method = classDecl.Methods.FirstOrDefault(candidate => candidate.Name == memberName);
        if (field is not null || method is not null)
        {
            owner = ResolveDeclaringOwner(classDecl,
                field?.DeclaringClassName ?? method?.DeclaringClassName);
            return true;
        }

        if (classDecl.ParentName is { } parentName && _classes.TryGetValue(parentName, out var parent))
        {
            return TryFindMember(parent, memberName, out field, out method, out owner);
        }

        field = null;
        method = null;
        owner = classDecl;
        return false;
    }

    private bool TryFindStaticMethod(ClassDecl classDecl, string methodName,
        out ClassMethodDecl method, out ClassDecl owner)
    {
        var candidate = classDecl.Methods.FirstOrDefault(item => item.IsStatic && item.Name == methodName);
        if (candidate is not null)
        {
            method = candidate;
            owner = ResolveDeclaringOwner(classDecl, candidate.DeclaringClassName);
            return true;
        }

        if (classDecl.ParentName is { } parentName && _classes.TryGetValue(parentName, out var parent))
        {
            return TryFindStaticMethod(parent, methodName, out method, out owner);
        }

        method = null!;
        owner = classDecl;
        return false;
    }

    private static string ClassIdentity(ClassDecl decl) =>
        $"{decl.Node.Syntax.Position.FileName}::{decl.Name}";

    private List<string> CollectAssignableNames(ClassDecl decl)
    {
        var names = new List<string>();
        names.Add(ClassIdentity(decl));
        AddName(decl.Name);
        if (decl.ParentName is { } parentName) AddName(parentName);
        foreach (var interfaceName in decl.Interfaces) AddName(interfaceName);
        foreach (var mixinName in decl.Mixins) AddName(mixinName);
        return names;

        void AddName(string name)
        {
            _classes.TryGetValue(name, out var target);
            var displayName = target?.Name ?? name;
            if (names.Contains(displayName)) return;
            names.Add(displayName);
            if (target is not null)
            {
                if (target.Name != decl.Name) names.Add(ClassIdentity(target));
                if (target.ParentName is { } targetParent) AddName(targetParent);
                if (target.IsInterface)
                {
                    foreach (var interfaceParent in target.Interfaces) AddName(interfaceParent);
                }

                return;
            }

            if (Old8Lang.Error.Enhanced.LangErrorTypes.TryGetDescriptor(name, out var descriptor))
            {
                var builtinParent = Old8Lang.Error.Enhanced.LangErrorTypes.GetParentName(descriptor);
                if (!string.IsNullOrEmpty(builtinParent)) AddName(builtinParent);
            }
        }
    }

    private bool TryFindStaticField(ClassDecl classDecl, string memberName,
        out ClassFieldDecl field, out ClassDecl owner)
    {
        var candidate = classDecl.Fields.FirstOrDefault(item => item.IsStatic && item.Name == memberName);
        if (candidate is not null)
        {
            field = candidate;
            owner = ResolveDeclaringOwner(classDecl, candidate.DeclaringClassName);
            return true;
        }

        if (classDecl.ParentName is { } parentName && _classes.TryGetValue(parentName, out var parent))
        {
            return TryFindStaticField(parent, memberName, out field, out owner);
        }

        field = null!;
        owner = classDecl;
        return false;
    }
}
