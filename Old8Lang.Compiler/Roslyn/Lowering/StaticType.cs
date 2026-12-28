using Old8Lang.AST.Expression;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Lowering;

/// <summary>降级时可证明的静态类型种类；<see cref="Object"/> 表示只知道是动态值。</summary>
internal enum StaticKind
{
    Object,
    Null,
    Int,
    Double,
    Bool,
    Char,
    String,
    Class
}

/// <summary>
/// 生成代码中一个表达式的静态类型。字符串与类都可能为 <c>null</c>；
/// 类类型以生成的 C# 类名标识。
/// </summary>
internal readonly record struct StaticType(StaticKind Kind, string? ClassName = null)
{
    public static readonly StaticType Object = new(StaticKind.Object);
    public static readonly StaticType Null = new(StaticKind.Null);
    public static readonly StaticType Int = new(StaticKind.Int);
    public static readonly StaticType Double = new(StaticKind.Double);
    public static readonly StaticType Bool = new(StaticKind.Bool);
    public static readonly StaticType Char = new(StaticKind.Char);
    public static readonly StaticType String = new(StaticKind.String);

    public static StaticType FromLiteral(ScalarLiteralExpression literal) => literal.Kind switch
    {
        LiteralKind.Int => StaticType.Int,
        LiteralKind.Double => StaticType.Double,
        LiteralKind.Bool => StaticType.Bool,
        LiteralKind.String or LiteralKind.RawString => StaticType.String,
        LiteralKind.Char => StaticType.Char,
        LiteralKind.Null => StaticType.Null,
        _ => StaticType.Object
    };

    public static StaticType Arithmetic(LangTokenType op, StaticType left, StaticType right)
    {
        if (op == LangTokenType.Plus && left == String && right == String) return String;
        if (!left.IsNumeric || !right.IsNumeric) return Object;
        if (op == LangTokenType.Percent) return left == Int && right == Int ? Int : Object;
        return left == Int && right == Int ? Int : Double;
    }

    public static StaticType Class(string csharpName) => new(StaticKind.Class, csharpName);

    public bool IsObject => Kind == StaticKind.Object;
    public bool IsNumeric => Kind is StaticKind.Int or StaticKind.Double;
    public bool IsScalar => Kind is StaticKind.Int or StaticKind.Double or StaticKind.Bool or StaticKind.Char
        or StaticKind.String;

    /// <summary>可作为槽位、字段、形参或返回值的原生类型。</summary>
    public bool IsNative => IsScalar || Kind == StaticKind.Class;

    /// <summary>槽位、参数与返回值使用的 C# 类型文本。</summary>
    public string ClrText => Kind switch
    {
        StaticKind.Int => "int",
        StaticKind.Double => "double",
        StaticKind.Bool => "bool",
        StaticKind.Char => "char",
        StaticKind.String => "string?",
        StaticKind.Class => ClassName + "?",
        _ => "object?"
    };

    /// <summary>把既有槽位规划使用的 CLR 关键字映射为静态类型。</summary>
    public static StaticType FromClr(string? clrType) => clrType switch
    {
        "int" => Int,
        "double" => Double,
        "bool" => Bool,
        "char" => Char,
        "string" => String,
        _ => Object
    };
}

/// <summary>一次降级的结果：C# 表达式文本及其静态类型。</summary>
internal readonly record struct Lowered(string Code, StaticType Type);

/// <summary>
/// 降级上下文。<paramref name="NativeDouble"/>：沿用纯标量槽位的浮点加法规则，不检查 NaN。
/// </summary>
internal readonly record struct LowerContext(bool NativeDouble = false);
