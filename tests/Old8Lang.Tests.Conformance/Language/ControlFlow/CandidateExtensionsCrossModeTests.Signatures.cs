using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

public partial class CandidateExtensionsCrossModeTests
{
    [Fact]
    public void ThirdReview_ConflictingEvidenceCannotUseDefault() =>
        AssertAllThreeModesReject("""
            func pick<T <- int>(a:T, b:T):T -> a
            PrintLine(pick(1, "s"))
            """);

    [Fact]
    public void ThirdReview_ConflictingEvidenceWithoutDefault() =>
        AssertAllThreeModesReject("""
            func pick<T>(a:T, b:T):T -> a
            PrintLine(pick(1, "s"))
            """);

    [Fact]
    public void ThirdReview_DefaultAndExplicitReturnTypes() =>
        AssertAllThreeModesOutput("""
            func bad<T <- int>():T -> "wrong"
            try { PrintLine(bad()) } catch e:TypeError { PrintLine("default") }
            try { PrintLine(bad<int>()) } catch e:TypeError { PrintLine("explicit") }
            PrintLine(bad<string>())
            """, "default\nexplicit\nwrong");

    [Fact]
    public void ThirdReview_GenericRefinement() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            func pick<T <- Age>(x:T):T -> x
            PrintLine(pick<Age>(5))
            try { PrintLine(pick<Age>(-1)) } catch e:TypeError { PrintLine("caught") }
            """, "5\ncaught");

    [Fact]
    public void ThirdReview_DynamicCallbackChecksAtInvocation() =>
        AssertAllThreeModesOutput("""
            type Fn <- (int) -> int
            func echo(x:any):any -> x
            func bad(x:any):any -> "wrong"
            func apply(f:Fn, x:any):any {
                PrintLine("bound")
                return f(x)
            }
            PrintLine(apply(echo, 3))
            try { PrintLine(apply(echo, "wrong")) } catch e:TypeError { PrintLine("arg") }
            try { PrintLine(apply(bad, 1)) } catch e:TypeError { PrintLine("return") }
            PrintLine(echo("free"))
            """, "bound\n3\nbound\narg\nbound\nreturn\nfree");

    [Fact]
    public void ThirdReview_RefinedCallbackArgumentsAndReturn() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            type Producer <- () -> Age
            func bad():int -> -1
            func echo(x:int):int -> x
            func run(f:Producer):int -> f()
            func accept(f:(Age) -> int):int -> f(-1)
            try { PrintLine(run(bad)) } catch e:TypeError { PrintLine("return") }
            try { PrintLine(accept(echo)) } catch e:TypeError { PrintLine("arg") }
            """, "return\narg");

    [Fact]
    public void ThirdReview_ExplicitNullVersusAbsentInitializer() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            func missing():any -> null
            class A { public age:Age <- null }
            class B { public age:Age <- missing() }
            class C { public age:Age }
            try { a <- A() } catch e:TypeError { PrintLine("explicit") }
            try { b <- B() } catch e:TypeError { PrintLine("dynamic") }
            c <- C()
            c.age <- 3
            PrintLine(c.age)
            """, "explicit\ndynamic\n3");

    [Fact]
    public void ThirdReview_InferencePrecedesDefault() =>
        AssertAllThreeModesOutput("""
            func pick<T <- int>(a:T, b:T):T -> a
            PrintLine(pick("first", "second"))
            PrintLine(pick(3, 4))
            """, "first\n3");

    [Theory]
    [InlineData("1.0e999")]
    [InlineData("1.0e200 * 1.0e200")]
    [InlineData("(1.0e308 + 1.0e308) > 0")]
    [InlineData("1.0e308 / 0.01")]
    public void ThirdReview_ComptimeOverflow(string expression) =>
        AssertAllThreeModesReject<CompileTimeError>($"x <- comptime {expression}");
}
