using Old8Lang.AST.Statement;

namespace Old8Lang.Runtime.Contracts;

/// <summary>规约谓词可用的标量类型。</summary>
public enum ContractScalarKind
{
    /// <summary>32 位有符号整数。</summary>
    Int,

    /// <summary>布尔值。</summary>
    Bool
}

/// <summary>规约谓词使用的只读标量快照值。</summary>
public readonly record struct ContractScalar(ContractScalarKind Kind, int IntValue, bool BoolValue)
{
    /// <summary>创建整数标量。</summary>
    public static ContractScalar FromInt(int value) => new(ContractScalarKind.Int, value, false);

    /// <summary>创建布尔标量。</summary>
    public static ContractScalar FromBool(bool value) => new(ContractScalarKind.Bool, 0, value);

    /// <summary>将标量显示为与源码一致的文字。</summary>
    public string ToSourceText() =>
        Kind == ContractScalarKind.Int ? IntValue.ToString() : (BoolValue ? "true" : "false");

    /// <summary>获取类型名（int / bool）。</summary>
    public string TypeName => Kind == ContractScalarKind.Int ? "int" : "bool";

    /// <summary>获取类型注解。</summary>
    public static ContractScalarKind? TryParseKind(string? annotation) =>
        annotation?.Trim() switch
        {
            "int" => ContractScalarKind.Int,
            "bool" => ContractScalarKind.Bool,
            _ => null
        };

    /// <summary>获取类型注解文本。</summary>
    public static string KindName(ContractScalarKind kind) => kind == ContractScalarKind.Int ? "int" : "bool";
}

/// <summary>规约谓词的只读规范化表示。</summary>
public abstract record ContractPredicate(SourcePosition Position);

/// <summary>int/bool 字面量。</summary>
public sealed record ContractLiteralPredicate(ContractScalar Value, SourcePosition Position) : ContractPredicate(Position);

/// <summary>对函数形参入口快照的引用。</summary>
public sealed record ContractParameterPredicate(
    int ParameterIndex,
    string ParameterName,
    ContractScalarKind ScalarKind,
    SourcePosition Position) : ContractPredicate(Position);

/// <summary>ensures 中的 result 返回值引用。</summary>
public sealed record ContractResultPredicate(ContractScalarKind ScalarKind, SourcePosition Position)
    : ContractPredicate(Position);

/// <summary>对本类私有标量字段的直接读取。</summary>
public sealed record ContractFieldPredicate(
    string FieldName,
    ContractScalarKind ScalarKind,
    SourcePosition Position) : ContractPredicate(Position);

/// <summary>ensures 中对入口快照字段的读取（<c>old(this.field)</c>）。</summary>
public sealed record ContractOldFieldPredicate(
    string FieldName,
    ContractScalarKind ScalarKind,
    SourcePosition Position) : ContractPredicate(Position);

/// <summary>规约谓词支持的受限整数算术运算。</summary>
public enum ContractArithmeticOperator
{
    Add,
    Subtract,
    Multiply,
    Negate
}

/// <summary>受限整数算术；溢出按该条规约失败处理。</summary>
public sealed record ContractArithmeticPredicate(
    ContractArithmeticOperator Operator,
    ContractPredicate Left,
    ContractPredicate? Right,
    SourcePosition Position) : ContractPredicate(Position);

/// <summary>布尔取反。</summary>
public sealed record ContractNotPredicate(ContractPredicate Operand, SourcePosition Position)
    : ContractPredicate(Position);

/// <summary>短路逻辑与。</summary>
public sealed record ContractAndPredicate(ContractPredicate Left, ContractPredicate Right, SourcePosition Position)
    : ContractPredicate(Position);

/// <summary>短路逻辑或。</summary>
public sealed record ContractOrPredicate(ContractPredicate Left, ContractPredicate Right, SourcePosition Position)
    : ContractPredicate(Position);

/// <summary>规约谓词允许的比较操作。</summary>
public enum ContractComparisonOperator
{
    /// <summary>==</summary>
    Equal,

    /// <summary>!=</summary>
    NotEqual,

    /// <summary>&gt;</summary>
    Greater,

    /// <summary>&lt;</summary>
    Less,

    /// <summary>&gt;=</summary>
    GreaterEqual,

    /// <summary>&lt;=</summary>
    LessEqual
}

/// <summary>相等/不等（同型）或整数大小比较。</summary>
public sealed record ContractComparisonPredicate(
    ContractComparisonOperator Operator,
    ContractPredicate Left,
    ContractPredicate Right,
    SourcePosition Position) : ContractPredicate(Position);

/// <summary>函数形参的规约元数据。</summary>
public sealed record ContractParameterInfo(string Name, ContractScalarKind Kind, int Index);

/// <summary>已绑定的单条规约子句。</summary>
public sealed class BoundContractClause
{
    /// <summary>子句种类。</summary>
    public required ContractClauseKind Kind { get; init; }

    /// <summary>同种类子句内的 1 起始序号。</summary>
    public required int KindIndex { get; init; }

    /// <summary>声明内所有子句的 1 起始序号。</summary>
    public required int OverallIndex { get; init; }

    /// <summary>绑定后的谓词树。</summary>
    public required ContractPredicate Predicate { get; init; }

    /// <summary>子句关键字位置（错误主位置）。</summary>
    public required SourcePosition Position { get; init; }

    /// <summary>子句右花括号结束位置。</summary>
    public required SourcePosition EndPosition { get; init; }

    /// <summary>供人阅读的谓词源码文本。</summary>
    public required string Text { get; init; }
}

/// <summary>已绑定的函数规约（requires + ensures）。</summary>
public sealed class BoundFunctionContract
{
    /// <summary>函数名（类方法为方法名）。</summary>
    public required string FunctionName { get; init; }

    /// <summary>限定名（顶层函数为函数名，方法为 Class.method）。</summary>
    public required string QualifiedName { get; init; }

    /// <summary>返回类型文本（int / bool）。</summary>
    public required string ReturnType { get; init; }

    /// <summary>返回值标量类型。</summary>
    public required ContractScalarKind ReturnKind { get; init; }

    /// <summary>形参信息（仅声明形参，不含隐式 this）。</summary>
    public required IReadOnlyList<ContractParameterInfo> Parameters { get; init; }

    /// <summary>声明顺序的全部子句（requires 在 ensures 前）。</summary>
    public required IReadOnlyList<BoundContractClause> Clauses { get; init; }

    /// <summary>谓词实际引用的形参索引（升序去重）。</summary>
    public required IReadOnlyList<int> UsedParameterIndices { get; init; }

    /// <summary>ensures 中 old(this.field) 引用的字段及其标量类型（按声明读取顺序）。</summary>
    public IReadOnlyDictionary<string, ContractScalarKind> OldFieldKinds { get; init; } =
        new Dictionary<string, ContractScalarKind>(StringComparer.Ordinal);

    /// <summary>是否为实例方法（运行期形参前存在隐式 this 槽位）。</summary>
    public bool HasImplicitThis { get; init; }

    /// <summary>所属类名（顶层函数为 null）。</summary>
    public string? OwnerClassName { get; init; }

    /// <summary>是否为构造函数 init。</summary>
    public bool IsConstructor { get; init; }

    /// <summary>是否具有可供 result 引用的返回值（构造/void 函数为 false）。</summary>
    public bool HasResultValue { get; init; } = true;

    /// <summary>函数声明位置。</summary>
    public SourcePosition DeclarationPosition { get; init; }

    /// <summary>前置条件子句。</summary>
    public IEnumerable<BoundContractClause> RequiresClauses =>
        Clauses.Where(c => c.Kind == ContractClauseKind.Requires);

    /// <summary>后置条件子句。</summary>
    public IEnumerable<BoundContractClause> EnsuresClauses =>
        Clauses.Where(c => c.Kind == ContractClauseKind.Ensures);

    /// <summary>是否存在前置条件。</summary>
    public bool HasRequires => Clauses.Any(c => c.Kind == ContractClauseKind.Requires);

    /// <summary>是否存在后置条件。</summary>
    public bool HasEnsures => Clauses.Any(c => c.Kind == ContractClauseKind.Ensures);
}

/// <summary>已绑定的类型不变量契约。</summary>
public sealed class BoundClassContract
{
    /// <summary>类名。</summary>
    public required string ClassName { get; init; }

    /// <summary>限定类型名（即类名）。</summary>
    public string QualifiedName => ClassName;

    /// <summary>按声明顺序的不变量子句。</summary>
    public required IReadOnlyList<BoundContractClause> Invariants { get; init; }

    /// <summary>被不变量引用的私有标量字段及其类型。</summary>
    public required IReadOnlyDictionary<string, ContractScalarKind> FieldKinds { get; init; }

    /// <summary>类声明位置。</summary>
    public SourcePosition DeclarationPosition { get; init; }

    /// <summary>是否存在不变量子句。</summary>
    public bool HasInvariants => Invariants.Count > 0;
}
