namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// PersistedIlCompiler 尚未支持的持久化 IL 编译/校验缺口（精确 CaseId）。
/// 真实 ILVerify 已在可持久化编译的 Conformance IL 用例上默认启用；本清单仅排除已登记到
/// tests/Catalog/known-defects.json 与 changes/Todo.md 的既有持久化路径缺口。
/// </summary>
public static class PersistedIlVerificationGaps
{
    private static readonly HashSet<string> Cases = new(StringComparer.Ordinal)
    {
        "SYN-OOP-001-N1",
        "SYN-OOP-006-N1",
        "SYN-OOP-007-N1",
        "SYN-OOP-007-N3",
        "SYN-OOP-007-N2",
        "SYN-OOP-001-N3",
        "SYN-OOP-007-N4",
        "SYN-OOP-005-N5",
        "SYN-OOP-005-N7",
        "SYN-OOP-001-N6",
        "SYN-OOP-001-N8",
        "SYN-OOP-006-N3",
        "SYN-OOP-006-N4",
        "SYN-FN-004-N1",
        "SYN-FN-005-N1",
        "SYN-FN-004-N2",
        "SYN-FN-004-N3",
        "SYN-FN-005-N2",
        "SYN-FN-005-N3",
        "SYN-FN-005-N4",
        "SYN-FN-001-N2",
        "SYN-FN-005-N5",
        "SYN-FN-001-N3",
        "SYN-FN-005-N6",
        "SYN-FN-005-N8",
        "SYN-FN-005-N9",
        "SYN-FN-005-N10",
        "SYN-FN-004-N4",
        "SYN-FN-004-N5",
        "SYN-FN-004-N6",
        "FILE-IMPORT-005",
        "ASYNC-CHAIN-001",
        "A5-COMPOUND-ASSIGN-001",
        "A6-D7-NAMEOF-001",
        "STAGE2-B4-TUPLE-SPREAD",
        "STAGE2-E2E-SERVICE",
        "STAGE3-C1-LAMBDA-CONTEXT",
        "STAGE3-ENUM-MATCH",
        "STAGE3-C1-GENERIC-LAMBDA",
        "STAGE3-C1-CONSTRAINTS",
        "STAGE3-C1-FORWARDED-FUNCTIONS",
        "STAGE3-ENUM-GUARD",
        "STAGE4-E1-GENERIC-ARGUMENTS",
        "STAGE4-E4-SCOPE-EXTENSIONS",
        "STAGE4-SCENARIO-INTERFACE-OUTPUT",
        "STAGE4-SCENARIO-CONFIG-MAINTENANCE",
        "SYN-MOD-003-N1",
        "SYN-MOD-007-N1",
        "SYN-MOD-007-N2",
        "SYN-MOD-007-N3",
        "SYN-OP-007-N3",
        "SYN-ERR-001-N4",
        "SYN-ERR-004-N9",
        "SYN-PAT-001-N3",
    };

    public static bool ShouldSkip(string caseId) => Cases.Contains(caseId);
}
