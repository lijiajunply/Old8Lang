namespace Old8Lang.Tests.Backends.Contracts;

[Collection("Sequential")]
public class TypeInvariantCrossModeTests
{
    [Fact]
    public void Counter_MethodsCheckEntryAndExitInvariantsAcrossModes()
    {
        const string code = """
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }

                public func set(n:int):int
                    requires { n >= 0 }
                    ensures { result == n }
                {
                    this.count <- n
                    return this.count
                }

                public func get():int {
                    return this.count
                }
            }
            c <- Counter()
            PrintLine(c.set(5).ToStr())
            PrintLine(c.get().ToStr())
            try {
                c.set(-1)
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            PrintLine(c.get().ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "5\n5\nPRECONDITION_ERROR\n5\n");
    }

    [Fact]
    public void Counter_DefaultFieldViolation_ConstructorChecksOnceAndIsCatchable()
    {
        const string code = """
            class Counter {
                private count:int <- -1
                invariant { this.count >= 0 }
                public func get():int { return this.count }
            }
            PrintLine("before")
            try {
                c <- Counter()
                PrintLine("constructed")
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "before\nINVARIANT_ERROR\n");
    }

    [Fact]
    public void Counter_ExplicitInitChecksAfterNormalCompletionOnly()
    {
        const string code = """
            class Counter {
                private count:int <- -1
                invariant { this.count >= 0 }
                public func init(n:int)
                    requires { n >= 0 }
                {
                    this.count <- n
                }
                public func get():int { return this.count }
            }
            c <- Counter(4)
            PrintLine(c.get().ToStr())
            try {
                d <- Counter(-1)
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "4\nPRECONDITION_ERROR\n");
    }

    [Fact]
    public void Counter_TemporaryViolationMustBeRestoredBeforeExit()
    {
        const string code = """
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }

                public func set(n:int):int {
                    this.count <- n
                    return this.count
                }

                public func restore():int {
                    this.count <- 0
                    return 0
                }

                public func breakThenCall():int {
                    this.count <- -1
                    try {
                        this.restore()
                    } catch (e) {
                        PrintLine(e.ErrorCode)
                        this.count <- 0
                    }
                    return 0
                }

                public func breakAtExit():int {
                    this.count <- -2
                    return 0
                }

                public func get():int { return this.count }
            }
            c <- Counter()
            PrintLine(c.set(3).ToStr())
            PrintLine(c.breakThenCall().ToStr())
            PrintLine(c.get().ToStr())
            try {
                c.breakAtExit()
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "3\nINVARIANT_ERROR\n0\n0\nINVARIANT_ERROR\n");
    }

    [Fact]
    public void Counter_ExceptionKeepsOriginalErrorAndNextEntryRechecksInvariant()
    {
        const string code = """
            func alwaysFails(x:int):int
                requires { false }
            {
                return x
            }
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func breakAndThrow():int {
                    this.count <- -2
                    return alwaysFails(0)
                }
                public func read():int { return this.count }
            }
            c <- Counter()
            try {
                c.breakAndThrow()
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            try {
                c.read()
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "PRECONDITION_ERROR\nINVARIANT_ERROR\n");
    }

    [Fact]
    public void Counter_ExternalWriteToConstrainedField_IsBlocked()
    {
        const string code = """
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func get():int { return this.count }
            }
            c <- Counter()
            try {
                c.count <- -1
            } catch (e) {
                PrintLine("blocked")
            }
            PrintLine(c.get().ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "blocked\n0\n");
    }

    [Fact]
    public void Counter_MethodClausesCanReadAndCheckPrivateScalarFields()
    {
        const string code = """
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }

                public func set(n:int):int
                    requires { n >= 0 && this.count >= 0 }
                    ensures { result == n && this.count == n }
                {
                    this.count <- n
                    return this.count
                }

                public func get():int { return this.count }
            }
            c <- Counter()
            PrintLine(c.set(5).ToStr())
            try {
                c.set(-1)
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            PrintLine(c.get().ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "5\nPRECONDITION_ERROR\n5\n");
    }

    [Fact]
    public void Invariant_UnsupportedCombinationsAreRejectedAcrossBackends()
    {
        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Base {
                private count:int <- 0
                invariant { this.count >= 0 }
            }
            class Sub extends Base {
                public func get():int { return 1 }
            }
            """, "派生");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Counter {
                public count:int <- 0
                invariant { this.count >= 0 }
            }
            """, "private");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Counter {
                private static count:int <- 0
                invariant { this.count >= 0 }
            }
            """, "静态");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Base {
                private count:int <- 0
            }
            class Child extends Base {
                private other:int <- 0
                invariant { this.other >= 0 }
            }
            """, "继承");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public countAccess:int {
                    get => this.count
                    set { this.count <- value }
                }
            }
            """, "属性访问器");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func helper():int { this.count <- -1; return 0 }
                public func init() {
                    this.helper()
                }
            }
            """, "构造期");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func set(n:int):int {
                    this.count <- n
                    return n
                }
                public func generator():int {
                    yield 1
                    return 1
                }
            }
            """, "生成器方法");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func init() {
                    leak <- this
                }
            }
            """, "泄露 this");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func helper():int { return 1 }
                public func init() {
                    helper()
                    helper <- 1
                }
            }
            """, "构造期");
    }

    [Fact]
    public void Counter_MethodParameterShadowingField_DoesNotConfuseInvariantLookup()
    {
        const string code = """
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }

                public func keepFieldValid(count:int):int {
                    return count
                }

                public func breakField(count:int):int {
                    this.count <- -5
                    return count
                }
            }
            c <- Counter()
            PrintLine(c.keepFieldValid(-5).ToStr())
            try {
                PrintLine(c.breakField(5).ToStr())
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "-5\nINVARIANT_ERROR\n");
    }

    [Fact]
    public void Counter_DeferRestoresInvariantBeforeExitCheck()
    {
        const string code = """
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }

                public func restoreDeferred(n:int):int {
                    this.count <- n
                    defer { this.count <- 0 }
                    return 1
                }

                public func restoreAfterDeferError(n:int):int {
                    this.count <- n
                    defer { this.count <- 0 }
                    defer { throw ValueError("boom") }
                    return 1
                }

                public func get():int { return this.count }
            }
            c <- Counter()
            PrintLine(c.restoreDeferred(-5).ToStr())
            PrintLine(c.get().ToStr())
            PrintLine(c.restoreAfterDeferError(-7).ToStr())
            PrintLine(c.get().ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "1\n0\n1\n0\n");
    }

    [Fact]
    public void Boxed_InitParameterNamedLikeInstanceMethod_IsAllowedAcrossModes()
    {
        const string code = """
            class Boxed {
                private count:int <- 0
                invariant { this.count >= 0 }

                public func value():int { return this.count }

                public func init(value:int) {
                    this.count <- value
                }
            }
            b <- Boxed(3)
            PrintLine(b.value().ToStr())
            try {
                Boxed(-1)
            } catch (e) {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "3\nINVARIANT_ERROR\n");
    }

}
