using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public partial class ClassesConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        ..CaseGroup1(),
        ..CaseGroup2(),
        ..CaseGroup3(),
        ..CaseGroup4(),
        ..CaseGroup5(),
        ..CaseGroup6(),
    ];

}
