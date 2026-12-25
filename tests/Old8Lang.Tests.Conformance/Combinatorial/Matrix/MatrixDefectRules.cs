namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>一条根因：在哪些组合、哪些模式中出现。维度写 <c>*</c> 表示全部，写 <c>!a,b</c> 表示除外。</summary>
internal sealed record MatrixDefectRule(string DefectId, string Mode, params string[] Dimensions)
{
    public bool Matches(IReadOnlyList<string> tuple) =>
        Dimensions.Zip(tuple).All(pair => pair.First == "*" ||
            (pair.First.StartsWith('!')
                ? !pair.First[1..].Split(',').Contains(pair.Second)
                : pair.First.Split(',').Contains(pair.Second)));
}

/// <summary>
/// 按根因登记矩阵缺陷。解释器与 IL 用 KnownDefect，失败表现另须登记在 known-defects.json；
/// VM 与字节码往返等待清洁基线。规则多写会因“缺陷已修复”失败，少写会因用例失败而暴露。
/// </summary>
internal static class MatrixDefectRules
{
    public const string ByInterpreter = "Interpreter", ByIl = "Il", ByVm = "Vm", ByRoundTrip = "VmRoundTrip";

    public static ConformanceCase Apply(
        ConformanceCase caseDef, IReadOnlyList<MatrixDefectRule> rules, params string[] tuple)
    {
        foreach (var (name, mode) in new[] { (ByInterpreter, ExecutionMode.Interpreter), (ByIl, ExecutionMode.Il) })
        {
            if (Find(name) is { } defect)
            {
                caseDef = caseDef.KnownDefect(defect, mode);
            }
        }

        return Find(ByVm) is { } vm ? caseDef.AwaitVm(vm)
            : Find(ByRoundTrip) is { } roundTrip ? caseDef.AwaitRoundTrip(roundTrip)
            : caseDef;

        string? Find(string mode) => rules.FirstOrDefault(rule => rule.Mode == mode && rule.Matches(tuple))?.DefectId;
    }
}
