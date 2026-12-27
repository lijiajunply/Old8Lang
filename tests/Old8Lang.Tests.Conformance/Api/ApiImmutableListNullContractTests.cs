using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>无类型注解的冻结列表更新必须保留实际 null，并维持旧快照与冻结语义。</summary>
[Trait("Category", "Conformance")]
public class ApiImmutableListNullContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-432-NULL-01", "API-INS-432:return_value_and_type", """
            a <- {1, 2}.ToImmutableList()
            b <- a.SetItem(-1, null)
            PrintLine(b[1])
            PrintLine(TypeOf(b[1]).ToStr())
            PrintLine(a)
            PrintLine(b)
            c <- b.SetItem(1, 9)
            PrintLine(c)
            PrintLine(TypeOf(c[1]).ToStr())
            PrintLine(b[1])
            try {
                b.Clear()
            } catch e {
                PrintLine(e.ErrorCode)
            }
            try {
                b.SetItem(-3, null)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            null
            Null
            [1, 2]
            [1, null]
            [1, 9]
            Int
            null
            INVALID_OPERATION_ERROR
            INDEX_ERROR
            """)
            .Also("API-INS-432:normal", "API-INS-432:boundary"),

        Contract.Ok("API-INS-432-NULL-02", "API-INS-432:normal", """
            a <- {1, 2}.ToImmutableList()
            b <- a.SetItem(0, null)
            PrintLine(b[0])
            PrintLine(TypeOf(b[0]).ToStr())
            c <- b.SetItem(1, 7)
            PrintLine(c)
            PrintLine(TypeOf(c[1]).ToStr())
            d <- c.SetItem(0, 8)
            PrintLine(d)
            PrintLine(b)
            PrintLine(a)
            """, """
            null
            Null
            [null, 7]
            Int
            [8, 7]
            [null, 2]
            [1, 2]
            """)
            .Also("API-INS-432:return_value_and_type")
    ];

    [Fact]
    public void ExplicitTypeAndMutableSet_PreserveExistingConversion()
    {
        List<LangValueType> typedItems = [IntLangValue.Create(1)];
        ListLangValue typed = new(typedItems, "int");
        var typedResult = typed.ToImmutable().SetItemImmutable(0, NullLangValue.Instance);
        Assert.Equal("int", typedResult.ElementType);
        Assert.Equal(0, Assert.IsType<IntLangValue>(typedResult.Values[0]).Value);
        Assert.Equal(1, Assert.IsType<IntLangValue>(typed.Values[0]).Value);

        List<LangValueType> mutableItems = [IntLangValue.Create(1)];
        ListLangValue mutable = new(mutableItems);
        mutable.Set(IntLangValue.Create(0), NullLangValue.Instance);
        Assert.Equal(0, Assert.IsType<IntLangValue>(mutable.Values[0]).Value);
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
