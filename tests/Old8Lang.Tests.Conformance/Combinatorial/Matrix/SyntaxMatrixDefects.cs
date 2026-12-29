using static Old8Lang.Tests.Conformance.Combinatorial.Matrix.MatrixDefectRules;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>语法语境矩阵的根因，维度依次为 语法、语境。编号说明见 design.md §6。</summary>
internal static class SyntaxMatrixDefects
{
    // 只登记实测过的组合。默认档没有抽到的组合尚未运行，其缺陷由 extended 档首次运行后补充。
    public static readonly IReadOnlyList<MatrixDefectRule> Rules =
    [
        new("CMD-073", ByInterpreter, "SYN-ERR-002", "generator"),
        new("CMD-004", ByInterpreter, "SYN-ERR-002", "*"),
        new("CMD-005", ByInterpreter, "SYN-ERR-003", "generator"),
        new("CMD-077", ByInterpreter, "SYN-MOD-007",
            "function,method,static_method,nested_closure,comprehension,generator,async_function,defer,default_argument,module"),
        new("CMD-078", ByInterpreter, "SYN-FN-006", "generator"),
        new("CMD-079", ByInterpreter, "SYN-MOD-002", "module"),
        new("CMD-111", ByInterpreter, "SYN-ERR-004", "module"),
        new("CMD-111", ByInterpreter, "SYN-ERR-005", "module"),
        new("CMD-112", ByInterpreter, "SYN-ERR-006", "generator"),
        new("CMD-113", ByInterpreter, "SYN-MOD-005", "async_function"),
        new("CMD-115", ByInterpreter, "SYN-LEX-008", "module"),

        new("CMD-005", ByIl, "SYN-ERR-003", "generator"),
        new("CMD-075", ByIl, "SYN-FN-002", "finally"),
        new("CMD-108", ByIl, "SYN-CTL-002", "defer,method,static_method"),
        new("CMD-109", ByIl, "SYN-CTL-007", "finally"),
        new("CMD-110", ByIl, "SYN-ERR-001", "finally"),
        new("CMD-115", ByIl, "SYN-LEX-008", "module"),

        new("CMD-083", ByVm, "SYN-ERR-002", "module"),
        new("CMD-080", ByVm, "SYN-FN-005", "method,static_method"),
        new("CMD-081", ByVm, "SYN-FN-006", "async_function"),
        new("CMD-079", ByVm, "SYN-MOD-002", "module"),
        new("CMD-082", ByVm, "SYN-PAT-006", "module"),
        new("CMD-082", ByVm, "SYN-ERR-005", "module"),
        new("CMD-114", ByVm, "SYN-PAT-005", "comprehension"),
        new("CMD-115", ByVm, "SYN-LEX-008", "module"),
        new("CMD-084", ByRoundTrip, "SYN-MOD-002", "*")
    ];

    public static ConformanceCase Apply(ConformanceCase caseDef, SyntaxSnippet snippet, SyntaxContext context) =>
        MatrixDefectRules.Apply(caseDef, Rules, snippet.FeatureId, context.Name);
}
