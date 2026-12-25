namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>
/// 类型约束 × 写入点：每个组合有一个合法写入和一个非法写入。非法写入须报 <c>TYPE_ERROR</c>、
/// 指向写入所在行，且目标保持原值。缺陷按根因登记在 <see cref="TypeMatrixDefects"/>。
/// </summary>
[Trait("Category", "Conformance")]
public class TypeConstraintMatrixTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } = [.. Generate().Select(TypeMatrixDefects.Apply)];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    internal static IEnumerable<ConformanceCase> Generate() =>
        from kind in Enum.GetValues<WriteKind>()
        from constraint in TypeConstraintDomain.Constraints
        from caseDef in TypeConstraintDomain.Points
            .Select(point => MatrixProgram.Build(constraint, point, kind)).OfType<ConformanceCase>()
            .Concat(MatrixProgram.BuildUpdates(constraint, kind))
        select caseDef;

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Write_RespectsConstraint(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
