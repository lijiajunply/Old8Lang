using Old8Lang.AST.Expression;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 类头继承语法形式。
/// </summary>
public enum ClassInheritanceSyntaxKind
{
    /// <summary>关键字形式（或无继承）：extends / implements / with。</summary>
    Keyword = 0,

    /// <summary>冒号列表形式：class A : Base, I, M。</summary>
    Colon = 1
}

/// <summary>
/// 冒号继承列表中的未分类类型引用（Parser 阶段不判定 class / interface / mixin）。
/// </summary>
public sealed record BaseTypeReference(
    string Name,
    List<string>? GenericTypeArguments,
    SourcePosition Position);

/// <summary>
/// record 主构造参数（同时生成公开只读属性和构造顺序）。声明语法保留在 Syntax，绑定阶段共享给各后端。
/// </summary>
public sealed record RecordFieldSyntax(
    string Name,
    string Type,
    SourcePosition Position,
    LangExpression? DefaultValue = null)
{
    /// <summary>字段类型文本；模块别名改写为内部限定键时同步更新。</summary>
    public string Type { get; internal set; } = Type;
}

/// <summary>联合类型标签负载字段。</summary>
public sealed record UnionTagFieldSyntax(
    string Name,
    string Type,
    SourcePosition Position)
{
    /// <summary>负载类型文本；模块别名改写为内部限定键时同步更新。</summary>
    public string Type { get; internal set; } = Type;
}

/// <summary>联合类型标签：无负载为值，有负载为构造器。</summary>
public sealed record UnionTagSyntax(
    string Name,
    IReadOnlyList<UnionTagFieldSyntax> Fields,
    SourcePosition Position)
{
    public bool HasPayload => Fields.Count > 0;
}

/// <summary>
/// 类/接口/混入声明的纯语法模型。
/// </summary>
/// <remarks>
/// 运行时 <c>TypeTemplate</c> 由 Runtime 工厂按需创建，并从 <see cref="Body"/> 收集成员。
/// </remarks>
public sealed class ClassSyntax(
    string className,
    BlockStatement body,
    string? parentClassName = null,
    bool isMixin = false,
    List<string>? mixinNames = null,
    List<string>? implementsNames = null,
    bool isInterface = false,
    bool isAbstract = false,
    List<GenericParameter>? genericParameters = null,
    List<string>? parentGenericTypeParameters = null,
    DocCommentInfo? docComment = null,
    SourcePosition position = default,
    SourcePosition namePosition = default,
    List<BaseTypeReference>? baseTypeReferences = null,
    ClassInheritanceSyntaxKind inheritanceSyntaxKind = ClassInheritanceSyntaxKind.Keyword,
    List<RecordFieldSyntax>? recordFields = null,
    bool isRecord = false,
    List<UnionTagSyntax>? unionTags = null,
    bool isUnion = false,
    IReadOnlyList<ContractClauseSyntax>? invariants = null) : IOldLangTree
{
    /// <summary>类名。</summary>
    public string ClassName { get; } = className;

    /// <summary>类名标识符的源码位置（未提供时回退到声明起始位置）。</summary>
    public SourcePosition NamePosition { get; } = namePosition.Line > 0 ? namePosition : position;

    /// <summary>类体（字段、方法、嵌套类等声明）。</summary>
    public BlockStatement Body { get; } = body;

    /// <summary>父类名。</summary>
    public string? ParentClassName { get; } = parentClassName;

    /// <summary>是否为 mixin。</summary>
    public bool IsMixin { get; } = isMixin;

    /// <summary>混入的类名列表。</summary>
    public List<string> MixinNames { get; } = mixinNames ?? [];

    /// <summary>实现的接口名列表（接口声明时为父接口）。</summary>
    public List<string> ImplementsNames { get; } = implementsNames ?? [];

    /// <summary>冒号继承列表中的未分类类型引用（保留源码顺序与位置）。</summary>
    public List<BaseTypeReference> BaseTypeReferences { get; } = baseTypeReferences ?? [];

    /// <summary>类头继承语法形式。</summary>
    public ClassInheritanceSyntaxKind InheritanceSyntaxKind { get; } = inheritanceSyntaxKind;

    /// <summary>是否使用冒号继承列表语法。</summary>
    public bool UsesColonInheritance => InheritanceSyntaxKind == ClassInheritanceSyntaxKind.Colon;

    /// <summary>是否为接口。</summary>
    public bool IsInterface { get; } = isInterface;

    /// <summary>是否为抽象类。</summary>
    public bool IsAbstract { get; } = isAbstract;

    /// <summary>泛型参数与约束。</summary>
    public List<GenericParameter>? GenericParameters { get; } = genericParameters;

    /// <summary>父类的泛型实参。</summary>
    public List<string>? ParentGenericTypeParameters { get; } = parentGenericTypeParameters;

    /// <summary>结构化文档注释。</summary>
    public DocCommentInfo? DocComment { get; } = docComment;

    /// <summary>是否为 record 声明。</summary>
    public bool IsRecord { get; } = isRecord;

    /// <summary>record 主字段（按声明顺序）。</summary>
    public List<RecordFieldSyntax> RecordFields { get; } = recordFields ?? [];

    /// <summary>是否为可辨识联合类型声明。</summary>
    public bool IsUnion { get; } = isUnion;

    /// <summary>联合类型的封闭标签集合（按声明顺序）。</summary>
    public List<UnionTagSyntax> UnionTags { get; } = unionTags ?? [];

    /// <summary>按源码顺序保存的类型不变量子句。</summary>
    public IReadOnlyList<ContractClauseSyntax> Invariants { get; } = invariants ?? [];

    public SourcePosition Position { get; } = position;

    public TResult Accept<TResult>(Visitor.IVisitor<TResult> visitor) =>
        throw new NotSupportedException("ClassSyntax 是类声明的内部语法模型，不支持 Visitor 访问");

    public override string ToString()
    {
        if (IsUnion)
            return $"union {ClassName} {{ {string.Join(" ", UnionTags.Select(t => t.HasPayload ? $"{t.Name}({string.Join(", ", t.Fields.Select(f => $"{f.Name}:{f.Type}"))})" : t.Name))} }}";
        if (IsRecord)
            return $"record {ClassName}({string.Join(", ", RecordFields.Select(f => $"{f.Name}:{f.Type}"))}) {{ ... }}";
        var prefix = IsInterface ? "interface" : IsMixin ? "mixin" : IsAbstract ? "abstract class" : "class";
        return $"{prefix} {ClassName} {{ ... }}";
    }
}
