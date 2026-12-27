using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>显式可空元素更新后仍应按声明类型支持后续更新。</summary>
[Trait("Category", "Conformance")]
public class ApiImmutableListTypedNullFollowupTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-432-NULL-TYPED-FOLLOWUP", "API-INS-432:return_value_and_type", """
            a:list<int?> <- {1, null}
            f <- a.ToImmutableList()
            b <- f.SetItem(0, null)
            c <- b.SetItem(1, 7)
            d <- c.SetItem(0, 8)
            PrintLine(b[0])
            PrintLine(TypeOf(b[0]).ToStr())
            PrintLine(b[1])
            PrintLine(TypeOf(b[1]).ToStr())
            PrintLine(c)
            PrintLine(d)
            PrintLine(f[0])
            """, """
            null
            Null
            null
            Null
            [null, 7]
            [8, 7]
            1
            """)
    ];

    [Fact]
    public void ExplicitNullableAllNull_UsesDeclaredUnderlyingType()
    {
        List<LangValueType> items = [NullLangValue.Instance, NullLangValue.Instance];
        ListLangValue source = new(items, "int?");
        var frozen = source.ToImmutable();
        var changed = frozen.SetItemImmutable(-1, IntLangValue.Create(7));
        Assert.Equal("int?", changed.ElementType);
        Assert.IsType<NullLangValue>(changed.Values[0]);
        Assert.Equal(7, Assert.IsType<IntLangValue>(changed.Values[1]).Value);
        Assert.IsType<NullLangValue>(frozen.Values[1]);
        var changedAgain = changed.SetItemImmutable(0, IntLangValue.Create(8));
        Assert.Equal(8, Assert.IsType<IntLangValue>(changedAgain.Values[0]).Value);
        Assert.Equal(7, Assert.IsType<IntLangValue>(changedAgain.Values[1]).Value);
        Assert.Equal("int?", changedAgain.ElementType);
        Assert.IsType<NullLangValue>(changed.Values[0]);
    }

    [Fact]
    public void ExplicitNullableAllNull_RejectsNonConvertibleValue()
    {
        List<LangValueType> items = [NullLangValue.Instance];
        ListLangValue source = new(items, "int?");
        var frozen = source.ToImmutable();
        var error = Assert.Throws<TypeError>(() => frozen.SetItemImmutable(0, StringLangValue.Create("not-an-int")));
        Assert.Equal("TYPE_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal("int?", frozen.ElementType);
        Assert.IsType<NullLangValue>(frozen.Values[0]);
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
