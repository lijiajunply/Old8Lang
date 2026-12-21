using Old8Lang.Bytecode;
using Old8Lang.Debugging;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 跨模式缺陷回归中只能按后端机制验证的保留片段：
/// IL 编译期契约、越界序列化执行路径与 IL 专有调试输出。
/// </summary>
public class CrossModeDefectsRetainedTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            bytecode.WriteTo(writer);
        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        var reloaded = BytecodeFile.ReadFrom(reader);
        new VM(reloaded).Execute();
    }

    [Theory]
    [InlineData("[1~10:1.5]", "范围步长必须是整数")]
    [InlineData("[1~'Z']", "范围端点必须同为整数或同为字符")]
    public void RangesRejectNonIntegerStepAndMixedEndpoints(string expression, string message)
    {
        var code = $"values <- {expression}";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() => ast.Run(interpreter.Manager)).Message);

        var ilInterpreter = new LangInterpreter();
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)()).Message);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute()).Message);
    }

    [Fact]
    public void SteppedRange_AwaitsStepInIlMode()
    {
        const string code = """
            async func getStep() -> int {
                await Task.Delay(1)
                return 2
            }

            async func checkRange() -> int {
                values <- [1~10:await getStep()]
                Assert.Equal(5, values.Length)
                return values[4]
            }

            result <- checkRange()
            result.Wait()
            Assert.Equal(9, result.Result)
            """;
        var interpreter = new LangInterpreter();

        Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "test", interpreter)();
    }

    [Fact]
    public void CollectionTypeAnnotation_NestedAndDictionaryRejectedAcrossAllThreeModes()
    {
        var invalidSnippets = new[]
        {
            @"nested: list<list<int>> <- {{1, 2}, {3, ""bad""}}",
            @"mapping: dict<string, int> <- {""a"": 1, ""b"": ""bad""}"
        };

        foreach (var code in invalidSnippets)
        {
            // Interpreter rejects with TypeError
            var interp = new LangInterpreter();
            Assert.Throws<TypeError>(() => interp.Build(code).Run(interp.Manager));

            // IL rejects at compile time (CompilerException / TypeError)
            var ilInterp = new LangInterpreter();
            Assert.ThrowsAny<Exception>(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)());

            // VM rejects at runtime
            var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
            Assert.ThrowsAny<Exception>(() => vm.Execute());
        }
    }

    [Fact]
    public void GenericFunction_RecursiveImplicitCalls_WorkAcrossAllThreeModes()
    {
        // IL 对递归泛型特化会打印 [DEBUG] Reusing existing specialization，仅保留递归路径。
        RunAllThreeModes("""
            func countDown<T>(a:T, b:T) -> T {
                if a <= 0 {
                    return b
                }
                return countDown(a - 1, b)
            }

            Assert.Equal(7, countDown(3, 7))
            """);
    }

    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    /// <summary>三模式统一拒绝：返回各模式抛出的（已展开包装层的）异常消息。</summary>
    private static (string Interpreter, string Il, string Vm) CaptureAllThreeModeErrors(string code)
    {
        var interp = new LangInterpreter();
        var interpreterMessage = Unwrap(Assert.ThrowsAny<Exception>(() =>
            interp.Build(code).Run(interp.Manager))).Message;

        var ilInterp = new LangInterpreter();
        var ilMessage = Unwrap(Assert.ThrowsAny<Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)())).Message;

        // VM 的编译期校验发生在 BytecodeCompiler.Compile，与执行一起纳入断言范围。
        var vmMessage = Unwrap(Assert.ThrowsAny<Exception>(() =>
        {
            var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
            vm.Execute();
        })).Message;

        return (interpreterMessage, ilMessage, vmMessage);
    }

    [Fact]
    public void UnknownTypeAnnotation_NonNullValue_RejectedAcrossAllThreeModes()
    {
        // 无法解析的类型注解不能被 IL 静默降级成 object；三模式都要在声明赋值点报类型不匹配。
        const string code = """
            y:NonExistentType <- 1
            PrintLine("accepted")
            """;

        var (interpreterMessage, ilMessage, vmMessage) = CaptureAllThreeModeErrors(code);

        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            Assert.Contains("NonExistentType", message);
            Assert.Contains("类型不匹配", message);
        }
    }

    [Fact]
    public void ReferenceCollectionAnnotations_AcceptNull_AcrossAllThreeModes()
    {
        // G1：列表/数组/字典注解属引用类型，`<- null` 与 string/用户类一致接受。
        RunAllThreeModes("""
            l:list<int> <- null
            a:array<int> <- null
            d:dict<string, int> <- null
            Assert.Equal(true, l == null)
            Assert.Equal(true, a == null)
            Assert.Equal(true, d == null)
            """);
    }

    [Fact]
    public void AnnotatedLocalWriteBack_BlockAndClosure_RejectedAndKeepsValue_AcrossAllThreeModes()
    {
        // 无注解写入也要遵守绑定注解：块作用域与闭包捕获槽都在写槽前拒绝，恢复后保持原值。
        RunAllThreeModes("""
            func testBlock() -> int {
                x:int <- 1
                try {
                    x <- "bad"
                    return -1
                } catch (e) {
                    return x
                }
            }

            func testClosure() -> int {
                x:int <- 5
                g <- () -> {
                    x <- "s"
                }
                try {
                    g()
                    return -1
                } catch (e) {
                    return x
                }
            }

            // 先落局部再断言：这里顺带锁定「catch 恢复后保持旧值」这一契约；
            // 直接内联的实参顺序由 AnnotatedLocalWriteBack_InlineCallArgument_NoOperandStackResidue 覆盖。
            blockValue <- testBlock()
            closureValue <- testClosure()
            Assert.Equal(1, blockValue)
            Assert.Equal(5, closureValue)
            """);
    }

    [Fact]
    public void AnnotatedLocalWriteBack_InlineCallArgument_NoOperandStackResidue()
    {
        // 守卫类异常在同函数 catch 后展开时，必须先把求值栈截断回帧入口深度再进 catch；
        // 否则异常前压入的临时值会滞留在调用方已压入的操作数之上，让内联调用读到错位实参。
        // 这里把带守卫的调用直接作为两参函数的第二个实参，一旦残留就无法通过断言。
        RunAllThreeModes("""
            func withWriteBackGuard() -> int {
                x:int <- 1
                try {
                    x <- "bad"
                    return -1
                } catch (e) {
                    return x
                }
            }

            func withReturnGuard() -> int {
                try {
                    return "bad"
                } catch (e) {
                    return 2
                }
            }

            func withGuardedArgument() -> int {
                ref:int <- 3
                f <- (v:string) -> {
                    ref <- v
                }
                try {
                    f("bad")
                    return -1
                } catch (e) {
                    return ref
                }
            }

            Assert.Equal(1, withWriteBackGuard())
            Assert.Equal(2, withReturnGuard())
            Assert.Equal(3, withGuardedArgument())
            PrintLine("inline-call-ok")
            """);
    }

    [Fact]
    public void AnnotatedLocalWriteBack_Uncaught_ThrowsTypeMismatchInAllModes()
    {
        const string code = """
            func explode() -> void {
                x:int <- 1
                x <- "bad"
            }
            explode()
            """;

        var (interpreterMessage, ilMessage, vmMessage) = CaptureAllThreeModeErrors(code);

        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            // 三种模式的措辞不同（解释器/IL：「类型不匹配: 期望 int…变量 'x' 赋值类型不匹配」，
            // VM：「变量 'x' 类型不匹配: 期望 int」），只统一断言指向变量 x 的类型不匹配。
            Assert.Contains("类型不匹配", message);
            Assert.Contains("'x'", message);
        }
    }

    [Fact]
    public void NonBooleanIfCondition_RejectedAcrossAllThreeModes()
    {
        // if / elif 条件是严格布尔：整数字面量不再隐式判真，三模式都报类型错误。
        const string code = """
            if 1 {
                PrintLine("truthy")
            }
            """;

        var (interpreterMessage, ilMessage, vmMessage) = CaptureAllThreeModeErrors(code);

        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            Assert.Contains("布尔", message);
        }
    }

    [Fact]
    public void ExtraPositionalArgument_RejectedAcrossAllThreeModes()
    {
        // 多余实参不再被静默忽略：解释器/VM 在运行期报参数量错误，IL 在编译期报（阶段差异为文档既定项）。
        const string code = """
            func f(a:int) -> int {
                return a
            }
            f(1, 2)
            """;

        var (interpreterMessage, ilMessage, vmMessage) = CaptureAllThreeModeErrors(code);

        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            Assert.Contains("参数", message);
            Assert.Contains("2", message);
        }
    }

    [Fact]
    public void ConstReassignment_ThrowsStructuredTypeError_AcrossAllThreeModes()
    {
        // 只读重赋值在三种模式都必须是带 TYPE_ERROR 码的语言异常，而不是宿主 VmException。
        const string code = """
            ro : const <- 1;
            ro <- 2
            """;

        var interpreter = new LangInterpreter();
        var interpreterError = Assert.IsAssignableFrom<Old8Exception>(Assert.ThrowsAny<Exception>(() =>
            interpreter.Build(code).Run(interpreter.Manager)));
        Assert.Equal("TYPE_ERROR", interpreterError.ErrorCode);

        var ilInterpreter = new LangInterpreter();
        var ilError = Assert.IsAssignableFrom<Old8Exception>(Assert.ThrowsAny<Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)()));
        Assert.Equal("TYPE_ERROR", ilError.ErrorCode);

        var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        var vmError = Assert.IsAssignableFrom<Old8Exception>(Assert.ThrowsAny<Exception>(() => vm.Execute()));
        Assert.Equal("TYPE_ERROR", vmError.ErrorCode);
    }

    [Fact]
    public void ConstTarget_InFixedPositionDestructuring_RejectedAcrossAllThreeModes()
    {
        // const 变量不可经由解构重赋值：解释器/IL/VM 都必须报错，不允许静默成功。
        const string code = """
            c : const <- 1;
            [c] <- [2];
            """;

        var (interpreterMessage, ilMessage, vmMessage) = CaptureAllThreeModeErrors(code);

        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            Assert.Contains("不能修改", message);
            Assert.Contains("c", message);
        }
    }

    [Fact]
    public void ConstTarget_InObjectDestructuring_RejectedAcrossAllThreeModes()
    {
        // 对象解构的别名目标同样不能覆盖 const 绑定。
        const string code = """
            class Person {
                name <- ""
            }
            person <- Person()
            person.name <- "Bob"
            c : const <- "orig";
            {name: c} <- person
            """;

        var (interpreterMessage, ilMessage, vmMessage) = CaptureAllThreeModeErrors(code);

        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            Assert.Contains("不能修改", message);
            Assert.Contains("c", message);
        }
    }

    [Fact]
    public void VmMultiElementTuple_HostObservationIsFlat()
    {
        // VM 运行时仍用右嵌套 Tuple，但宿主观察与调试访问必须按语言层元素展开（T037）。
        const string code = "tup <- (7, \"ok\", true)\nPrintLine(tup.Count())";
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var vm = new VM(bytecode);
        vm.Execute();

        var tuple = vm.GetGlobalVariables()["tup"]!;
        Assert.True(TupleElementStore.TryGetElements(tuple, out var elements));
        Assert.Equal(3, elements!.Length);
        Assert.Equal(7, elements[0]);
        Assert.Equal("ok", elements[1]);
        Assert.Equal(true, elements[2]);

        Assert.True(DebugValueAccess.TryGetLength(tuple, out var length));
        Assert.Equal(3, length);
        Assert.True(DebugValueAccess.TryGetIndex(tuple, 2, out var third));
        Assert.Equal(true, third);
    }

    [Fact]
    public void BuiltInComparableConstraint_AcceptsScalarTypeArgumentsInAllModes()
    {
        // T173：where T: IComparable 必须识别内建标量的可比性，VM 不能只做约束名相等比较。
        const string code = """
            func maxOf<T>(a:T, b:T) -> T where T: IComparable {
                if a > b {
                    return a
                }
                return b
            }
            Assert.Equal(20, maxOf<int>(10, 20))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void VmGenericInference_AcceptsClassConstructorArgument()
    {
        // T045：VM 需要从类构造实参推断类型参数，与解释器/IL 一致。
        const string code = """
            class Widget {
                public name <- "w"
            }
            func keepRef<T>(item:T) -> T where T: class {
                return item
            }
            w <- keepRef(Widget())
            Assert.Equal("w", w.name)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void VmGenericHigherOrderFunction_AcceptsLambdaPredicate()
    {
        // T174：泛型形参出现在函数类型注解里时，VM 不能把它当成默认值表达式。
        const string code = """
            func filterList<T>(items:list<T>, predicate:(T) -> bool) -> list<T> {
                result <- {}
                i <- 0
                while i < items.Count() {
                    item <- items[i]
                    if predicate(item) {
                        result.Add(item)
                    }
                    i <- i + 1
                }
                return result
            }
            numbers <- {1, 2, 3, 4, 5, 6}
            evens <- filterList<int>(numbers, (x:int) -> x % 2 == 0)
            Assert.Equal(3, evens.Count())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void GenericConstraintViolation_ThrowsStructuredTypeError()
    {
        // T044：约束不满足必须是结构化语言错误；解释器在运行期可被语言层捕获，IL/VM 为编译阶段同码错误。
        const string code = """
            func keepRef<T>(item:T) -> T where T: class {
                return item
            }
            r <- keepRef<int>(5)
            """;

        var interpreter = new LangInterpreter();
        Assert.Throws<TypeError>(() => interpreter.Build(code).Run(interpreter.Manager));

        var (interpreterMessage, ilMessage, vmMessage) = CaptureAllThreeModeErrors(code);
        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            Assert.Contains("TYPE_ERROR", message);
            Assert.Contains("class 约束", message);
        }
    }

    [Fact]
    public void LoopAccumulator_WithObjectTypedAdd_KeepsValueAcrossIterationsInIl()
    {
        // T041：循环体分支里换槽的迁移必须在循环入口前完成，不能每轮把累加值重置回 0。
        const string code = """
            d <- {"a": 1, "b": 2}
            total <- 0
            for k, v in d {
                if true {
                    total <- total + v
                }
            }
            Assert.Equal(3, total)

            t <- 0
            for v in {1, 2} {
                if true {
                    t <- t + v
                }
            }
            Assert.Equal(3, t)
            """;

        RunAllThreeModes(code);
    }

    private static void AssertErrorCodeInAllThreeModes(string code, string expectedCode)
    {
        var interpreterError = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        });
        Assert.Equal(expectedCode, interpreterError.ErrorCode);

        var ilError = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var ilInterp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();
        });
        Assert.Equal(expectedCode, ilError.ErrorCode);

        var vmError = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
            new VM(bytecode).Execute();
        });
        Assert.Equal(expectedCode, vmError.ErrorCode);
    }

    [Theory]
    [InlineData("PrintLine(noSuchGlobalFunction())", "NAME_ERROR")]
    [InlineData("PrintLine(int(\"abc\"))", "CAST_ERROR")]
    [InlineData("t <- GetType(\"NoSuchType_ZZZ\")\nPrintLine(t)", "INVALID_OPERATION_ERROR")]
    [InlineData("x <- null\nx.NoSuchMethod()", "NULL_REFERENCE_ERROR")]
    [InlineData("x <- null\nPrintLine(x[0])", "NULL_REFERENCE_ERROR")]
    [InlineData("t <- (1, 2).Slice(1, 1)\nPrintLine(t.First())", "INVALID_OPERATION_ERROR")]
    [InlineData("t <- (1, 2).Slice(1, 1)\nPrintLine(t.ElementAt(0))", "INDEX_ERROR")]
    [InlineData("PrintLine(\"####\".FromBase64())", "INVALID_OPERATION_ERROR")]
    [InlineData("PrintLine(\"abc\".Repeat(-1))", "INVALID_OPERATION_ERROR")]
    [InlineData("PrintLine((-4).Sqrt())", "INVALID_OPERATION_ERROR")]
    [InlineData("PrintLine((-1).ToChar())", "CAST_ERROR")]
    [InlineData("r <- match 99 { case 1 -> \"one\"\n case 2 -> \"two\" }\nPrintLine(r)", "INVALID_OPERATION_ERROR")]
    public void StructuredErrorContracts_AreConsistentAcrossModes(string code, string expectedCode)
    {
        AssertErrorCodeInAllThreeModes(code, expectedCode);
    }

    [Fact]
    public void DoubleEquality_IsExactAcrossModes()
    {
        // 0.1 + 0.2 与 0.3 的二进制表示不同，严格相等必须为 false；整数与浮点按数值比较。
        const string code = """
            a <- 0.1 + 0.2
            Assert.Equal(false, a == 0.3)
            Assert.Equal(true, 3 == 3.0)
            Assert.Equal(true, 3.0 <= 3)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ToInt_ReportsIntTypeAcrossModes()
    {
        const string code = """
            Assert.Equal(true, TypeOf((42).ToInt()) == "Int")
            Assert.Equal(true, TypeOf((-7).ToInt()) == "Int")
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void NullReturn_AcceptedForReferenceAnnotations_AcrossAllThreeModes()
    {
        // 用户类、字符串与容器注解都是引用类型，返回 null 与声明赋值点的 null 契约一致；
        // 非可空值类型（int 等）仍报 TYPE_ERROR。
        const string code = """
            class Box {
                public v:int <- 1
                public static func make() -> Box { return null }
            }

            func makeString() -> string { return null }
            func makeList() -> list { return null }

            Assert.Equal(true, Box.make() == null)
            Assert.Equal(true, makeString() == null)
            Assert.Equal(true, makeList() == null)

            x:Box <- null
            Assert.Equal(true, x == null)
            """;

        RunAllThreeModes(code);
    }
}
