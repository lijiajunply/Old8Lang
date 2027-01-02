using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>类、接口、Mixin、Record 与抽象类中的 async func 方法在三模式下的声明、重写、分发与调用验收。</summary>
[Trait("Category", "Conformance")]
public class AsyncClassMethodCrossModeTests
{
    private static readonly ExecutionMode[] Modes =
    [
        ExecutionMode.Interpreter,
        ExecutionMode.Il,
        ExecutionMode.Vm
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-OOP-014-N1", "SYN-OOP-014:normal", """
            class C {
                public v:int <- 10
                public async func add(x:int):int {
                    await Task.Delay(1)
                    return this.v + x
                }
                async func plain(x:int):int {
                    await Task.Delay(1)
                    return x + 1
                }
                public static async func twice(x:int):int {
                    await Task.Delay(1)
                    return x * 2
                }
            }
            interface I {
                async func ping(x:int):int
            }
            class D : C, I {
                public async func add(x:int):int {
                    await Task.Delay(1)
                    return 100 + x
                }
                async func ping(x:int):int {
                    await Task.Delay(1)
                    return x + 2
                }
            }
            mixin M {
                async func mix(x:int):int {
                    await Task.Delay(1)
                    return x + 3
                }
            }
            class E : M {
                public v:int <- 1
            }
            record Box(val:int) {
                async func doubled():int {
                    await Task.Delay(1)
                    return this.val * 2
                }
                public static async func triple(x:int):int {
                    await Task.Delay(1)
                    return x * 3
                }
            }
            async func main():int {
                c <- C()
                d <- D()
                e <- E()
                b <- Box(3)
                PrintLine(await c.add(5))
                PrintLine(await c.plain(5))
                PrintLine(await C.twice(4))
                PrintLine(await d.add(5))
                PrintLine(await d.ping(1))
                PrintLine(await e.mix(1))
                PrintLine(await b.doubled())
                PrintLine(await Box.triple(4))
                return 1
            }
            PrintLine(await main())
            """, "15\n6\n8\n105\n3\n4\n6\n12\n1"),

        Contract.Ok("SYN-OOP-014-N2", "SYN-OOP-014:boundary", """
            class Repo {
                public async func load(ok:bool):Result<int, string> {
                    await Task.Delay(1)
                    if ok { return Result<int, string>.Ok(41) }
                    return Result<int, string>.Err("bad")
                }
                public async func run(ok:bool):Result<int, string> {
                    v <-? await this.load(ok)
                    return Result<int, string>.Ok(v + 1)
                }
                public static async func external(ok:bool):Result<int, string> {
                    await Task.Delay(1)
                    r <-? Result<int, string>.Ok(5)
                    return Result<int, string>.Ok(r * 2)
                }
            }
            interface Reader {
                async func read(ok:bool):Result<int, string>
            }
            class Impl : Reader {
                async func read(ok:bool):Result<int, string> {
                    await Task.Delay(1)
                    if ok { return Result<int, string>.Ok(9) }
                    return Result<int, string>.Err("no")
                }
                async func callRead(ok:bool):Result<int, string> {
                    value <-? await this.read(ok)
                    return Result<int, string>.Ok(value + 1)
                }
            }
            async func main():int {
                r <- Repo()
                i <- Impl()
                PrintLine((await r.run(true)).GetOrNull())
                PrintLine((await r.run(false)).IsFailure())
                PrintLine((await Repo.external(true)).GetOrNull())
                PrintLine((await i.callRead(true)).GetOrNull())
                PrintLine((await i.callRead(false)).IsFailure())
                return 1
            }
            PrintLine(await main())
            """, "42\ntrue\n10\n10\ntrue\n1"),

        Contract.Ok("SYN-OOP-014-N3", "SYN-OOP-014:effect_and_side_effect", """
            events <- ""
            class Resource {
                private name:string
                public func init(name:string) { this.name <- name }
                public async func DisposeAsync():int {
                    await Task.Delay(1)
                    events <- events + this.name
                    return 1
                }
            }
            class FailingCleanup {
                public async func DisposeAsync() {
                    await Task.Delay(1)
                    throw ValueError("dispose-fail")
                }
            }
            async func main():int {
                await using a <- Resource("a") {
                    await using b <- Resource("b") {
                        events <- events + "body"
                    }
                }
                PrintLine(events)
                caught <- ""
                try {
                    await using f <- FailingCleanup() {
                        events <- events + "x"
                    }
                } catch e:ValueError {
                    caught <- e.Message
                }
                PrintLine(caught)
                PrintLine(events)
                return 1
            }
            PrintLine(await main())
            """, "bodyba\ndispose-fail\nbodybax\n1"),

        Contract.Ok("SYN-OOP-014-N4", "SYN-OOP-014:normal", """
            interface Greeter {
                async func greet(x:int):int {
                    await Task.Delay(1)
                    return x + 1
                }
            }
            class G : Greeter { }
            abstract class Base {
                abstract async func run(x:int):int
            }
            class Sub : Base {
                async func run(x:int):int {
                    await Task.Delay(1)
                    return x + 10
                }
            }
            async func main():int {
                g <- G()
                s <- Sub()
                PrintLine(await g.greet(4))
                PrintLine(await s.run(5))
                return 1
            }
            PrintLine(await main())
            """, "5\n15\n1"),

        Contract.Ok("SYN-OOP-014-N5", "SYN-OOP-014:normal", """
            async func ok():int {
                await Task.Delay(1)
                return 7
            }
            async func bad():int {
                await Task.Delay(1)
                throw ValueError("boom")
            }
            async func main():int {
                r1 <- await Result.CaptureAsync(ok)
                r2 <- await Result.CaptureAsync(bad)
                r3 <- await CaptureAsync(ok)
                PrintLine(r1.GetOrNull())
                PrintLine(r2.IsFailure())
                PrintLine(r3.GetOrNull())
                return 1
            }
            PrintLine(await main())
            """, "7\ntrue\n7\n1"),

        Contract.Error("SYN-OOP-014-E1", "SYN-OOP-014:negative_syntax", """
            class C { async func init() {} }
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AsyncClassMethods_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void InterfaceMissingAsyncMethod_RejectedAtInstantiationAllModes()
    {
        const string code = """
            interface Reader { async func read():int }
            class Bad : Reader { }
            b <- Bad()
            PrintLine("ok")
            """;
        foreach (var mode in Modes)
        {
            var (_, error) = MigratedConformanceBridge.RunOutcome(mode, code);
            Assert.Contains("未实现接口", error?.Message ?? "");
            if (error is Old8Exception old8Error)
            {
                Assert.Equal("TYPE_ERROR", old8Error.ErrorCode);
            }
        }
    }
}
