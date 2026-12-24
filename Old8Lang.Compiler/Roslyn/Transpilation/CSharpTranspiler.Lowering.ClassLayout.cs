using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>整个模块依赖图的类事实：单个模块无法判断同名类、跨模块继承与枚举是否存在。</summary>
public sealed record ClassGraphFacts(
    IReadOnlySet<string> DuplicateNames,
    IReadOnlySet<string> ExternallyExtendedNames,
    bool DeclaresEnum);

/// <summary>
/// 类布局规划：以继承树为单位判断能否特化，决定字段的原生存储，并把同名方法编为强类型方法组。
/// 树中任何一个类不符合条件，整棵树保持动态形态。
/// </summary>
public sealed partial class CSharpTranspiler
{
    private sealed record FieldLayout(ClassFieldDecl Field, ClassDecl Owner, StaticType Storage, bool IsUnique);

    /// <summary>方法组成员。<c>ImplName</c> 是非虚实现；组内有覆盖时经 <c>VirtualName</c> 由 CLR 分派。</summary>
    private sealed record MethodMember(ClassLayout Layout, ClassMethodDecl Method, FunctionDecl Decl,
        FunctionSignature Signature, string ImplName, string? VirtualName, bool IsGroupRoot)
    {
        public bool IsRejected => Signature.IsRejected;
    }

    private sealed class ClassLayout(ClassDecl decl, int ordinal)
    {
        public ClassDecl Decl { get; } = decl;
        public int Ordinal { get; } = ordinal;
        public ClassLayout? Parent { get; set; }
        public List<ClassLayout> Children { get; } = [];
        public Dictionary<string, FieldLayout> Fields { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, MethodMember> Methods { get; } = new(StringComparer.Ordinal);
        public StaticType Type => StaticType.Class(Decl.CSharpName);

        public IEnumerable<ClassLayout> SelfAndDescendants() =>
            Children.SelectMany(static child => child.SelfAndDescendants()).Prepend(this);

        public IEnumerable<ClassLayout> SelfAndAncestors()
        {
            for (var current = this; current is not null; current = current.Parent) yield return current;
        }
    }

    private readonly Dictionary<ClassDecl, ClassLayout> _layouts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, ClassLayout> _layoutsByCSharpName = new(StringComparer.Ordinal);

    public static ClassGraphFacts AnalyzeClassGraph(IEnumerable<BlockStatement> programs)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        var extended = new HashSet<string>(StringComparer.Ordinal);
        var declaresEnum = false;
        foreach (var program in programs)
        {
            var classes = new List<ClassInit>();
            foreach (var statement in program.ImportStatements.Concat(program.OtherStatements))
            {
                CollectClassDeclarations(statement, classes);
                declaresEnum |= ContainsEnum(statement);
            }

            var own = classes.Select(static item => item.ClassName).ToHashSet(StringComparer.Ordinal);
            foreach (var item in classes)
            {
                if (!declared.Add(item.ClassName)) duplicates.Add(item.ClassName);
                foreach (var name in item.Syntax.BaseTypeReferences.Select(static reference => reference.Name)
                             .Append(item.Syntax.ParentClassName ?? string.Empty))
                {
                    var normalized = NormalizeBaseName(name);
                    if (!own.Contains(normalized)) extended.Add(normalized);
                }
            }
        }

        return new ClassGraphFacts(duplicates, extended, declaresEnum);
    }

    private static bool ContainsEnum(OldStatement statement) => statement switch
    {
        EnumInit => true,
        BlockStatement block => block.ImportStatements.Concat(block.OtherStatements).Any(ContainsEnum),
        ClassInit item => item.Body.ImportStatements.Concat(item.Body.OtherStatements).Any(ContainsEnum),
        _ => false
    };

    private void PlanClassLayouts()
    {
        if (!_typedLowering || _classFacts is null) return;
        var candidates = new Dictionary<ClassDecl, ClassLayout>(ReferenceEqualityComparer.Instance);
        for (var ordinal = 0; ordinal < _classOrder.Count; ordinal++)
        {
            if (IsSpecializableClass(_classOrder[ordinal]))
                candidates[_classOrder[ordinal]] = new ClassLayout(_classOrder[ordinal], ordinal);
        }

        var children = _classOrder.Where(static decl => decl.IsClass && decl.ParentName is not null)
            .Select(decl => (Child: decl, Parent: _classes.GetValueOrDefault(decl.ParentName!)))
            .Where(static pair => pair.Parent is not null).ToList();
        // 树内任一成员不可特化，则父子两侧都放弃，直到稳定。
        bool changed;
        do
        {
            changed = false;
            foreach (var (child, parent) in children)
            {
                if (candidates.ContainsKey(child) == candidates.ContainsKey(parent!)) continue;
                candidates.Remove(child);
                candidates.Remove(parent!);
                changed = true;
            }
        } while (changed);

        foreach (var (child, parent) in children)
        {
            if (!candidates.TryGetValue(child, out var layout)) continue;
            layout.Parent = candidates[parent!];
            layout.Parent.Children.Add(layout);
        }

        foreach (var (decl, layout) in candidates)
        {
            _layouts[decl] = layout;
            _layoutsByCSharpName[decl.CSharpName] = layout;
        }

        foreach (var root in _layouts.Values.Where(static layout => layout.Parent is null)) PlanFields(root);
    }

    private bool IsSpecializableClass(ClassDecl decl) =>
        decl is { Kind: ClassKind.Class, IsExternal: false, IsBusinessError: false, Mixins.Count: 0 } &&
        decl.InvariantContract is not { HasInvariants: true } && !decl.Node.Syntax.IsRecord &&
        decl.Node.Syntax.GenericParameters is not { Count: > 0 } &&
        string.Equals(decl.ModulePrefix, _modulePrefix, StringComparison.Ordinal) &&
        // 单个大写字母会被注解校验当作泛型形参跳过，不能保证槽位内容。
        !(decl.Name.Length == 1 && char.IsUpper(decl.Name[0])) &&
        !_classFacts!.DuplicateNames.Contains(decl.Name) &&
        !_classFacts.ExternallyExtendedNames.Contains(decl.Name) &&
        !TypeAliasRuntime.MayRequireValidation(decl.Name) &&
        _classes.TryGetValue(decl.Name, out var resolved) && ReferenceEquals(resolved, decl) &&
        (decl.ParentName is null or "LangObject" || _classes.ContainsKey(decl.ParentName));

    private void PlanFields(ClassLayout root)
    {
        var tree = root.SelfAndDescendants().ToList();
        var counts = tree.SelectMany(static layout => layout.Decl.Fields)
            .GroupBy(static field => field.Name, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Count(), StringComparer.Ordinal);
        foreach (var layout in tree)
        {
            foreach (var field in layout.Decl.Fields.Where(static field => !field.IsStatic))
            {
                // 子类重复声明同名字段时，动态访问落在子类槽位；这类字段不能直接访问。
                var unique = counts[field.Name] == 1;
                layout.Fields[field.Name] =
                    new FieldLayout(field, layout.Decl, unique ? FieldStorage(field) : StaticType.Object, unique);
            }
        }
    }

    private StaticType FieldStorage(ClassFieldDecl field)
    {
        if (field.Name.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            return StaticType.Object;
        var type = NativeAnnotationType(field.Annotation);
        // double 字段会保留写入的 int；声明了枚举的程序中 int 字段会保留枚举身份，二者都不能原生存储。
        if (type.Kind == StaticKind.Double || (type.Kind == StaticKind.Int && _classFacts!.DeclaresEnum))
            return StaticType.Object;
        return type.IsNative && IsProvableInitializer(field.Value, type) ? type : StaticType.Object;
    }

    /// <summary>注解对应的原生类型；别名、联合、可空标量与未特化的类返回 Object。</summary>
    private StaticType NativeAnnotationType(string? annotation)
    {
        if (!IsPlainScalarAnnotation(annotation)) return StaticType.Object;
        if (TryScalarClrType(annotation) is { } scalar) return StaticType.FromClr(scalar);
        return LayoutByName(annotation!.Trim())?.Type ?? StaticType.Object;
    }

    private ClassLayout? LayoutByName(string name) =>
        _classes.TryGetValue(name, out var decl) ? _layouts.GetValueOrDefault(decl) : null;

    private bool IsProvableInitializer(LangExpression value, StaticType type) => value switch
    {
        ScalarLiteralExpression { Kind: LiteralKind.Null } => type.Kind is StaticKind.String or StaticKind.Class,
        ScalarLiteralExpression literal => LiteralType(literal) == type,
        Operation { Left: null, Opera: LangTokenType.Minus, Right: ScalarLiteralExpression { Kind: LiteralKind.Int } }
            => type.Kind == StaticKind.Int,
        _ => type.Kind == StaticKind.Class && ExtractConstructorClass(value) is { } name &&
             LayoutByName(name) is { } created && IsAssignable(created.Type, type)
    };

    private bool IsAssignable(StaticType source, StaticType target) =>
        source.ClassName is not null && _layoutsByCSharpName.TryGetValue(source.ClassName, out var layout) &&
        layout.SelfAndAncestors().Any(ancestor => ancestor.Decl.CSharpName == target.ClassName);

    private void PlanMethodGroups(
        List<(FunctionDecl Decl, FunctionSignature Signature, Action<Action> InContext)> candidates)
    {
        foreach (var root in _layouts.Values.Where(static layout => layout.Parent is null))
        {
            var tree = root.SelfAndDescendants().ToList();
            var names = tree.SelectMany(static layout => layout.Decl.Methods)
                .Where(static method => !method.IsStatic).Select(static method => method.Name)
                .Distinct(StringComparer.Ordinal).ToList();
            foreach (var name in names)
            {
                var hasField = tree.Any(layout => layout.Decl.Fields.Any(field => field.Name == name));
                var overloaded = tree.Any(layout =>
                    layout.Decl.Methods.Count(method => method.Name == name) > 1);
                if (hasField || overloaded) continue;
                if (name == "init")
                {
                    // 构造只针对确切的类，不经虚分派，每个 init 独立成组。
                    foreach (var layout in tree.Where(static layout => DeclaresMethod(layout, "init")))
                        PlanMethodGroup([layout], name, candidates);
                    continue;
                }

                foreach (var top in tree.Where(layout => DeclaresMethod(layout, name) &&
                             !layout.SelfAndAncestors().Skip(1).Any(ancestor => DeclaresMethod(ancestor, name))))
                {
                    PlanMethodGroup([.. top.SelfAndDescendants().Where(layout => DeclaresMethod(layout, name))],
                        name, candidates);
                }
            }
        }
    }

    private static bool DeclaresMethod(ClassLayout layout, string name) =>
        layout.Decl.Methods.Any(method => !method.IsStatic && method.Name == name);

    private void PlanMethodGroup(IReadOnlyList<ClassLayout> layouts, string name,
        List<(FunctionDecl Decl, FunctionSignature Signature, Action<Action> InContext)> candidates)
    {
        var methods = layouts.Select(layout =>
            layout.Decl.Methods.Single(method => !method.IsStatic && method.Name == name)).ToList();
        if (methods.Select(MethodSignatureKey).Distinct(StringComparer.Ordinal).Count() != 1) return;
        var decls = methods.Select(InstanceMethodFunction).ToList();
        var virtualName = layouts.Count > 1
            ? CSharpIdentifierEscaper.Escape($"{_modulePrefix}__mV{layouts[0].Ordinal}_{name}")
            : null;
        var signatures = decls.Select((decl, index) => TryCreateSignature(decl, ImplName(layouts[index], name))).ToList();
        if (signatures.Any(static signature => signature is null) || !TryUnify(signatures!, out var shared))
        {
            foreach (var decl in decls) _signatures.Remove(decl);
            return;
        }

        for (var index = 0; index < layouts.Count; index++)
        {
            var (layout, method, decl) = (layouts[index], methods[index], decls[index]);
            _signatures[decl] = shared;
            layout.Methods[name] = new MethodMember(layout, method, decl, shared, ImplName(layout, name), virtualName,
                IsGroupRoot: index == 0);
            candidates.Add((decl, shared, body => InInstanceMethodContext(layout.Decl, method, body)));
        }
    }

    private string ImplName(ClassLayout layout, string name) =>
        CSharpIdentifierEscaper.Escape($"{_modulePrefix}__mI{layout.Ordinal}_{name}");

    /// <summary>覆盖方法必须共用同一 CLR 签名：形参取公共类型，返回类型不同则整组返回动态值。</summary>
    private static bool TryUnify(IReadOnlyList<FunctionSignature> signatures, out FunctionSignature shared)
    {
        shared = signatures[0];
        if (signatures.Count == 1) return true;
        var parameters = new List<CoreParameter>();
        for (var index = 0; index < shared.Parameters.Count; index++)
        {
            var types = signatures.Select(signature => signature.Parameters[index].Type).Distinct().ToList();
            if (types.Count > 1 && types.Any(static type => type.Kind is not (StaticKind.Class or StaticKind.Object)))
                return false;
            parameters.Add(new CoreParameter(types.Count == 1 ? types[0] : StaticType.Object,
                signatures.Any(signature => signature.Parameters[index].NeedsValidation)));
        }

        var returns = signatures.Select(static signature => signature.ReturnType).Distinct().ToList();
        shared = new FunctionSignature(shared.CoreName, parameters, returns.Count == 1 ? returns[0] : StaticType.Object);
        return true;
    }

    private static FunctionDecl InstanceMethodFunction(ClassMethodDecl method) => new(
        method.Name,
        method.CSharpMethodName,
        method.Syntax.Parameters,
        method.Syntax.Body,
        false,
        false,
        false,
        method.Position,
        method.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
        method.Syntax.Decorators,
        method.Syntax.ContractClauses,
        method.Syntax.GenericParameters,
        method.Syntax.Id?.AssumptionType);

    private static MethodMember? FindMethodMember(ClassLayout layout, string name)
    {
        foreach (var current in layout.SelfAndAncestors())
        {
            if (current.Methods.TryGetValue(name, out var member)) return member.IsRejected ? null : member;
            if (DeclaresMethod(current, name)) return null;
        }

        return null;
    }

    private static FieldLayout? FindFieldLayout(ClassLayout layout, string name)
    {
        foreach (var current in layout.SelfAndAncestors())
        {
            if (current.Fields.TryGetValue(name, out var field)) return field.IsUnique ? field : null;
        }

        return null;
    }

    /// <summary>类（含父类与 mixin）是否声明了 init 属性访问器，需要初始化守卫。</summary>
    private bool RequiresInitGuard(ClassDecl decl) => ClassChain(decl).Any(static item =>
        item.Methods.Any(static method =>
            method.Name.StartsWith(PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal)));

    private bool HasRequiredMembers(ClassDecl decl) => ClassChain(decl).Any(static item =>
        item.Fields.Any(static field =>
            field.Name.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal)));

    private IEnumerable<ClassDecl> ClassChain(ClassDecl decl)
    {
        for (var current = decl; current is not null;
             current = current.ParentName is null ? null : _classes.GetValueOrDefault(current.ParentName))
            yield return current;
    }
}
