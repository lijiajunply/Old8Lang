using static Old8Lang.Tests.Conformance.Combinatorial.Matrix.MatrixDefectRules;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>语法语境矩阵的根因，维度依次为 语法、语境。编号说明见 design.md §6。</summary>
internal static class SyntaxMatrixDefects
{
    // 只登记实测过的组合。默认档没有抽到的组合尚未运行，其缺陷由 extended 档首次运行后补充。
    public static readonly IReadOnlyList<MatrixDefectRule> Rules = [];

    public static ConformanceCase Apply(ConformanceCase caseDef, SyntaxSnippet snippet, SyntaxContext context) =>
        MatrixDefectRules.Apply(caseDef, Rules, snippet.FeatureId, context.Name);
}
