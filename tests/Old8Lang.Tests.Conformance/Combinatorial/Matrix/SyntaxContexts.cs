namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>语境的性质，决定带限制的片段能否放入，以及由谁提供外层函数。</summary>
internal enum ContextShape
{
    /// <summary>语句块，本身不是函数；有限制的片段需要外层函数。</summary>
    Block,

    /// <summary>具名函数或方法，可以声明返回类型。</summary>
    Function,

    /// <summary>异步函数。</summary>
    AsyncFunction,

    /// <summary>lambda 与由包装代码声明的函数，不能改写返回类型。</summary>
    OtherFunction,

    /// <summary>由包装代码声明的同步 helper，可以显式声明返回类型。</summary>
    ResultHelper,

    /// <summary>生成器。</summary>
    Generator,

    /// <summary>延迟块：不是函数，也不能再改变外层函数的控制流。</summary>
    Deferred
}

/// <summary>一种语境：把片段放进去，并给出包装代码自身的输出。</summary>
/// <param name="Name">语境名，用于用例编号。</param>
/// <param name="Shape">语境性质。</param>
/// <param name="Wrap">包装函数，参数为缩进后的语句体与函数签名后缀。</param>
/// <param name="Before">片段之前的输出。</param>
/// <param name="After">片段之后的输出。</param>
internal sealed record SyntaxContext(
    string Name, ContextShape Shape, Func<string, string, string> Wrap, string Before = "", string After = "")
{
    /// <summary>包装代码需要的顶层声明。</summary>
    public string Prelude { get; init; } = "";

    /// <summary>片段与声明放进被导入的模块，入口只导入并调用。</summary>
    public bool InModule { get; init; }

    /// <summary>语法规定此语境禁止 Result 后缀传播（清理块），仍保留真实语境生成负例。</summary>
    public bool ForbidsResultPropagation { get; init; }
}

internal static class SyntaxContexts
{
    public static IReadOnlyList<SyntaxContext> All { get; } =
    [
        new("top", ContextShape.Block, (body, _) => Outdent(body)),
        new("function", ContextShape.Function, (body, type) => $"func ctxRun(){type} {{\n{body}\n}}\nctxRun()"),
        new("method", ContextShape.Function,
            (body, type) => $"class CtxHost {{\n    func run(){type} {{\n{Indent(body)}\n    }}\n}}\nctxHost <- CtxHost()\nctxHost.run()"),
        new("static_method", ContextShape.Function,
            (body, type) => $"class CtxHost {{\n    static func run(){type} {{\n{Indent(body)}\n    }}\n}}\nCtxHost.run()"),
        new("lambda", ContextShape.OtherFunction, (body, _) => $"ctxRun <- () -> {{\n{body}\n}}\nctxRun()"),
        new("nested_closure", ContextShape.OtherFunction,
            (body, _) => $"func ctxOuter() {{\n    ctxInner <- () -> {{\n        ctxDeep <- () -> {{\n{Indent(Indent(body))}\n        }}\n        ctxDeep()\n    }}\n    ctxInner()\n}}\nctxOuter()"),
        new("loop", ContextShape.Block, (body, _) => $"for ctxItem in [1] {{\n{body}\n}}"),
        new("comprehension", ContextShape.ResultHelper,
            (body, type) => type.Length == 0
                ? $"func ctxRun() {{\n{body}\n    return 1\n}}\nctxItems <- [ctxRun() for ctxItem in [1]]\nPrintLine(ctxItems.Count())"
                : $"func ctxRun(){type} {{\n{body}\n    return Result<int, string>.Ok(1)\n}}\nctxItems <- [ctxRun().GetOrNull() for ctxItem in [1]]\nPrintLine(ctxItems.Count())", After: "1"),
        new("generator", ContextShape.Generator,
            (body, _) => $"func ctxRun() {{\n{body}\n    yield 1\n}}\nfor ctxItem in ctxRun() {{\n    PrintLine(\"item\")\n}}", After: "item"),
        new("async_function", ContextShape.AsyncFunction, (body, _) => $"async func ctxRun() {{\n{body}\n}}\nawait ctxRun()"),
        new("try", ContextShape.Block, (body, _) => $"try {{\n{body}\n}} catch ctxError {{\n    PrintLine(\"unexpected\")\n}}"),
        new("finally", ContextShape.Block, (body, _) => $"try {{\n    PrintLine(\"try\")\n}} finally {{\n{body}\n}}", Before: "try")
        {
            ForbidsResultPropagation = true
        },
        new("defer", ContextShape.Deferred,
            (body, _) => $"func ctxRun() {{\n    defer {{\n{Indent(body)}\n    }}\n    PrintLine(\"body\")\n}}\nctxRun()", Before: "body"),
        new("using", ContextShape.Block, (body, _) => $"using ctxResource <- CtxResource() {{\n{body}\n}}")
        {
            Prelude = "class CtxResource {\n    func dispose() { }\n}"
        },
        new("switch_branch", ContextShape.Block, (body, _) => $"switch 1 {{\n    case 1 {{\n{Indent(body)}\n    }}\n}}"),
        new("default_argument", ContextShape.ResultHelper,
            (body, type) => type.Length == 0
                ? $"func ctxRun() {{\n{body}\n    return 1\n}}\nfunc ctxUse(value <- ctxRun()) {{\n    return value\n}}\nPrintLine(ctxUse())"
                : $"func ctxRun(){type} {{\n{body}\n    return Result<int, string>.Ok(1)\n}}\nfunc ctxUse(value <- ctxRun()) {{\n    return value\n}}\nPrintLine(ctxUse().GetOrNull())", After: "1"),
        new("module", ContextShape.Function, (body, type) => $"func ctxRun(){type} {{\n{body}\n}}") { InModule = true }
    ];

    public static string Indent(string text) => string.Join('\n',
        text.Split('\n').Select(line => line.Length == 0 ? line : "    " + line));

    private static string Outdent(string text) => string.Join('\n',
        text.Split('\n').Select(line => line.StartsWith("    ", StringComparison.Ordinal) ? line[4..] : line));
}
