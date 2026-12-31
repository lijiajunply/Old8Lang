using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Implementations.Generic;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>明确可空标量列表声明在原生后端应随容器身份进入冻结快照。</summary>
[Trait("Category", "Conformance")]
public class ApiImmutableListNativeMetadataTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-432-NATIVE-ALIAS-IDENTITY", "API-INS-432:return_value_and_type", """
            a:list<double?> <- {null, 1}
            b <- a
            untyped <- {null, 1}
            ints:list<int?> <- {null, 1}
            c <- b.ToImmutableList().SetItem(0, 7.5)
            d <- untyped.ToImmutableList().SetItem(0, 7.5)
            e <- ints.ToImmutableList().SetItem(0, 7.5)
            PrintLine(c[0])
            PrintLine(TypeOf(c[0]).ToStr())
            PrintLine(d[0])
            PrintLine(TypeOf(d[0]).ToStr())
            PrintLine(e[0])
            PrintLine(TypeOf(e[0]).ToStr())
            PrintLine(a[0])
            """, """
            7.5
            Double
            7
            Int
            7
            Int
            null
            """),
        Contract.Ok("API-INS-432-NATIVE-REDECLARE", "API-INS-432:return_value_and_type", """
            a:list<double?> <- {1, 2}
            previous <- a.ToImmutableList()
            b:list<int?> <- {1, 2}
            c <- b.ToImmutableList().SetItem(0, 7.5)
            d <- previous.SetItem(0, 7.5)
            PrintLine(c[0])
            PrintLine(TypeOf(c[0]).ToStr())
            PrintLine(d[0])
            PrintLine(TypeOf(d[0]).ToStr())
            PrintLine(a[0])
            """, """
            7
            Int
            7.5
            Double
            1
            """),
        Contract.Ok("API-INS-432-NATIVE-LOCAL", "API-INS-432:normal", """
            func freezeLocal():any {
                a:list<double?> <- {null, 1}
                b <- a
                return b.ToImmutableList().SetItem(0, 7.5)[0]
            }
            res <- freezeLocal()
            PrintLine(res)
            PrintLine(TypeOf(res).ToStr())
            """, """
            7.5
            Double
            """),
        Contract.Ok("API-INS-432-NATIVE-INVALID-DECLARATION", "API-INS-432:normal", """
            a:list<double?> <- {null, 1}
            try {
                b:list<int> <- a
                PrintLine("unexpected")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            c <- a.ToImmutableList().SetItem(0, 7.5)
            PrintLine(c[0])
            PrintLine(TypeOf(c[0]).ToStr())
            """, """
            TYPE_ERROR
            7.5
            Double
            """)
    ];

    [Fact]
    public void NativeValidatedReannotation_ClearsIdentityMetadataWithoutChangingFrozenSnapshot()
    {
        List<object?> native = [1, 2];
        var first = IlDynamicIntrinsics.ValidateType(native, "list<double?>", "a", default);
        Assert.Same(native, first);
        var before = Assert.IsType<ListLangValue>(new ListToImmutableMethod().ExecuteInVM(first!, []));
        var second = IlDynamicIntrinsics.ValidateType(native, "list<int>", "b", default);
        Assert.Same(native, second);
        var after = Assert.IsType<ListLangValue>(new ListToImmutableMethod().ExecuteInVM(second!, []));
        Assert.Equal("double?", before.ElementType);
        Assert.Equal("int", after.ElementType);
        Assert.Equal(7.5, Assert.IsType<DoubleLangValue>(before.SetItemImmutable(0, DoubleLangValue.Create(7.5)).Values[0]).Value);
        Assert.Equal(7, Assert.IsType<IntLangValue>(after.SetItemImmutable(0, DoubleLangValue.Create(7.5)).Values[0]).Value);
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
