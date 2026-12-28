using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.TypedLowering;

/// <summary>
/// mixin 属性访问器展开到使用类后仍能读写自己的隐藏存储，且 private 与 init 约束不因此放宽；特化开关两侧结果相同。
/// </summary>
[Trait("Category", "Conformance")]
public class IlMixinAccessorTests
{
    private const string Stamped = """
        mixin Stamp { public id:int { get; init; } }
        class Stamped : Stamp { public x:int <- 0 }

        """;

    private static readonly (string Name, string Source, string Expected)[] Accepted =
    [
        ("普通类init", """
            class Plain { public id:int { get; init; } }
            p <- Plain() { id <- 3 }
            PrintLine(p.id)
            try { p.id <- 9 } catch e { PrintLine(TypeOf(e)) }
            PrintLine(p.id)
            """, "3|InvalidOperationError|3"),
        ("mixin普通字段", """
            mixin Stamp { public id:int <- 2 }
            class Stamped : Stamp { public x:int <- 0 }
            s <- Stamped()
            PrintLine(s.id)
            s.id <- 5
            PrintLine(s.id)
            """, "2|5"),
        ("mixin的init关闭后拒绝写入且实例独立", Stamped + """
            a <- Stamped() { id <- 3 }
            b <- Stamped() { id <- 4 }
            try { a.id <- 9 } catch e { PrintLine(TypeOf(e)) }
            PrintLine(a.id)
            PrintLine(b.id)
            """, "InvalidOperationError|3|4"),
        ("父mixin与派生类", """
            mixin Root { public id:int { get; init; } }
            mixin Stamp : Root { public mark:int { get; set; } }
            class Stamped : Stamp { public x:int <- 0 }
            class Leaf : Stamped { func init(v:int) { this.id <- v } }
            leaf <- Leaf(4) { id <- 6 }
            leaf.mark <- 8
            try { leaf.id <- 9 } catch e { PrintLine(TypeOf(e)) }
            PrintLine(leaf.id)
            PrintLine(leaf.mark)
            """, "InvalidOperationError|6|8"),
        ("后一个mixin覆盖同名属性", """
            mixin First { public id:int { get; init; } }
            mixin Second { public id:int { get; init; } }
            class Both : First, Second { public x:int <- 0 }
            s <- Both() { id <- 7 }
            try { s.id <- 9 } catch e { PrintLine(TypeOf(e)) }
            PrintLine(s.id)
            """, "InvalidOperationError|7"),
        ("使用类重新声明同名属性", """
            mixin Stamp { public id:int { get; init; } }
            class Stamped : Stamp { public id:int { get; set; } }
            s <- Stamped() { id <- 3 }
            s.id <- 9
            PrintLine(s.id)
            """, "9"),
        ("mixin的required标记", """
            mixin Stamp { public required id:int { get; init; } }
            class Stamped : Stamp { public x:int <- 0 }
            s <- Stamped() { id <- 3 }
            PrintLine(s.id)
            try { Stamped() } catch e { PrintLine(TypeOf(e)) }
            """, "3|InvalidOperationError")
    ];

    private static readonly (string Name, string Source, string Member)[] Rejected =
    [
        ("外部读取隐藏存储", Stamped + "s <- Stamped()\nPrintLine(s.__o8prop_id)", "__o8prop_id"),
        ("外部写入隐藏存储", Stamped + "s <- Stamped()\ns.__o8prop_id <- 9", "__o8prop_id"),
        ("使用类绕过init写入隐藏存储", """
            mixin Stamp { public id:int { get; init; } }
            class Stamped : Stamp { public func poke() { this.__o8prop_id <- 9 } }
            Stamped().poke()
            """, "__o8prop_id"),
        ("派生类绕过init写入隐藏存储", Stamped + """
            class Leaf : Stamped { public func poke() { this.__o8prop_id <- 9 } }
            Leaf().poke()
            """, "__o8prop_id"),
        ("使用类的同类访问器借用mixin隐藏存储", """
            mixin Stamp { public id:int { get; init; } }
            class Stamped : Stamp { public other:int -> this.__o8prop_id }
            PrintLine(Stamped().other)
            """, "__o8prop_id"),
        ("外部写入mixin私有setter", """
            mixin Stamp { public id:int { get; private set; } }
            class Stamped : Stamp { public x:int <- 0 }
            s <- Stamped()
            s.id <- 9
            """, "id"),
        ("外部读取mixin私有字段", """
            mixin Stamp { private secret:int <- 1 }
            class Stamped : Stamp { public x:int <- 0 }
            s <- Stamped()
            PrintLine(s.secret)
            """, "secret")
    ];

    public static TheoryData<string, bool> AcceptedNames() => Rows(Accepted.Select(static item => item.Name));

    public static TheoryData<string, bool> RejectedNames() => Rows(Rejected.Select(static item => item.Name));

    [Theory]
    [MemberData(nameof(AcceptedNames))]
    public void 访问器读写自己的存储(string name, bool typedLowering)
    {
        var (_, source, expected) = Accepted.Single(item => item.Name == name);

        var output = TypedLoweringDifferential.WithTypedLowering(typedLowering,
            () => MigratedConformanceBridge.Il(source));

        Assert.Equal(expected, output.ReplaceLineEndings("\n").TrimEnd('\n').Replace('\n', '|'));
    }

    [Theory]
    [MemberData(nameof(RejectedNames))]
    public void 其他代码仍受访问权限约束(string name, bool typedLowering)
    {
        var (_, source, member) = Rejected.Single(item => item.Name == name);

        var error = Assert.Throws<AccessViolationError>(() => TypedLoweringDifferential.WithTypedLowering(
            typedLowering, () => MigratedConformanceBridge.Il(source)));

        Assert.Contains($"private 成员 '{member}'", error.Message);
    }

    private static TheoryData<string, bool> Rows(IEnumerable<string> names)
    {
        var data = new TheoryData<string, bool>();
        foreach (var name in names)
        foreach (var typedLowering in (bool[])[true, false])
            data.Add(name, typedLowering);
        return data;
    }
}
