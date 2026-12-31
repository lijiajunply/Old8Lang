namespace Old8Lang.Tests.Conformance.Language.Migrated.Contracts;

/// <summary>
/// 第 2 轮审核修复的定向回归：预设内建静态类导出、原生列表元素校验、
/// IL 受保护成员访问、重绑定函数、跨模块延迟静态字段、异步释放与字段同步、算术边界。
/// </summary>
public class RuntimeAndCompilerRegressionTests
{
    [Fact]
    public void EmptyModuleImport_DoesNotExportOrCachePresetBuiltins_AllModes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "old8lang-round2-mod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "empty_mod.old8"), "// empty module\n");
            const string code = """
                import * from "./empty_mod.old8"
                import { Assert } from "./empty_mod.old8"
                PrintLine("unexpected")
                """;
            var mainPath = Path.Combine(directory, "main.old8");
            File.WriteAllText(mainPath, code);

            foreach (var mode in new[] { ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm })
            {
                var exception = Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() =>
                    MigratedConformanceBridge.ThrowingRun(mode, code, mainPath));
                Assert.Equal("IMPORT_ERROR", exception.ErrorCode);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ListMethods_UserClassElementsAndNativeValidation_MatchAcrossModes()
    {
        const string code = """
            class Person { name:string <- "" }
            xs:list<Person> <- {Person()}
            xs.SetItem(0, Person())
            PrintLine(typeof(xs[0]))
            try { xs.SetItem(0, "bad") } catch e { PrintLine(e.ErrorCode) }
            ys:list<Person> <- {}
            ys.Add(Person())
            PrintLine(typeof(ys[0]))
            try { ys.Add("bad") } catch e { PrintLine(e.ErrorCode) }
            nums:list<int> <- {1, 2}
            added <- nums.Add(3)
            PrintLine(added.ToStr() + ":" + nums[2].ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "Person\nTYPE_ERROR\nPerson\nTYPE_ERROR\n3:3\n");
    }

    [Fact]
    public void ProtectedAccess_BaseCallingOverrideAndCrossModule_AllModes()
    {
        const string sameFile = """
            class Base {
                protected func helper():int { return 1 }
                public func run():int { return this.helper() }
            }
            class Derived : Base {
                protected func helper():int { return 2 }
            }
            PrintLine(Base().run())
            PrintLine(Derived().run())
            """;
        ContractTestHost.AssertAllModes(sameFile, "1\n2\n");

        var directory = Path.Combine(Path.GetTempPath(), "old8lang-round2-prot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "protbase.old8"), """
                class Base {
                    protected func helper():int { return 7 }
                }
                """);
            const string code = """
                import { Base } from "./protbase.old8"
                class Derived : Base {
                    public func call():int { return this.helper() }
                    public func safe():int { return this?.helper() }
                }
                PrintLine(Derived().call())
                PrintLine(Derived().safe())
                """;
            var mainPath = Path.Combine(directory, "main.old8");
            File.WriteAllText(mainPath, code);
            foreach (var mode in new[]
                     {
                         ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm, ExecutionMode.VmRoundTrip
                     })
            {
                Assert.Equal("7\n7\n", MigratedConformanceBridge.Run(mode, code, mainPath));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FunctionRebinding_DualUseAndNestedGlobalRebind_MatchAcrossModes()
    {
        const string dualUse = """
            foo <- 42
            func foo(x:int):int { return x + 1 }
            PrintLine(foo(10))
            foo <- (x:int) -> x + 10
            PrintLine(foo(10))
            """;
        ContractTestHost.AssertAllModes(dualUse, "11\n20\n");

        const string nestedRebind = """
            foo <- (x:int) -> x + 1
            func rebind() {
                foo <- (x:int) -> x + 10
            }
            PrintLine(foo(1))
            rebind()
            PrintLine(foo(1))
            """;
        ContractTestHost.AssertAllModes(nestedRebind, "2\n11\n");

        const string nonCallable = """
            func foo(x:int):int { return x + 1 }
            foo <- 42
            try { PrintLine(foo(1)) } catch e { PrintLine(e.ErrorCode) }
            """;
        var vmOutcome = MigratedConformanceBridge.RunOutcome(ExecutionMode.Vm, nonCallable);
        Assert.Null(vmOutcome.Error);
        Assert.Equal("TYPE_ERROR\n", vmOutcome.Output);
    }

    [Fact]
    public void Interpreter_LocalShadowingAfterFunctionRebind_MatchAcrossModes()
    {
        const string code = """
            func f(x:int):int { return x+1 }
            func g(x:int):int { return x+10 }
            f <- g
            if true { PrintLine(f(5)) }
            func caller(x:int):int { return f(x) }
            PrintLine(caller(5))
            func helper(f) { if true { return f(5) } }
            PrintLine(helper(g))
            """;

        ContractTestHost.AssertAllModes(code, "15\n15\n15\n");
    }

    [Fact]
    public void TransitiveImportedStaticField_DeferredGetter_IlAndVm()
    {
        var directory = Path.Combine(Path.GetTempPath(), "old8lang-round2-static-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "m1.old8"), "base_val <- 42\n");
            File.WriteAllText(Path.Combine(directory, "m2.old8"), """
                import { base_val } from "./m1.old8"
                class Holder { static v <- base_val + 1 }
                """);
            const string code = """
                import { Holder } from "./m2.old8"
                PrintLine(Holder.v)
                """;
            var mainPath = Path.Combine(directory, "main.old8");
            File.WriteAllText(mainPath, code);
            Assert.Equal("43\n", MigratedConformanceBridge.Run(ExecutionMode.Il, code, mainPath));
            Assert.Equal("43\n", MigratedConformanceBridge.Run(ExecutionMode.Vm, code, mainPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ArithmeticAndAsyncLifecycle_MatchAcrossModes()
    {
        const string arithmetic = """
            a <- -2147483648
            PrintLine(a % -1)
            try { PrintLine(a / -1) } catch e { PrintLine(e.ErrorCode) }
            """;
        ContractTestHost.AssertAllModes(arithmetic, "0\nOVERFLOW_ERROR\n");

        const string asyncDispose = """
            class R {
                flag:int <- 0
                async func dispose() {
                    await Task.Delay(5)
                    this.flag <- 1
                }
                func get():int { return this.flag }
            }
            async func main() {
                r <- R()
                using r {
                    PrintLine("body")
                }
                PrintLine("flag:" + r.get().ToStr())
            }
            await main()
            """;
        ContractTestHost.AssertAllModes(asyncDispose, "body\nflag:1\n");

        const string asyncDisposeFailure = """
            class R {
                async func dispose() {
                    await Task.Delay(5)
                    throw ValueError("dispose-fail")
                }
            }
            async func main() {
                try {
                    using r <- R() {
                        PrintLine("body")
                    }
                } catch e {
                    PrintLine("caught:" + e.ErrorCode)
                }
            }
            await main()
            """;
        ContractTestHost.AssertAllModes(asyncDisposeFailure, "body\ncaught:VALUE_ERROR\n");

        const string asyncFieldSync = """
            class C {
                x:int <- 0
                public func setField() { this.x <- 1 }
                public async func assignLater() {
                    await Task.Delay(5)
                    x <- 2
                }
                public func get():int { return this.x }
            }
            c <- C()
            c.setField()
            t <- c.assignLater()
            await t
            PrintLine(c.get())
            """;
        ContractTestHost.AssertAllModes(asyncFieldSync, "2\n");
    }

    [Fact]
    public void Vm_FieldAndConstructorFastPath_ListAndDoubleValidation_MatchAcrossModes()
    {
        const string constructor = """
            class Box {
                xs:list<double>
                func init(xs:list<double>) { this.xs <- xs }
            }
            b1 <- Box({1, 2})
            PrintLine(typeof(b1.xs[0]))
            try { b1.xs.Add("bad") } catch e { PrintLine(e.ErrorCode) }
            b2 <- Box({3, 4})
            PrintLine(typeof(b2.xs[0]))
            try { b2.xs.Add("bad") } catch e { PrintLine(e.ErrorCode) }
            class P {
                x:double
                func init(x:double) { this.x <- x }
            }
            p1 <- P(1)
            p2 <- P(2)
            PrintLine(typeof(p2.x))
            PrintLine(p2.x / 2)
            """;
        ContractTestHost.AssertAllModes(constructor,
            "Double\nTYPE_ERROR\nDouble\nTYPE_ERROR\nDouble\n1\n");

        const string fields = """
            class C {
                public xs:list<int> <- {1, 2}
                public ys:list<double> <- {1, 2}
            }
            c <- C()
            try { c.xs.Add("bad") } catch e { PrintLine(e.ErrorCode) }
            try { c.xs.SetItem(0, "bad") } catch e { PrintLine(e.ErrorCode) }
            PrintLine(typeof(c.ys[0]))
            try { c.ys.Add("bad") } catch e { PrintLine(e.ErrorCode) }
            """;
        ContractTestHost.AssertAllModes(fields, "TYPE_ERROR\nTYPE_ERROR\nDouble\nTYPE_ERROR\n");
    }

    [Fact]
    public void Vm_FunctionRebindingScan_IgnoresLocalScopeAndReportsAsyncTypeError()
    {
        const string unrelatedDualUse = """
            foo <- 42
            func foo(x:int):int { return x + 1 }
            func unrelated(foo) { foo <- 99; return foo }
            class C {
                foo:int <- 1
                func bump() { foo <- foo + 1 }
            }
            PrintLine(foo(10))
            """;
        ContractTestHost.AssertAllModes(unrelatedDualUse, "11\n");

        const string nestedBeforeExecution = """
            foo <- 42
            func foo(x:int):int { return x + 1 }
            func rebind() { foo <- (x:int) -> x + 10 }
            a <- foo(10)
            PrintLine(a)
            rebind()
            PrintLine(foo(10))
            """;
        ContractTestHost.AssertAllModes(nestedBeforeExecution, "11\n20\n");

        const string overload = """
            func foo(x:int):int { return 1 }
            func foo(x:string):int { return 2 }
            func unrelated(foo) { foo <- 99; return foo }
            func localUse() { foo <- 7; return foo }
            class C {
                foo:int <- 1
                func bump() { foo <- foo + 1 }
            }
            PrintLine(foo("hi"))
            PrintLine(foo(3))
            """;
        ContractTestHost.AssertAllModes(overload, "2\n1\n");

        const string asyncRebind = """
            async func foo():int { return 1 }
            foo <- 42
            try { PrintLine(await foo()) } catch e { PrintLine(e.ErrorCode) }
            """;
        Assert.Equal("TYPE_ERROR\n", ContractTestHost.RunVm(asyncRebind));
        Assert.Equal("TYPE_ERROR\n", ContractTestHost.RunVmRoundTrip(asyncRebind));
    }

    [Fact]
    public void Interpreter_ClassMethodBareOverloadCall_ResolvesArity()
    {
        const string code = """
            class Calc {
                func add(a:int):int { return a }
                func add(a:int, b:int):int { return a + b }
                func run():int { return add(10) }
            }
            PrintLine(Calc().run())
            PrintLine(Calc().add(10, 20))
            """;
        ContractTestHost.AssertAllModes(code, "10\n30\n");
    }

    [Fact]
    public void ModuleAliasAndUnrelatedWildcardImport_DeferredStaticField_IlAndVm()
    {
        var directory = Path.Combine(Path.GetTempPath(), "old8lang-round3-static-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "m1.old8"), "base_val <- 42\n");
            File.WriteAllText(Path.Combine(directory, "m2.old8"), """
                import "./m1.old8" as m1
                class Holder { static v <- m1.base_val + 1 }
                """);
            const string aliasCode = """
                import { Holder } from "./m2.old8"
                PrintLine(Holder.v)
                """;
            var aliasPath = Path.Combine(directory, "main_alias.old8");
            File.WriteAllText(aliasPath, aliasCode);
            Assert.Equal("43\n", MigratedConformanceBridge.Run(ExecutionMode.Il, aliasCode, aliasPath));
            Assert.Equal("43\n", MigratedConformanceBridge.Run(ExecutionMode.Vm, aliasCode, aliasPath));

            File.WriteAllText(Path.Combine(directory, "seed.old8"), "seed <- 1\n");
            File.WriteAllText(Path.Combine(directory, "holder.old8"), """
                import * from "./seed.old8"
                class Holder2 { static f <- (extra:int) -> extra + 1 }
                """);
            File.WriteAllText(Path.Combine(directory, "unrelated.old8"), "extra <- 5\n");
            const string wildcardCode = """
                import { Holder2 } from "./holder.old8"
                import { extra } from "./unrelated.old8"
                h <- Holder2.f
                PrintLine(h(1))
                """;
            var wildcardPath = Path.Combine(directory, "main_wildcard.old8");
            File.WriteAllText(wildcardPath, wildcardCode);
            Assert.Equal("2\n", MigratedConformanceBridge.Run(ExecutionMode.Il, wildcardCode, wildcardPath));
            Assert.Equal("2\n", MigratedConformanceBridge.Run(ExecutionMode.Vm, wildcardCode, wildcardPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
