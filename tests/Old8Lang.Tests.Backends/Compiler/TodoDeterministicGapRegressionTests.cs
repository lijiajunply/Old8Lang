using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// Todo 确定性缺口验收回归（复审 R02–R13）：G1 null 契约（动态 null、闭包写回、字段写入、
/// 联合/未知类型、引用 null）、R06 del 注解清理、R08 null 接收者、R04/R09 参数与字段算赋、
/// R11/R12 推导式栈、R13 字符串 for-in、R02 锁包装器字符串解包与动态接收者。
/// 每个用例在解释/IL/VM 三模式执行同一段代码。
/// </summary>
[Collection("Sequential")]
public class TodoDeterministicGapRegressionTests
{
    private const string GetNullFunc = """
        func getNull() -> object {
            return null
        }
        """;

    private static void RunAllThreeModes(string code, string fileName)
    {
        var interp = new LangInterpreter();
        interp.Build(code, fileName).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code, fileName), fileName, ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code, fileName));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    private static void AssertAllThreeModesThrowTypeMismatch(string code, string fileName)
    {
        var interp = new LangInterpreter();
        var interpreterError = Assert.ThrowsAny<Exception>(() =>
            interp.Build(code, fileName).Run(interp.Manager));
        Assert.Contains("类型不匹配", interpreterError.Message);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code, fileName), fileName, ilInterp);
        var ilError = Unwrap(Assert.ThrowsAny<Exception>(ilAction));
        Assert.Contains("类型不匹配", ilError.Message);

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code, fileName));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        var vmError = Assert.ThrowsAny<Exception>(vm.Execute);
        Assert.Contains("类型不匹配", vmError.Message);
    }

    [Fact]
    public void R03_ObjectReturnNull_SyncAndAsync_AllModes()
    {
        const string code = """
            func syncNull() -> object {
                return null
            }

            async func asyncNull() -> object {
                return null
            }

            Assert.Equal("fallback", syncNull() ?? "fallback")
            Assert.Equal("fallback", (await asyncNull()) ?? "fallback")
            """;

        RunAllThreeModes(code, "r03_object_return_null.old8");
    }

    [Fact]
    public void R04_ParamArithAssign_WritesBackToParam_AllModes()
    {
        const string code = """
            func count(i:int) -> int {
                while i < 3 {
                    i <- i + 1
                }
                return i
            }

            Assert.Equal(3, count(0))
            Assert.Equal(3, count(-10))
            """;

        RunAllThreeModes(code, "r04_param_arith.old8");
    }

    [Fact]
    public void R05_DynamicNullToIntLocal_ThrowsAllModes()
    {
        AssertAllThreeModesThrowTypeMismatch($"""
            {GetNullFunc}

            n:int <- getNull()
            """, "r05_dynamic_null_to_int.old8");
    }

    [Fact]
    public void R05_OperationNullToAnnotatedLocal_ThrowsAllModes()
    {
        AssertAllThreeModesThrowTypeMismatch($$"""
            {{GetNullFunc}}

            func t1() -> void {
                x:int <- 5
                x <- getNull() ?? getNull()
                PrintLine(x)
            }

            t1()
            """, "r05_operation_null.old8");
    }

    [Fact]
    public void R05_ClosureWritebackNull_ThrowsAllModes()
    {
        AssertAllThreeModesThrowTypeMismatch($$"""
            {{GetNullFunc}}

            func f() -> int {
                x:int <- 5
                g <- () -> { x <- getNull() }
                g()
                return x
            }

            PrintLine(f())
            """, "r05_closure_null_writeback.old8");
    }

    [Fact]
    public void R05_FieldWriteNull_ThrowsAllModes()
    {
        AssertAllThreeModesThrowTypeMismatch($$"""
            {{GetNullFunc}}

            class C {
                public x:int <- 5
                func Clear() -> void {
                    x <- getNull()
                }
            }

            c <- C()
            c.Clear()
            PrintLine(c.x)
            """, "r05_field_null_write.old8");
    }

    [Fact]
    public void R06_GlobalNullWrite_RejectedAndValuePreserved_AllModes()
    {
        const string code = """
            g:int <- 5

            func clearG() -> void {
                g <- null
            }

            try {
                clearG()
            } catch (e) {
                PrintLine("write-rejected")
            }
            Assert.Equal(5, g ?? -1)
            """;

        RunAllThreeModes(code, "r06_global_null_write.old8");
    }

    [Fact]
    public void R06_DelClearsAnnotation_AllModes()
    {
        const string code = """
            g:int <- 5
            del g
            g <- "hello"
            Assert.Equal("hello", g)
            """;

        RunAllThreeModes(code, "r06_del_annotation_clear.old8");
    }

    [Fact]
    public void R07_ReferenceNullAccepted_AllModes()
    {
        const string code = """
            class Person {
                public name:string <- "x"
            }

            s:string <- null
            p:Person <- null
            Assert.Equal("fallback", s ?? "fallback")
            Assert.Equal(true, p == null)
            """;

        RunAllThreeModes(code, "r07_reference_null.old8");
    }

    [Fact]
    public void R07_UnionWithValueTypeNull_ThrowsAllModes()
    {
        AssertAllThreeModesThrowTypeMismatch("""
            x:int|double <- null
            """, "r07_union_null.old8");
    }

    [Fact]
    public void R07_UnknownTypeNameNull_ThrowsAllModes()
    {
        AssertAllThreeModesThrowTypeMismatch("""
            y:NonExistentType <- null
            """, "r07_unknown_type_null.old8");
    }

    [Fact]
    public void R08_NullReceiverMemberWrite_ThrowsWithoutManagedNre_AllModes()
    {
        const string code = """
            class P {
                name <- ""
            }

            person <- P()
            func readPerson() -> object {
                return person
            }
            person <- null
            readPerson().name <- "Bob"
            """;

        var interp = new LangInterpreter();
        var interpreterError = Assert.ThrowsAny<Exception>(() =>
            interp.Build(code, "r08_null_receiver.old8").Run(interp.Manager));
        Assert.DoesNotContain("Object reference not set", interpreterError.Message);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(
            ilInterp.Build(code, "r08_null_receiver.old8"), "r08_null_receiver", ilInterp);
        var ilError = Unwrap(Assert.ThrowsAny<Exception>(ilAction));
        Assert.DoesNotContain("Object reference not set", ilError.Message);

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code, "r08_null_receiver.old8"));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        var vmError = Assert.ThrowsAny<Exception>(vm.Execute);
        Assert.DoesNotContain("Object reference not set", vmError.Message);
    }

    [Fact]
    public void R09_FieldArithAssign_WritesBackToInstance_AllModes()
    {
        const string code = """
            class F {
                calls <- 0
                func bump() -> int {
                    calls <- calls + 1
                    return calls
                }
            }

            f <- F()
            g <- F()
            Assert.Equal(1, f.bump())
            Assert.Equal(1, f.calls)
            Assert.Equal(1, g.bump())
            Assert.Equal(1, g.calls)
            Assert.Equal(1, f.calls)
            """;

        RunAllThreeModes(code, "r09_field_arith.old8");
    }

    [Fact]
    public void R11_NestedComprehension_AllModes()
    {
        const string code = """
            r <- [[y for y in [1, 2]] for x in [1, 2]]
            Assert.Equal(2, r.Length)
            Assert.Equal(2, r[0].Length)
            Assert.Equal(1, r[0][0])
            Assert.Equal(2, r[0][1])
            Assert.Equal(1, r[1][0])
            Assert.Equal(2, r[1][1])
            """;

        RunAllThreeModes(code, "r11_nested_comprehension.old8");
    }

    [Fact]
    public void R12_ComprehensionAsCallArgument_AllModes()
    {
        const string code = """
            Assert.Equal(3, [x + 1 for x in [1, 2, 3]].Length)
            n <- [x + 1 for x in [1, 2, 3]].Length
            Assert.Equal(3, n)
            """;

        RunAllThreeModes(code, "r12_comprehension_argument.old8");
    }

    [Fact]
    public void R13_StringForIn_YieldsLanguageStrings_AllModes()
    {
        const string code = """
            out <- ""
            for c in "hello" {
                out <- out + c.ToUpper()
            }
            Assert.Equal("HELLO", out)
            """;

        RunAllThreeModes(code, "r13_string_forin.old8");
    }

    [Fact]
    public void R10_NamedFunction_MemberAccessWithSameName_AllModes()
    {
        const string code = """
            class Box {
                get <- "ok"
            }

            func wrap(b: object) -> object {
                func get() -> object {
                    return b.get
                }
                return get()
            }

            Assert.Equal("ok", wrap(Box()))
            """;

        RunAllThreeModes(code, "r10_named_member_access.old8");
    }

    [Fact]
    public void R02_StringLockUnwrapMembers_AllModes()
    {
        const string code = """
            ls <- lock("abc")
            Assert.Equal("ABC", ls.Value.ToUpper())
            Assert.Equal("ABC", ls.Update((s: string) -> s.ToUpper()))
            """;

        RunAllThreeModes(code, "r02_lock_string_unwrap.old8");
    }

    [Fact]
    public void R02_DynamicReceiverLockIncrement_AllModes()
    {
        const string code = """
            func bump(l: object) -> int {
                return l.Increment()
            }
            lx <- lock(1)
            Assert.Equal(2, bump(lx))
            """;

        RunAllThreeModes(code, "r02_lock_dynamic_receiver.old8");
    }

    [Fact]
    public void R14_InnerParamShadowsOuterAnnotation_AllModes()
    {
        // 内层形参 x 与函数局部 x 同名：具名函数与 lambda 内层都不应继承外层注解，写入必须成功。
        const string code = """
            func outer() -> string {
                x:int <- 5
                func inner(x: object) -> string {
                    x <- getNull()
                    return "named-ok"
                }
                f <- (x: object) -> {
                    x <- getNull()
                    return "lambda-ok"
                }
                return inner("s") + "," + f("hi")
            }

            Assert.Equal("named-ok,lambda-ok", outer())
            """;

        RunAllThreeModes($"{GetNullFunc}\n{Indent(code)}", "r14_shadow_param.old8");
    }

    [Fact]
    public void R15_DelThenPlainRebindNull_Local_AllModes()
    {
        const string code = """
            func t() -> string {
                x:int <- 5
                del x
                x <- getNull()
                return x ?? "was-null"
            }

            Assert.Equal("was-null", t())
            """;

        RunAllThreeModes($"{GetNullFunc}\n{Indent(code)}", "r15_del_local_null.old8");
    }

    [Fact]
    public void R15_DelThenPlainRebindNull_PromotedGlobal_AllModes()
    {
        // readG 让 g 提升为运行期全局槽位：del 后槽位不再是强类型 int。
        const string code = """
            func readG() -> object {
                return g
            }

            g:int <- 5
            del g
            g <- getNull()
            PrintLine(readG())
            Assert.Equal("was-null", g ?? "was-null")
            """;

        RunAllThreeModes($"{GetNullFunc}\n{Indent(code)}", "r15_del_global_null.old8");
    }

    [Fact]
    public void R15_DeadBranchDelDoesNotClearAnnotation_AllModes()
    {
        // del 未执行（死分支），注解仍然有效：null 写入必须被拒绝。
        AssertAllThreeModesThrowTypeMismatch($$"""
            {{GetNullFunc}}

            g:int <- 5
            if false {
                del g
            }
            g <- getNull()
            """, "r15_dead_branch_del.old8");
    }

    [Fact]
    public void R15_AnnotatedRedeclarationAfterDel_RearmsGuard_AllModes()
    {
        // 无注解写入在 del 后放行；带注解的显式声明重新启用校验（readG 让 g 成为全局槽位）。
        AssertAllThreeModesThrowTypeMismatch($$"""
            {{GetNullFunc}}

            func readG() -> object {
                return g
            }

            g:int <- 5
            del g
            g <- getNull()
            Assert.Equal("was-null", readG() ?? "was-null")
            del g
            g:int <- getNull()
            """, "r15_redeclare_rearm.old8");
    }

    [Fact]
    public void R16_DynamicLockValueRead_AllModes()
    {
        // 静态类型为 object 的 lock() 包装器：.Value 必须解包为内层值。
        const string code = """
            func readVal(l: object) -> int {
                return l.Value
            }

            lx <- lock(7)
            Assert.Equal(7, readVal(lx))
            """;

        RunAllThreeModes(code, "r16_lock_dynamic_value.old8");
    }

    [Fact]
    public void R17_MethodFieldWriteNullCaughtInsideTry_AllModes()
    {
        // 字段写入的注解校验必须在赋值语句处抛出，才能被同一个 try/catch 捕获。
        const string code = """
            class C {
                public x:int <- 5
                func tryClear() -> string {
                    res <- "no-throw"
                    try {
                        x <- getNull()
                    } catch (e) {
                        res <- "caught:" + x.ToStr()
                    }
                    return res
                }
            }

            Assert.Equal("caught:5", C().tryClear())
            """;

        RunAllThreeModes($"{GetNullFunc}\n{Indent(code)}", "r17_field_trycatch.old8");
    }

    [Fact]
    public void R06_UnionAllValueMembers_RejectNull_AllModes()
    {
        AssertAllThreeModesThrowTypeMismatch("""
            x:int|double <- null
            """, "r06_union_value_null.old8");
    }

    [Fact]
    public void R06_UnionWithReferenceMember_AcceptsNull_AllModes()
    {
        // 联合类型任一成员接受 null 即接受；string 分支让 int|string 可空。
        const string code = """
            x:int|string <- null
            Assert.Equal("was-null", x ?? "was-null")
            """;

        RunAllThreeModes(code, "r06_union_mixed_null.old8");
    }

    [Fact]
    public void R18_GlobalDelDoesNotClearCapturedLocalAnnotation_AllModes()
    {
        // 顶层全局 x 的 del 不能污染闭包捕获的同名局部 x:int（第三轮复审 #2）。
        const string code = """
            func getNull() -> object {
                return null
            }

            x:int <- 1
            del x

            func outer() -> string {
                x:int <- 10
                f <- () -> { x <- getNull() }
                try {
                    f()
                    return "ACCEPTED-BUG"
                } catch (e) {
                    return "REJECTED:" + x.ToStr()
                }
            }

            r <- outer()
            Assert.Equal("REJECTED:10", r)
            """;

        RunAllThreeModes(code, "r18_vm_capture_cleared_scope.old8");
    }

    [Fact]
    public void R19_MethodParamShadowsField_SkipsFieldValidation_AllModes()
    {
        // 方法形参遮蔽同名字段时按形参处理，字段注解不参与校验，字段值保持不变（第三轮复审 #3）。
        const string code = """
            class C {
                public x:int <- 5

                func foo(x: object) -> string {
                    x <- null
                    return x ?? "ok"
                }
            }

            c <- C()
            Assert.Equal("ok", c.foo("hi"))
            Assert.Equal(5, c.x)
            """;

        RunAllThreeModes(code, "r19_field_param_shadow.old8");
    }

    [Fact]
    public void R20_DelThenRetypedRedeclaration_UsesNewAnnotation_AllModes()
    {
        // del 后换类型重声明 g:string，无注解写入 g <- null 必须按新注解放行（第三轮复审 #4）。
        const string code = """
            func getNull() -> object {
                return null
            }

            g:int <- 5

            func readG() -> object {
                return g
            }

            del g
            g:string <- "hi"
            g <- getNull()
            Assert.Equal("was-null", (readG() ?? "was-null").ToStr())
            """;

        RunAllThreeModes(code, "r20_redeclare_retag.old8");
    }

    [Fact]
    public void R21_NestedLambdaOrInitParamShadowsField_AllModes()
    {
        // 方法体内嵌套 lambda 形参、init 形参遮蔽同名类字段时按形参处理（第四轮复审 #1）。
        const string code = """
            class C {
                public x:int <- 5
                func run() -> string {
                    f <- (x: object) -> {
                        x <- null
                        return x ?? "ok"
                    }
                    return f("hi")
                }
            }

            class D {
                public x:int <- 5
                func init(x: object) {
                    x <- null
                }
            }

            c <- C()
            Assert.Equal("ok", c.run())
            Assert.Equal(5, c.x)
            d <- D("hi")
            Assert.Equal(5, d.x)
            """;

        RunAllThreeModes(code, "r21_nested_lambda_shadow.old8");
    }

    private static (System.Runtime.Loader.AssemblyLoadContext Context, Type EntryType) CompilePersistedDll(
        string code)
    {
        var path = Path.Combine(Path.GetTempPath(), $"o8r3_{Guid.NewGuid():N}.dll");
        var result = Old8Lang.Compiler.Persistence.PersistedIlCompiler.CompileToDll(code,
            new Old8Lang.Compiler.Persistence.DllCompilationOptions
            {
                OutputPath = path,
                OutputKind = Old8Lang.Compiler.Persistence.DllOutputKind.ClassLibrary,
                CopyRuntimeDependencies = false
            }, new LangInterpreter());
        Assert.True(result.Success, result.ErrorMessage);

        var context = new System.Runtime.Loader.AssemblyLoadContext(
            $"o8r3-{Guid.NewGuid():N}", isCollectible: true);
        var entryType = context.LoadFromAssemblyPath(path).GetType(result.EntryTypeFullName)!;
        return (context, entryType);
    }

    [Fact]
    public void R18_PersistedDll_DelThenRebindNullGlobal_Executes()
    {
        // 持久化 DLL 模式的全局 del 注解清除不能依赖内存态槽位（第三轮复审 #1）。
        const string code = """
            func getNull() -> object {
                return null
            }

            g:int <- 5

            func readG() -> object {
                return g
            }

            del g
            g <- getNull()
            """;

        var (context, entryType) = CompilePersistedDll(code);
        try
        {
            entryType.GetMethod("Execute")!.Invoke(null, []);
            Assert.Null(entryType.GetMethod("readG")!.Invoke(null, []));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void R20_PersistedDll_RetypedRedeclarationAfterDel_UsesNewAnnotation()
    {
        const string code = """
            func getNull() -> object {
                return null
            }

            g:int <- 5

            func readG() -> object {
                return g
            }

            del g
            g:string <- "hi"
            g <- getNull()
            """;

        var (context, entryType) = CompilePersistedDll(code);
        try
        {
            entryType.GetMethod("Execute")!.Invoke(null, []);
            Assert.Null(entryType.GetMethod("readG")!.Invoke(null, []));
        }
        finally
        {
            context.Unload();
        }
    }

    private static string Indent(string code) =>
        string.Join('\n', code.Split('\n').Select(line => line.Length == 0 ? line : "    " + line));
}
