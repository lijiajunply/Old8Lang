using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Error.Enhanced;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private enum ClassKind
    {
        Class,
        Union,
        Interface,
        Mixin
    }

    private sealed record ClassFieldDecl(
        string Name,
        string CSharpName,
        LangExpression Value,
        bool IsStatic,
        bool IsPrivate,
        bool IsProtected,
        SourcePosition Position,
        string? Annotation = null,
        string ModulePrefix = "",
        string? DeclaringClassName = null);

    private sealed record ClassMethodDecl(
        string Name,
        string CSharpMethodName,
        FunctionSyntax Syntax,
        bool IsStatic,
        bool IsPrivate,
        bool IsProtected,
        SourcePosition Position,
        string ModulePrefix = "",
        string? DeclaringClassName = null);

    private sealed class ClassDecl
    {
        public required string Name { get; init; }
        public required string ModulePrefix { get; init; }
        public required string CSharpName { get; init; }
        public required string FactoryName { get; init; }
        public required ClassInit Node { get; init; }
        public required ClassKind Kind { get; init; }
        public BoundClassContract? InvariantContract { get; set; }
        public bool IsBusinessError { get; set; }
        public bool IsExternal { get; init; }
        public required List<ClassFieldDecl> OwnFields { get; init; }
        public required List<ClassMethodDecl> OwnMethods { get; init; }
        public List<ClassFieldDecl> Fields { get; set; } = [];
        public List<ClassMethodDecl> Methods { get; set; } = [];
        public string? ParentName { get; set; }
        public List<string> Interfaces { get; } = [];
        public List<string> Mixins { get; } = [];
        public bool EffectiveComputed { get; set; }
        public bool IsInterface => Kind == ClassKind.Interface;
        public bool IsMixin => Kind == ClassKind.Mixin;
        public bool IsUnion => Kind == ClassKind.Union;
        public bool IsClass => Kind is ClassKind.Class or ClassKind.Union;
    }

    private readonly Dictionary<string, ClassDecl> _classes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ClassDecl> _externalClasses = new(StringComparer.Ordinal);
    private readonly List<ClassDecl> _classOrder = [];
    private readonly Dictionary<string, string> _topLevelClassTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _topLevelAnnotations = new(StringComparer.Ordinal);
    private string _globalPrefix = string.Empty;
    private string? _currentClassName;

    private string GlobalFieldName(string name) => _globalPrefix + FieldName(name);
    private string GlobalInitName(string name) =>
        _globalPrefix + CSharpIdentifierEscaper.Escape(_modulePrefix + "__inited_" + name);
    private string GlobalAliveName(string name) => _globalPrefix + AliveName(name);
    private string GlobalAnnotationFieldName(string name) => _globalPrefix + AnnotationFieldName(name);
    private string GlobalStaticFieldName(ClassDecl owner, ClassFieldDecl field) =>
        _globalPrefix + StaticFieldName(owner, field);

    private static string StaticFieldName(ClassDecl owner, ClassFieldDecl field) =>
        CSharpIdentifierEscaper.Escape($"{owner.ModulePrefix}__static_{owner.Name}_{field.Name}");

    private void InitializeClasses()
    {
        _classes.Clear();
        _externalClasses.Clear();
        _classOrder.Clear();
        foreach (var imported in _imports.ImportedModules.Values)
        {
            var importedDeclarations = new List<ClassInit>();
            foreach (var statement in imported.Program.ImportStatements.Concat(imported.Program.OtherStatements))
            {
                CollectClassDeclarations(statement, importedDeclarations);
            }

            foreach (var classInit in importedDeclarations)
            {
                var importedDecl = BuildClassDecl(classInit, imported.ModulePrefix, isExternal: true);
                var canonicalKey = importedDecl.ModulePrefix + importedDecl.Name;
                _externalClasses.TryAdd(canonicalKey, importedDecl);
                _classes.TryAdd(importedDecl.Name, importedDecl);
                _classes[canonicalKey] = importedDecl;
                _classOrder.Add(importedDecl);
            }
        }

        var declarations = new List<ClassInit>();
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            CollectClassDeclarations(statement, declarations);
        }

        foreach (var classInit in declarations)
        {
            var decl = BuildClassDecl(classInit, _modulePrefix, isExternal: false);
            _classes[decl.Name] = decl;
            _classOrder.Add(decl);
        }

        ClassifyInheritance();
        foreach (var decl in _classOrder)
        {
            if (decl.IsInterface) continue;
            ComputeEffectiveMembers(decl);
        }

        _topLevelClassTypes.Clear();
        _topLevelAnnotations.Clear();
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            if (statement is not SetStatement { Id: { } id } set) continue;
            if (!string.IsNullOrWhiteSpace(id.AssumptionType) &&
                !_topLevelAnnotations.ContainsKey(id.IdName))
            {
                _topLevelAnnotations[id.IdName] = id.AssumptionType;
            }

            var className = ExtractConstructorClass(set.Value);
            if (className is not null && _classes.TryGetValue(className, out var classDecl) && classDecl.IsClass)
            {
                _topLevelClassTypes[id.IdName] = className;
            }
        }
    }

    private ClassDecl BuildClassDecl(ClassInit classInit, string modulePrefix, bool isExternal)
    {
        var syntax = classInit.Syntax;
        var kind = syntax.IsUnion ? ClassKind.Union
            : syntax.IsInterface ? ClassKind.Interface
            : syntax.IsMixin ? ClassKind.Mixin
            : ClassKind.Class;
        var fields = new List<ClassFieldDecl>();
        var methods = new List<ClassMethodDecl>();
        var fieldNames = new HashSet<string>(StringComparer.Ordinal);
        var methodNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        string NextMethodName(string methodName)
        {
            var count = methodNameCounts.GetValueOrDefault(methodName) + 1;
            methodNameCounts[methodName] = count;
            return count == 1 ? methodName : methodName + "__" + count;
        }
        foreach (var member in syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements))
        {
            switch (member)
            {
                case ClassFieldSetStatement fieldSet:
                    if (fieldNames.Add(fieldSet.Id.IdName))
                    {
                        fields.Add(new ClassFieldDecl(
                            fieldSet.Id.IdName,
                            CSharpIdentifierEscaper.Escape("__f_" + fieldSet.Id.IdName),
                            fieldSet.Value,
                            fieldSet.Id.HasModifier(AccessModifierType.Static),
                            fieldSet.Id.HasModifier(AccessModifierType.Private),
                            fieldSet.Id.HasModifier(AccessModifierType.Protected),
                            fieldSet.Id.Position,
                            fieldSet.Id.AssumptionType,
                            modulePrefix,
                            syntax.ClassName));
                    }
                    break;
                case SetStatement { Id: { } fieldId } fieldSet:
                    if (fieldNames.Add(fieldId.IdName))
                    {
                        fields.Add(new ClassFieldDecl(
                            fieldId.IdName,
                            CSharpIdentifierEscaper.Escape("__f_" + fieldId.IdName),
                            fieldSet.Value,
                            false,
                            false,
                            false,
                            fieldId.Position,
                            fieldId.AssumptionType,
                            modulePrefix,
                            syntax.ClassName));
                    }
                    break;
                case FuncInit func when func.Id is not null:
                    methods.Add(new ClassMethodDecl(
                        func.Id.IdName,
                        CSharpIdentifierEscaper.Escape(
                            "__m_" + syntax.ClassName + "_" + NextMethodName(func.Id.IdName)),
                        func.Syntax,
                        false,
                        false,
                        false,
                        func.Id.Position,
                        modulePrefix,
                        syntax.ClassName));
                    break;
                case ClassFuncInitStatement classFunc:
                    var methodName = classFunc.Function.Id?.IdName ?? classFunc.Id.IdName;
                    var isStatic = classFunc.Id.HasModifier(AccessModifierType.Static);
                    var isPrivate = classFunc.Id.HasModifier(AccessModifierType.Private);
                    var isProtected = classFunc.Id.HasModifier(AccessModifierType.Protected);
                    var uniqueMethodName = NextMethodName(methodName);
                    var csharpName = isStatic
                        ? CSharpIdentifierEscaper.Escape(
                            modulePrefix + "__static_" + syntax.ClassName + "_" + uniqueMethodName)
                        : CSharpIdentifierEscaper.Escape("__m_" + syntax.ClassName + "_" + uniqueMethodName);
                    methods.Add(new ClassMethodDecl(
                        methodName,
                        csharpName,
                        classFunc.Function,
                        isStatic,
                        isPrivate,
                        isProtected,
                        classFunc.Id.Position,
                        modulePrefix,
                        syntax.ClassName));
                    break;
            }
        }

        return new ClassDecl
        {
            Name = syntax.ClassName,
            ModulePrefix = modulePrefix,
            CSharpName = CSharpIdentifierEscaper.Escape(modulePrefix + "__cls_" + syntax.ClassName),
            FactoryName = CSharpIdentifierEscaper.Escape(modulePrefix + "__new_" + syntax.ClassName),
            Node = classInit,
            Kind = kind,
            InvariantContract = ContractBinder.BindClass(syntax),
            IsExternal = isExternal,
            OwnFields = fields,
            OwnMethods = methods
        };
    }

    private static void CollectClassDeclarations(OldStatement statement, List<ClassInit> output)
    {
        switch (statement)
        {
            case ClassInit classInit:
                output.Add(classInit);
                foreach (var member in classInit.Body.ImportStatements.Concat(classInit.Body.OtherStatements))
                {
                    if (member is ClassInit nested) CollectClassDeclarations(nested, output);
                }
                break;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                    CollectClassDeclarations(child, output);
                break;
        }
    }

    private void ClassifyInheritance()
    {
        foreach (var decl in _classOrder)
        {
            var syntax = decl.Node.Syntax;
            if (syntax.UsesColonInheritance)
            {
                ClassifyColonBaseReferences(decl);
                continue;
            }

            if (decl.IsInterface)
            {
                foreach (var parent in syntax.ImplementsNames)
                {
                    decl.Interfaces.Add(ValidateBaseName(decl, parent, "接口"));
                }

                continue;
            }

            if (decl.IsMixin)
            {
                if (!string.IsNullOrWhiteSpace(syntax.ParentClassName))
                {
                    var parent = NormalizeBaseName(syntax.ParentClassName);
                    if (!TryResolveClassMetadata(parent, out var parentDecl, decl.ModulePrefix) ||
                        !parentDecl.IsMixin)
                    {
                        throw new TypeError(decl.Node.Position, $"未知类型 '{parent}' 或不可作为 mixin 基类");
                    }

                    if (parentDecl.Name == decl.Name)
                    {
                        throw new TypeError(decl.Node.Position,
                            $"检测到循环继承：mixin '{decl.Name}' 直接或间接继承了自身");
                    }

                    decl.Mixins.Add(parentDecl.Name);
                }

                foreach (var mixinName in syntax.MixinNames)
                {
                    var normalized = NormalizeBaseName(mixinName);
                    if (!TryResolveClassMetadata(normalized, out var mixinDecl, decl.ModulePrefix) ||
                        !mixinDecl.IsMixin)
                    {
                        throw new TypeError(decl.Node.Position, $"未知类型 '{normalized}' 或不可作为 mixin");
                    }

                    if (!decl.Mixins.Contains(mixinDecl.Name)) decl.Mixins.Add(mixinDecl.Name);
                }

                continue;
            }

            if (!string.IsNullOrWhiteSpace(syntax.ParentClassName))
            {
                var parent = NormalizeBaseName(syntax.ParentClassName);
                ValidateClassParent(decl, parent, syntax.Position, decl.ModulePrefix);
                TryResolveClassMetadata(parent, out var parentDecl, decl.ModulePrefix);
                ValidateBareGenericParent(decl, parentDecl, syntax.Position);
                decl.ParentName = parentDecl is { IsExternal: true }
                    ? parentDecl.ModulePrefix + parentDecl.Name
                    : parentDecl?.Name ?? parent;
            }

            foreach (var interfaceName in syntax.ImplementsNames)
            {
                var normalized = ValidateBaseName(decl, interfaceName, "接口");
                if (!decl.Interfaces.Contains(normalized)) decl.Interfaces.Add(normalized);
            }

            foreach (var mixinName in syntax.MixinNames)
            {
                var normalized = NormalizeBaseName(mixinName);
                if (!TryResolveClassMetadata(normalized, out var mixinDecl, decl.ModulePrefix) ||
                    !mixinDecl.IsMixin)
                {
                    throw new TypeError(decl.Node.Position, $"未知类型 '{normalized}' 或不可作为 mixin");
                }

                if (!decl.Mixins.Contains(mixinDecl.Name)) decl.Mixins.Add(mixinDecl.Name);
            }
        }

        foreach (var decl in _classOrder)
        {
            if (decl.IsInterface) continue;
            var visiting = new HashSet<string>(StringComparer.Ordinal);
            if (decl.IsClass)
            {
                CheckClassCycle(decl.Name, visiting, decl.Node.Position);
            }
            else
            {
                CheckMixinCycle(decl.Name, visiting, decl.Node.Position);
            }
        }

        foreach (var decl in _classOrder)
        {
            if (decl.IsClass)
            {
                decl.IsBusinessError = ResolveBusinessError(decl, new HashSet<string>(StringComparer.Ordinal));
            }
        }

        foreach (var decl in _classOrder)
        {
            if (!decl.IsBusinessError) continue;
            foreach (var field in decl.OwnFields)
            {
                if (BusinessErrorRuntime.IsReservedMember(field.Name))
                {
                    throw new TypeError(field.Position,
                        $"类 '{decl.Name}' 声明的成员 '{field.Name}' 与异常诊断保留成员冲突");
                }
            }

            foreach (var method in decl.OwnMethods)
            {
                if (BusinessErrorRuntime.IsReservedMember(method.Name))
                {
                    throw new TypeError(method.Position,
                        $"类 '{decl.Name}' 声明的成员 '{method.Name}' 与异常诊断保留成员冲突");
                }
            }
        }
    }

    private bool ResolveBusinessError(ClassDecl decl, HashSet<string> visiting)
    {
        if (decl.IsBusinessError) return true;
        if (decl.ParentName is null) return false;
        if (_classes.TryGetValue(decl.ParentName, out var parent))
        {
            if (!parent.IsClass) return false;
            if (!visiting.Add(decl.Name)) return false;
            var result = ResolveBusinessError(parent, visiting);
            visiting.Remove(decl.Name);
            return result;
        }

        return LangErrorTypes.IsSubclassable(decl.ParentName);
    }

    private bool TryResolveClassMetadata(string name, out ClassDecl decl, string? modulePrefix = null)
    {
        if (!string.IsNullOrEmpty(modulePrefix) &&
            _externalClasses.TryGetValue(modulePrefix + name, out decl!))
        {
            return true;
        }

        if (_imports.Classes.TryGetValue(name, out var imported) &&
            _externalClasses.TryGetValue(imported.ModulePrefix + imported.Name, out decl!))
        {
            return true;
        }

        if (_classes.TryGetValue(name, out decl!)) return true;
        decl = null!;
        return false;
    }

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
                decl.Interfaces.Add(canonical);
            }
            else if (target.IsMixin)
            {
                decl.Mixins.Add(canonical);
            }
            else if (decl.IsMixin)
            {
                decl.Mixins.Add(canonical);
            }
            else
            {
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

    private string ValidateBaseName(ClassDecl decl, string name, string expectedKind)
    {
        var normalized = NormalizeBaseName(name);
        if (!TryResolveClassMetadata(normalized, out var target, decl.ModulePrefix))
        {
            if (IsBuiltinNonInheritable(normalized))
            {
                throw new TypeError(decl.Node.Position, $"类型 '{normalized}' 不可作为{expectedKind}");
            }

            throw new TypeError(decl.Node.Position, $"未知类型 '{normalized}'");
        }

        if (expectedKind == "接口" && !target.IsInterface)
        {
            throw new TypeError(decl.Node.Position, $"类型 '{normalized}' 不是接口");
        }

        return target.Name;
    }

    private void ValidateClassParent(ClassDecl decl, string parent, SourcePosition position,
        string? modulePrefix = null)
    {
        if (parent == decl.Name)
        {
            throw new TypeError(position, $"检测到循环继承：类 '{decl.Name}' 直接或间接继承了自身");
        }

        if (!TryResolveClassMetadata(parent, out var parentDecl, modulePrefix))
        {
            if (parent == "LangObject" || LangErrorTypes.IsSubclassable(parent))
            {
                return;
            }

            if (IsBuiltinNonInheritable(parent))
            {
                throw new TypeError(position, $"类型 '{parent}' 不可作为基类");
            }

            throw new TypeError(position, $"未知类型 '{parent}'");
        }

        if (!parentDecl.IsClass)
        {
            throw new TypeError(position, $"类型 '{parent}' 不可作为基类");
        }
    }

}
