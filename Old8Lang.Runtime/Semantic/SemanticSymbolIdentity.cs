namespace Old8Lang.Semantic;

/// <summary>
/// 3.0 只读语义模型的共享声明身份格式：定义 URI + 位置 + 种类 + 名称。
/// Stage 3 分析器与 LSP 绑定解析器必须共用同一格式，避免出现第二套身份。
/// </summary>
public static class SemanticSymbolIdentity
{
    public static string Build(string uri, int line, int column, string kind, string name) =>
        $"{uri}|{line}:{column}|{kind}|{name}";
}
