namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>类型约束：类型写法、初始值、合法新值与非法值。</summary>
/// <param name="Name">约束名，用于用例编号。</param>
/// <param name="Scenario">对应的语法条目；合法写入计入其 normal。</param>
/// <param name="Prelude">类型声明。</param>
/// <param name="Type">注解写法。</param>
/// <param name="Initial">初始值。</param>
/// <param name="Good">合法新值。</param>
/// <param name="Bad">非法值。</param>
/// <param name="InitialText">初始值的打印结果。</param>
/// <param name="GoodText">合法新值的打印结果。</param>
internal sealed record TypeConstraint(
    string Name, string Scenario, string Prelude, string Type,
    string Initial, string Good, string Bad, string InitialText, string GoodText)
{
    /// <summary>打印时读取的成员；强类型别名和用户类不能直接比较文本。</summary>
    public string Member { get; init; } = "";

    /// <summary>复合赋值 <c>+&lt;-</c> 的合法操作数、结果与非法操作数；为 null 表示不适用。</summary>
    public (string Good, string GoodText, string? Bad)? Compound { get; init; }

    /// <summary>自增的合法初值、结果与越界初值；为 null 表示不适用。</summary>
    public (string From, string Text, string? BadFrom)? Increment { get; init; }

    /// <summary>声明处的非法值若为集合字面量，IL 在编译期按注解拒绝（见 MODE_SUPPORT 报错阶段不同）。</summary>
    public bool IlCompileRejectsLiteralDeclaration { get; init; }

    public string Print(string expression) => $"PrintLine({expression}{Member})";
}

/// <summary>写入点模板。非法写入的行号由 <see cref="MatrixProgram.WriteMarker"/> 所在行得出。</summary>
/// <param name="Name">写入点名，用于用例编号。</param>
/// <param name="Setup">写入前的代码。</param>
/// <param name="Write">写入语句；参数为写入的值。</param>
/// <param name="Read">读取目标的表达式；写入被拒绝后没有目标可读时为 null。</param>
internal sealed record WritePoint(
    string Name, Func<TypeConstraint, string> Setup, Func<TypeConstraint, string, string> Write, string? Read)
{
    /// <summary>合法写入后读取结果的表达式；默认同 <see cref="Read"/>。</summary>
    public string Result { get; init; } = Read ?? "r";

    /// <summary>非法值的报错行不是写入语句，而是其中另一行时，由模板自行放置标记。</summary>
    public bool MarksOwnLine { get; init; }

    /// <summary>书面语义没有规定报错行的写入点，不生成行号用例。</summary>
    public string? NoLineReason { get; init; }
}

internal static class TypeConstraintDomain
{
    public static readonly IReadOnlyList<TypeConstraint> Constraints =
    [
        new("int", "SYN-MOD-005", "", "int", "1", "2", "\"x\"", "1", "2")
        {
            Compound = ("1", "2", "\"x\""), Increment = ("1", "2", null)
        },
        new("string", "SYN-MOD-005", "", "string", "\"a\"", "\"b\"", "5", "a", "b")
        {
            // 字符串加任何值仍是字符串，没有非法操作数。
            Compound = ("\"b\"", "ab", null)
        },
        new("nullable", "SYN-MOD-005", "", "int?", "1", "null", "\"x\"", "1", "null")
        {
            Compound = ("1", "2", "\"x\""), Increment = ("1", "2", null)
        },
        new("union", "SYN-MOD-005", "", "int | string", "1", "\"b\"", "true", "1", "b")
        {
            Compound = ("1", "2", "0.5"), Increment = ("1", "2", null)
        },
        new("list", "SYN-MOD-005", "", "list<int>", "{1}", "{2}", "{\"x\"}", "[1]", "[2]")
        {
            Compound = ("{2}", "[1, 2]", "{\"x\"}"),
            IlCompileRejectsLiteralDeclaration = true
        },
        new("refined", "SYN-MOD-012", "type Age <- int where 0 <= value <= 150", "Age", "1", "2", "200", "1", "2")
        {
            Compound = ("1", "2", "500"), Increment = ("149", "150", "150")
        },
        new("literal", "SYN-MOD-010", "type State <- \"on\" | \"off\"", "State", "\"on\"", "\"off\"", "\"broken\"", "on", "off")
        {
            Compound = ("\"\"", "on", "\"x\"")
        },
        new("distinct", "SYN-MOD-009", "distinct OrderId <- int", "OrderId", "OrderId(1)", "OrderId(2)", "5", "1", "2")
        {
            Member = ".Value"
        },
        new("class", "SYN-MOD-005", "class User {\n    n:int <- 0\n    func init(n:int) { this.n <- n }\n}",
            "User", "User(1)", "User(2)", "5", "1", "2") { Member = ".n" }
    ];

    public static readonly IReadOnlyList<WritePoint> Points =
    [
        new("declaration", _ => "", (c, v) => $"x:{c.Type} <- {v}", null) { Result = "x" },
        new("reassign", c => $"x:{c.Type} <- {c.Initial}", (_, v) => $"x <- {v}", "x"),
        new("parameter", c => $"func f(p:{c.Type}) {{\n    return p\n}}", (_, v) => $"r <- f({v})", null),
        new("lambda", c => $"f <- (p:{c.Type}) -> p", (_, v) => $"r <- f({v})", null),
        new("dynamic_call", c => $"func f(p:{c.Type}) {{\n    return p\n}}\nfunc apply(fn, v) {{\n    return fn(v) {MatrixProgram.WriteMarker}\n}}",
            (_, v) => $"r <- apply(f, {v})", null) { MarksOwnLine = true },
        new("default_value", _ => "", (c, v) => $"func f(p:{c.Type} <- {v}) {{\n    return p\n}}\nr <- f()", null)
        {
            NoLineReason = "默认值不符合注解时，书面语义没有规定报声明行还是调用行"
        },
        new("return_value", _ => "", (c, v) => $"func f():{c.Type} {{\n    return {v} {MatrixProgram.WriteMarker}\n}}\nr <- f()", null)
        {
            MarksOwnLine = true
        },
        new("field", c => $"class C {{\n    v:{c.Type}\n    func init() {{ this.v <- {c.Initial} }}\n}}\nc <- C()",
            (_, v) => $"c.v <- {v}", "c.v"),
        new("static_field", c => $"class C {{\n    static v:{c.Type} <- {c.Initial}\n}}", (_, v) => $"C.v <- {v}", "C.v"),
        new("property", c => $"class C {{\n    public v:{c.Type} {{ get; set; }}\n}}\nc <- C()\nc.v <- {c.Initial}",
            (_, v) => $"c.v <- {v}", "c.v"),
        new("tuple_destructure", c => $"x:{c.Type} <- {c.Initial}\ny:int <- 0", (_, v) => $"(x, y) <- ({v}, 1)", "x"),
        new("array_destructure", c => $"x:{c.Type} <- {c.Initial}\ny:int <- 0", (_, v) => $"[x, y] <- [{v}, 1]", "x"),
        new("object_destructure", c => $"class H {{\n    a\n    func init(a) {{ this.a <- a }}\n}}\nx:{c.Type} <- {c.Initial}",
            (_, v) => $"{{a: x}} <- H({v})", "x"),
        new("element", c => $"xs:list<{c.Type}> <- {{{c.Initial}}}", (_, v) => $"xs[0] <- {v}", "xs[0]"),
        new("closure", c => $"x:{c.Type} <- {c.Initial}", (_, v) => $"g <- () -> {{ x <- {v} }}\ng()", "x")
        {
            NoLineReason = "写入与调用的行号由 lambda 行号缺陷（CMD-037）单独约束"
        },
        new("async_parameter", c => $"async func f(p:{c.Type}) {{\n    return p\n}}", (_, v) => $"r <- await f({v})", null),
        new("generator_parameter", c => $"func f(p:{c.Type}) {{\n    yield p\n}}\nr <- null",
            (_, v) => $"for item in f({v}) {{ r <- item }}", null)
    ];
}
