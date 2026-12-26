using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>显式可空数值元素的转换应以声明类型为准，而非其他元素的运行期类型。</summary>
[Trait("Category", "Conformance")]
public class ApiImmutableListDeclaredNullableTypeTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-432-DECLARED-DOUBLE-MIXED", "API-INS-432:return_value_and_type", """
            a:list<double?> <- {null, 1}
            f <- a.ToImmutableList()
            b <- f.SetItem(0, 7.5)
            PrintLine(b[0])
            PrintLine(TypeOf(b[0]).ToStr())
            PrintLine(f[0])
            """, """
            7.5
            Double
            null
            """),
        Contract.Ok("API-INS-432-DECLARED-DOUBLE-ALL-NULL", "API-INS-432:return_value_and_type", """
            a:list<double?> <- {null, null}
            f <- a.ToImmutableList()
            b <- f.SetItem(-1, 7.5)
            PrintLine(b[1])
            PrintLine(TypeOf(b[1]).ToStr())
            PrintLine(f[1])
            """, """
            7.5
            Double
            null
            """)
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitDoubleNullable_DeclaredTypeWinsOverRuntimeExemplar(bool allNull)
    {
        List<LangValueType> items = [NullLangValue.Instance, allNull ? NullLangValue.Instance : IntLangValue.Create(1)];
        ListLangValue source = new(items, "double?");
        var frozen = source.ToImmutable();
        var updated = frozen.SetItemImmutable(0, DoubleLangValue.Create(7.5));
        Assert.Equal("double?", updated.ElementType);
        Assert.Equal(7.5, Assert.IsType<DoubleLangValue>(updated.Values[0]).Value);
        Assert.IsType<NullLangValue>(frozen.Values[0]);

        var next = updated.SetItemImmutable(-1, IntLangValue.Create(8));
        Assert.Equal(8.0, Assert.IsType<DoubleLangValue>(next.Values[1]).Value);
        Assert.Equal(7.5, Assert.IsType<DoubleLangValue>(next.Values[0]).Value);
        var removed = next.SetItemImmutable(-1, NullLangValue.Instance);
        Assert.IsType<NullLangValue>(removed.Values[1]);
        Assert.Equal(8.0, Assert.IsType<DoubleLangValue>(next.Values[1]).Value);
    }

    [Fact]
    public void ExplicitDoubleNullable_RejectsUnconvertibleValueAndPreservesSnapshot()
    {
        List<LangValueType> items = [NullLangValue.Instance, IntLangValue.Create(1)];
        ListLangValue source = new(items, "double?");
        var frozen = source.ToImmutable();
        var error = Assert.Throws<TypeError>(() => frozen.SetItemImmutable(0, StringLangValue.Create("not-a-double")));
        Assert.Equal("TYPE_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal("double?", frozen.ElementType);
        Assert.IsType<NullLangValue>(frozen.Values[0]);
        Assert.Equal(1, Assert.IsType<IntLangValue>(frozen.Values[1]).Value);
    }

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
