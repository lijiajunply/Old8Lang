using static Old8Lang.Tests.Conformance.Combinatorial.Matrix.MatrixDefectRules;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>类型约束矩阵的根因，维度依次为 种类、写入点、约束。编号说明见 design.md §6。</summary>
internal static class TypeMatrixDefects
{
    private const string Rejects = "Rejected,Line";
    private const string Aliases = "refined,literal,distinct";
    private const string Destructures = "tuple_destructure,array_destructure,object_destructure";

    public static readonly IReadOnlyList<MatrixDefectRule> Rules =
    [
        // 解释器
        new("CMD-007", ByInterpreter, Rejects, "return_value", "string"),
        new("CMD-011", ByInterpreter, Rejects, "static_field", "!" + Aliases),
        new("CMD-013", ByInterpreter, Rejects, $"reassign,field,closure,compound,{Destructures}", "list"),
        new("CMD-065", ByInterpreter, Rejects, "compound", "union"),
        new("CMD-066", ByInterpreter, Rejects, "async_parameter", "!" + Aliases),
        new("CMD-067", ByInterpreter, Rejects, "default_value", "!" + Aliases),
        new("CMD-068", ByInterpreter, Rejects, "element", "string,union,list,refined,literal"),
        new("CMD-069", ByInterpreter, "Valid", "element", "nullable,union"),
        new("CMD-038", ByInterpreter, "Line", "array_destructure,object_destructure,field", "!list"),
        new("CMD-038", ByInterpreter, "Line", "element", "int,nullable,distinct,class"),
        new("CMD-038", ByInterpreter, "Line", "async_parameter", Aliases),

        // IL
        new("CMD-007", ByIl, Rejects, "return_value", "string"),
        new("CMD-011", ByIl, Rejects, "static_field", "!" + Aliases),
        new("CMD-003", ByIl, Rejects, "tuple_destructure,array_destructure", "!int,string"),
        new("CMD-003", ByIl, Rejects, "object_destructure", "!int"),
        new("CMD-058", ByIl, "Line", Destructures, "int,string"),
        new("CMD-070", ByIl, "Valid", "tuple_destructure", "class"),
        new("CMD-068", ByIl, Rejects, "element", "*"),
        new("CMD-055", ByIl, Rejects, "declaration", "list"),
        new("CMD-037", ByIl, "Line", "lambda", "!int,string"),
        new("CMD-037", ByIl, "Line", "parameter,dynamic_call,async_parameter,generator_parameter,property", "*"),

        // VM 与字节码往返：等待 VM 分层任务合入
        new("CMD-001", ByVm, Rejects, "lambda", "*"),
        new("CMD-002", ByVm, Rejects, "dynamic_call", "*"),
        new("CMD-003", ByVm, Rejects, "object_destructure", "*"),
        new("CMD-012", ByVm, Rejects, "property", "!" + Aliases),
        new("CMD-068", ByVm, Rejects, "element", "*"),
        new("CMD-030", ByVm, "*", "static_field", "distinct,class"),
        new("CMD-030", ByVm, "Valid", "default_value", "list,distinct,class"),
        new("CMD-030", ByVm, "Rejected", "default_value", "list"),
        new("CMD-071", ByVm, "Valid", "default_value", "nullable"),
        new("CMD-039", ByRoundTrip, "*", "static_field", "list")
    ];

    public static ConformanceCase Apply(ConformanceCase caseDef) => MatrixDefectRules.Apply(caseDef, Rules, Tuple(caseDef));

    /// <summary>由编号 <c>MTX-写入点-约束-种类首字母</c> 还原维度。</summary>
    public static string[] Tuple(ConformanceCase caseDef)
    {
        var parts = caseDef.CaseId.Split('-');
        return [Enum.GetValues<WriteKind>().Single(kind => kind.ToString()[0] == parts[3][0]).ToString(), parts[1], parts[2]];
    }
}
