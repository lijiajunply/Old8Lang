using static Old8Lang.Tests.Conformance.Combinatorial.Matrix.MatrixDefectRules;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>类型约束矩阵的根因，维度依次为 种类、写入点、约束。编号说明见 design.md §6。</summary>
internal static class TypeMatrixDefects
{
    private const string Rejects = "Rejected,Line";
    private const string Aliases = "refined,literal,distinct";
    private const string Destructures = "tuple_destructure,array_destructure,object_destructure";

    public static readonly IReadOnlyList<MatrixDefectRule> Rules = [];

    public static ConformanceCase Apply(ConformanceCase caseDef) => MatrixDefectRules.Apply(caseDef, Rules, Tuple(caseDef));

    /// <summary>由编号 <c>MTX-写入点-约束-种类首字母</c> 还原维度。</summary>
    public static string[] Tuple(ConformanceCase caseDef)
    {
        var parts = caseDef.CaseId.Split('-');
        return [Enum.GetValues<WriteKind>().Single(kind => kind.ToString()[0] == parts[3][0]).ToString(), parts[1], parts[2]];
    }
}
