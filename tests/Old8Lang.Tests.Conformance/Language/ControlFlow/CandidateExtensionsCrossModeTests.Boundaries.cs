namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

public partial class CandidateExtensionsCrossModeTests
{
    [Fact]
    public void Boundary_AwaitUsingNull() =>
        AssertAllThreeModesOutput("""
            async func ok():int { return 1 }
            class R {
                public func DisposeAsync():any {
                    PrintLine("disposed")
                    return ok()
                }
            }
            async func run():int {
                try { await using r <- R() { throw null } }
                catch e { if e == null { return 2 } }
                return 1
            }
            PrintLine(await run())
            """, "disposed\n2");

    [Fact]
    public void Boundary_ScopeNull() =>
        AssertAllThreeModesOutput("""
            async func run():int {
                try { async scope { throw null } } catch e { if e == null { return 2 } }
                return 1
            }
            PrintLine(await run())
            """, "2");

    [Fact]
    public void Boundary_FieldInit() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            class Person { public age:Age <- -1 }
            try {
                p <- Person()
                PrintLine(p.age)
            } catch e:TypeError { PrintLine("caught") }
            """, "caught");

    [Fact]
    public void Boundary_FieldWrite() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            class Person { public age:Age <- 10 }
            p <- Person()
            try { p.age <- -1 } catch e:TypeError { PrintLine("caught") }
            PrintLine(p.age)
            """, "caught\n10");

    [Fact]
    public void Boundary_Default() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            func getAge(n:Age <- -1):int -> n
            try { PrintLine(getAge()) } catch e:TypeError { PrintLine("caught") }
            """, "caught");

    [Fact]
    public void Boundary_Parameter() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            func run(a:Age):int {
                try { a <- -1 } catch e:TypeError { PrintLine("caught") }
                return a
            }
            PrintLine(run(2))
            """, "caught\n2");

    [Fact]
    public void Boundary_ResultRefinement() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            func read():Result<int, any> { return Result<int, any>.Err(-1) }
            func run():Result<int, Age> {
                x <- read()?
                return Result<int, Age>.Ok(x)
            }
            try { PrintLine(run()) } catch e:TypeError { PrintLine("caught") }
            """, "caught");

    [Fact]
    public void Boundary_Capture() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            func run():int {
                a:Age <- 1
                func inner():int {
                    a <- -1
                    return a
                }
                try { inner() } catch e:TypeError { PrintLine("caught") }
                return a
            }
            PrintLine(run())
            """, "caught\n1");

    [Fact]
    public void Boundary_ResultAlias() =>
        AssertAllThreeModesOutput("""
            type Id <- int
            func read():Result<int, Id> { return Result<int, Id>.Err(1) }
            PrintLine(read())
            """, "Result.Err(1)");

    [Fact]
    public void Boundary_DeferredFieldInitializer() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            func invalid():int -> -1
            class Person { public age:Age <- invalid() }
            try {
                p <- Person()
                PrintLine(p.age)
            } catch e:TypeError { PrintLine("caught") }
            """, "caught");

    [Fact]
    public void Boundary_AwaitUsingNullAndCleanupFailure() =>
        AssertAllThreeModesOutput("""
            class R {
                public func DisposeAsync():any { throw ValueError("cleanup") }
            }
            async func run():int {
                try { await using r <- R() { throw null } }
                catch e:AggregateError { return e.Count }
                return 0
            }
            PrintLine(await run())
            """, "2");

    [Fact]
    public void Boundary_ResultAliasPreservesErrorConstraint() =>
        AssertAllThreeModesOutput("""
            type Age <- int where value >= 0
            type Outcome<T> <- Result<int, T>
            func read(n:int):Result<int, any> { return Result<int, any>.Err(n) }
            func run(n:int):Outcome<Age> {
                x <- read(n)?
                return Result<int, Age>.Ok(x)
            }
            PrintLine(run(5))
            try { PrintLine(run(-1)) } catch e:TypeError { PrintLine("caught") }
            """, "Result.Err(5)\ncaught");
}
