namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>数值与运算符：溢出、除零、逻辑优先级与 <c>await</c> 结合。</summary>
/// <remarks>裁定依据见 changes/2026-12-23-语言契约测试体系/design.md §6。预期一律写正确行为，违反的模式单独登记。</remarks>
[Trait("Category", "Conformance")]
public class AdjudicatedOperatorTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        // 裁定 C4，原断言为各模式的旧结果：int 溢出一律报错。
        Contract.Error("SYN-OP-001-O1", "SYN-OP-001:int32_overflow_diff", """
            a <- 2147483647
            b <- a + 1
            PrintLine(b.ToStr())
            """, code: "OVERFLOW_ERROR", line: 2),

        // 裁定 C6，原断言为 false：and 高于 or。
        Contract.Ok("SYN-OP-003-P1", "SYN-OP-003:precedence_associativity", """
            a <- true or false and false
            PrintLine(a)
            """, "true")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Error("CMD-025-ADD", "SYN-OP-001:int32_overflow_diff", """
            a <- 2147483647
            PrintLine(a + 1)
            """, code: "OVERFLOW_ERROR", line: 2),

        Contract.Error("CMD-025-SUB", "SYN-OP-001:int32_overflow_diff", """
            a <- -2147483648
            PrintLine(a - 1)
            """, code: "OVERFLOW_ERROR", line: 2),

        Contract.Error("CMD-025-MUL", "SYN-OP-001:int32_overflow_diff", """
            a <- 65536
            PrintLine(a * a)
            """, code: "OVERFLOW_ERROR", line: 2),

        Contract.Error("CMD-025-NEG", "SYN-OP-001:int32_overflow_diff", """
            a <- -2147483648
            PrintLine(-a)
            """, code: "OVERFLOW_ERROR", line: 2),

        Contract.Error("CMD-025-DIV", "SYN-OP-001:int32_overflow_diff", """
            a <- -2147483648
            PrintLine(a / -1)
            """, code: "OVERFLOW_ERROR", line: 2),

        // 纯常量折叠边界：优化器不得把溢出的商或取负折成数值常量。
        Contract.Error("CMD-025-CONST-DIV", "SYN-OP-001:int32_overflow_diff", """
            PrintLine((-2147483648) / -1)
            """, code: "OVERFLOW_ERROR", line: 1),

        Contract.Error("CMD-025-CONST-NEG", "SYN-OP-001:int32_overflow_diff", """
            PrintLine(-(-2147483648))
            """, code: "OVERFLOW_ERROR", line: 1),

        Contract.Error("CMD-025-INC", "SYN-OP-004:normal", """
            a <- 2147483647
            a++
            PrintLine(a)
            """, code: "OVERFLOW_ERROR", line: 2),

        Contract.Error("CMD-025-DEC", "SYN-OP-004:normal", """
            a <- -2147483648
            a--
            PrintLine(a)
            """, code: "OVERFLOW_ERROR", line: 2),

        Contract.Error("CMD-025-CMP", "SYN-OP-009:boundary", """
            a <- 2147483647
            a +<- 1
            PrintLine(a)
            """, code: "OVERFLOW_ERROR", line: 2),

        // 溢出可被 try/catch 捕获。
        Contract.Ok("CMD-025-CATCH", "SYN-OP-001:int32_overflow_diff", """
            a <- 2147483647
            try {
                PrintLine(a + 1)
            } catch e:OverflowError {
                PrintLine(e.ErrorCode)
            }
            """, "OVERFLOW_ERROR"),


        // 原 P0 复现：捕获溢出后绑定保持，finally 执行，后续正常运算继续。
        Contract.Ok("CMD-025-REPLAY", "SYN-OP-001:int32_overflow_diff", """
            x <- 2147483646
            x <- x + 1
            PrintLine(x)
            try {
                x <- x + 1
            } catch e:OverflowError {
                PrintLine(e.ErrorCode)
            } finally {
                PrintLine("finally")
            }
            PrintLine(x)
            x <- x - 1
            PrintLine(x)
            PrintLine("after")
            """, """
            2147483647
            OVERFLOW_ERROR
            finally
            2147483647
            2147483646
            after
            """),

        // 范围内边界与混合 double / 字面量 double 不变。
        Contract.Ok("CMD-025-EDGE", "SYN-OP-001:int32_overflow_diff", """
            a <- -2147483647 - 1
            PrintLine(2147483646 + 1)
            PrintLine(-2147483647 - 1)
            PrintLine(-(-2147483647))
            PrintLine(46340 * 46340)
            PrintLine(a / 2)
            PrintLine(2147483647 + 1.0)
            PrintLine(2147483648 is double)
            """, """
            2147483647
            -2147483648
            2147483647
            2147395600
            -1073741824
            2147483648
            true
            """),

        // 写入失败不改绑定；复合赋值、自增自减与 catch/finally 行为一致。
        Contract.Ok("CMD-025-STATE", "SYN-OP-001:int32_overflow_diff", """
            a <- 2147483647
            try { a <- a + 1 } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + a.ToStr()) } finally { PrintLine("f1") }
            try { a +<- 1 } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + a.ToStr()) } finally { PrintLine("f2") }
            try { a++ } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + a.ToStr()) } finally { PrintLine("f3") }
            r <- 0
            try { r <- a++ } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + a.ToStr()) } finally { PrintLine("f3b") }
            PrintLine(r)
            b <- -2147483648
            try { b-- } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + b.ToStr()) } finally { PrintLine("f4") }
            try { b -<- 1 } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + b.ToStr()) } finally { PrintLine("f5") }
            c <- 65536
            try { c *<- 65536 } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + c.ToStr()) } finally { PrintLine("f6") }
            d <- -2147483648
            try { d /<- -1 } catch e:OverflowError { PrintLine(e.ErrorCode + ":" + d.ToStr()) } finally { PrintLine("f7") }
            e <- 10
            e %<- 3
            PrintLine(e)
            PrintLine(a)
            PrintLine(b)
            PrintLine(c)
            PrintLine(d)
            """, """
            OVERFLOW_ERROR:2147483647
            f1
            OVERFLOW_ERROR:2147483647
            f2
            OVERFLOW_ERROR:2147483647
            f3
            OVERFLOW_ERROR:2147483647
            f3b
            0
            OVERFLOW_ERROR:-2147483648
            f4
            OVERFLOW_ERROR:-2147483648
            f5
            OVERFLOW_ERROR:65536
            f6
            OVERFLOW_ERROR:-2147483648
            f7
            1
            2147483647
            -2147483648
            65536
            -2147483648
            """),

        // 不变的部分：超出范围的字面量仍为 double，混合运算得 double，double 溢出仍为 Infinity。
        Contract.Ok("CMD-025-KEEP", "SYN-OP-001:int32_overflow_diff", """
            PrintLine((2147483648 is double).ToStr())
            a <- 2147483647
            PrintLine(a + 1.0)
            b <- 1.7976931348623157E+308
            PrintLine(b * 10.0)
            """, """
            true
            2147483648
            Infinity
            """),

        Contract.Error("CMD-026-POW", "SYN-OP-001:int32_overflow_diff", """
            a <- 2
            PrintLine(a ^ 40)
            """, code: "OVERFLOW_ERROR", line: 2)
            .KnownDefect("CMD-026", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-026", ExecutionMode.Vm),

        Contract.Error("CMD-026-SUM", "API-INS-053:boundary", """
            a <- {2147483647, 1}
            PrintLine(a.Sum())
            """, code: "OVERFLOW_ERROR", line: 2)
            .KnownDefect("CMD-026", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-026", ExecutionMode.Vm),

        Contract.Error("CMD-027-INT-DBL", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine("start")
            PrintLine(7 / 0.0)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-027", ExecutionMode.Vm),

        Contract.Error("CMD-027-DBL-INT", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine("start")
            PrintLine(7.5 / 0)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-027", ExecutionMode.Vm),

        Contract.Error("CMD-027-DBL-DBL", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine("start")
            PrintLine(7.5 / 0.0)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-027", ExecutionMode.Vm),

        Contract.Error("CMD-027-NEG-ZERO", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine("start")
            PrintLine(7.5 / -0.0)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-027", ExecutionMode.Vm),

        Contract.Error("CMD-027-MOD-INT-DBL", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine("start")
            PrintLine(7 % 0.0)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-027", ExecutionMode.Il),

        Contract.Error("CMD-027-MOD-DBL-INT", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine("start")
            PrintLine(7.5 % 0)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-027", ExecutionMode.Il),

        Contract.Error("CMD-027-MOD-DBL-DBL", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine("start")
            PrintLine(7.5 % 0.0)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-027", ExecutionMode.Il)
            .KnownDefect("CMD-027", ExecutionMode.Vm),

        Contract.Ok("CMD-028-AND-OR", "SYN-OP-003:precedence_associativity", """
            PrintLine(true or false and false)
            """, "true")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Ok("CMD-028-XOR-OR", "SYN-OP-003:precedence_associativity", """
            PrintLine(true or true xor true)
            """, "true")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Ok("CMD-028-XOR-AND", "SYN-OP-003:precedence_associativity", """
            PrintLine(true xor true and false)
            """, "true")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Ok("CMD-028-SHORT", "SYN-OP-003:short_circuit_side_effect", """
            func f() {
                PrintLine("called")
                return true
            }
            PrintLine(true or f() and f())
            """, "true")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Ok("CMD-028-IF", "SYN-CTL-003:normal", """
            a <- true
            if a or false and false {
                PrintLine("then")
            } else {
                PrintLine("else")
            }
            """, "then")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Ok("CMD-028-WHERE", "SYN-OP-003:precedence_associativity", """
            a <- true
            try {
                throw ValueError("x")
            } catch e:ValueError where a or false and false {
                PrintLine("caught")
            } catch e {
                PrintLine("other")
            }
            """, "caught")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Ok("CMD-028-PREDICATE", "SYN-FN-007:normal", """
            func f(x:int):int
                requires { x > 0 or x == 0 and x < 0 }
            {
                return x
            }
            PrintLine(f(1))
            """, "1")
            .KnownDefect("CMD-028", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-028", ExecutionMode.Vm),

        Contract.Ok("CMD-029-MEMBER", "SYN-ERR-004:compound_expr_await", """
            class A {
                func b(n) { return Task.FromResult([n, n + 1]) }
            }
            a <- A()
            PrintLine(await a.b(1)[1] + 1)
            """, "3")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Ok("CMD-029-LT", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(await v(3) < 5)
            """, "true")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Ok("CMD-029-ADD", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(await v(3) + 1)
            """, "4")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Ok("CMD-029-EQ", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(await v(3) == 3)
            """, "true")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Ok("CMD-029-NEG", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(-await v(3))
            """, "-3"),

        Contract.Ok("CMD-029-INDEX", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(await v([1, 2])[0] + 1)
            """, "2")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Ok("CMD-029-POW", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(await v(2) ^ 3)
            """, "8")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Ok("CMD-029-COALESCE", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(await v(null) ?? 7)
            """, "7")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Ok("CMD-029-TERNARY", "SYN-ERR-004:compound_expr_await", """
            async func v(x) { return x }
            PrintLine(await v(true) ? "y" : "n")
            """, "y")
            .KnownDefect("CMD-029", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-029", ExecutionMode.Vm),

        Contract.Error("CMD-032-DBL", "SYN-OP-001:div_mod_zero_negative", """
            a <- 0.0
            PrintLine(a ^ -1)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-032", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-032", ExecutionMode.Vm),

        Contract.Error("CMD-032-INT", "SYN-OP-001:div_mod_zero_negative", """
            a <- 0
            PrintLine(a ^ -1)
            """, code: "ZERO_DIVISION_ERROR", line: 2)
            .KnownDefect("CMD-032", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-032", ExecutionMode.Vm),

        Contract.Ok("CMD-035-DIV", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine(1.0 / 0.0000001)
            """, "10000000")
            .KnownDefect("CMD-035", ExecutionMode.Interpreter),

        Contract.Ok("CMD-035-MOD", "SYN-OP-001:div_mod_zero_negative", """
            PrintLine((1.0 % 0.0000001) < 0.0000001)
            """, "true")
            .KnownDefect("CMD-035", ExecutionMode.Interpreter, ExecutionMode.Il),

        // 错误行号应为运算所在行，解释器给出的是操作数的定义行。
        Contract.Error("CMD-038-DIV", "SYN-OP-001:div_mod_zero_negative", """
            x <- 7
            y <- 0
            PrintLine("start")
            z <- x / y
            """, code: "ZERO_DIVISION_ERROR", line: 4)
            .KnownDefect("CMD-038", ExecutionMode.Interpreter),

        Contract.Ok("CMD-043-ENUM", "SYN-OOP-007:auto_and_explicit_values", """
            enum C { A, B, D }
            PrintLine(7 / C.D)
            PrintLine(7 % C.D)
            """, """
            3
            1
            """)
            .KnownDefect("CMD-043", ExecutionMode.Vm),

        // 由随机对比发现：下标中的冒号被当成切片。
        Contract.Ok("CMD-094-LITERAL-INDEX", "SYN-OP-008:normal", """
            func f() {
                return [7, 8][(true ? 1 : 0)]
            }
            PrintLine(f())
            """, "8")
            .KnownDefect("CMD-094", ExecutionMode.Interpreter, ExecutionMode.Il)
            .KnownDefect("CMD-094", ExecutionMode.Vm),

        Contract.Ok("CMD-052-NAN", "SYN-OP-001:type_combinations", """
            a <- 1.7976931348623157E+308 * 10.0
            b <- -a
            PrintLine(a + b)
            """, "NaN")
            .KnownDefect("CMD-052", ExecutionMode.Interpreter, ExecutionMode.Il)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Adjudicated(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
