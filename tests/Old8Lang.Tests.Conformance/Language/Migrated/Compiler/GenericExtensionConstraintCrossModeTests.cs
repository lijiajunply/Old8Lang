using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 带约束的泛型扩展方法的三模式契约：
/// <list type="bullet">
/// <item>约束满足时三种模式都能调用扩展方法并得到相同结果；</item>
/// <item>约束不满足时三种模式都抛可捕获的语言层 TYPE_ERROR 约束诊断；</item>
/// <item>虚拟机注册的扩展方法只留在 VM 私有表里，不污染同进程后续的解释器 / IL 运行。</item>
/// </list>
/// </summary>
/// <remarks>
/// 用例依赖全局实例方法表在不同模式间的可观察状态（这正是缺陷所在），
/// 因此与扩展方法解释器用例一起放进 Sequential 集合，避免并行注册互相干扰。
/// </remarks>
public class GenericExtensionConstraintCrossModeTests
{
    /// <summary>约束满足：struct 约束 + int 列表。</summary>
    private const string SatisfiedListCode = """
        extension list<T: struct> {
            func crossModeConstrainedSum() -> int {
                total <- 0
                for item in this {
                    total <- total + item
                }
                return total
            }
        }
        values <- {1, 2, 3}
        result <- values.crossModeConstrainedSum()
        """;

    /// <summary>约束不满足：struct 约束 + string 列表。</summary>
    private const string ViolatedListCode = """
        extension list<T: struct> {
            func crossModeConstrainedReject() -> int {
                return 0
            }
        }
        values <- {"a", "b"}
        result <- values.crossModeConstrainedReject()
        """;

    /// <summary>约束满足：struct 约束 + 数组目标。</summary>
    private const string SatisfiedArrayCode = """
        extension array<T: struct> {
            func crossModeArrayFirst() -> int {
                return this[0]
            }
        }
        values <- [4, 5]
        result <- values.crossModeArrayFirst()
        """;

    /// <summary>约束不满足：struct 约束 + 字符串数组。</summary>
    private const string ViolatedArrayCode = """
        extension array<T: struct> {
            func crossModeArrayReject() -> int {
                return 0
            }
        }
        values <- ["a", "b"]
        result <- values.crossModeArrayReject()
        """;

    [Fact]
    public void ConstrainedGenericListExtension_Satisfied_SameResultInAllThreeModes()
    {
        // 先跑 VM，再跑解释器与 IL：覆盖「VM 扩展注册污染全局实例方法表」的顺序。
        Assert.Equal(6, RunVm(SatisfiedListCode));
        Assert.Equal(6, RunInterpreter(SatisfiedListCode));
        Assert.Equal(6, RunIl(SatisfiedListCode));
    }

    [Fact]
    public void ConstrainedGenericArrayExtension_Satisfied_SameResultInAllThreeModes()
    {
        Assert.Equal(4, RunVm(SatisfiedArrayCode));
        Assert.Equal(4, RunInterpreter(SatisfiedArrayCode));
        Assert.Equal(4, RunIl(SatisfiedArrayCode));
    }

    [Fact]
    public void ConstrainedGenericListExtension_Violated_ThrowsCatchableTypeErrorInAllThreeModes()
    {
        AssertConstraintTypeError(static () => RunVm(ViolatedListCode));
        AssertConstraintTypeError(static () => RunInterpreter(ViolatedListCode));
        AssertConstraintTypeError(static () => RunIl(ViolatedListCode));
    }

    [Fact]
    public void ConstrainedGenericArrayExtension_Violated_ThrowsCatchableTypeErrorInAllThreeModes()
    {
        AssertConstraintTypeError(static () => RunVm(ViolatedArrayCode));
        AssertConstraintTypeError(static () => RunInterpreter(ViolatedArrayCode));
        AssertConstraintTypeError(static () => RunIl(ViolatedArrayCode));
    }

    /// <summary>
    /// 回归：同一进程内先执行虚拟机版本，再执行解释器 / IL 版本，后两者仍必须能执行扩展方法。
    /// </summary>
    [Fact]
    public void VmExtensionRegistration_DoesNotLeakIntoInterpreterOrIl()
    {
        const string code = """
            extension list<T: struct> {
                func crossModePollutionPick() -> int {
                    return this[0]
                }
            }
            values <- {7, 8}
            result <- values.crossModePollutionPick()
            """;

        Assert.Equal(7, RunVm(code));
        Assert.Equal(7, RunInterpreter(code));
        Assert.Equal(7, RunIl(code));
    }

    private static void AssertConstraintTypeError(Action action)
    {
        var exception = Assert.ThrowsAny<Old8Exception>(action);
        Assert.Equal("TYPE_ERROR", exception.ErrorCode);
        Assert.Contains("约束", exception.Message);
    }

    private static long RunInterpreter(string code) => RunResult(ExecutionMode.Interpreter, code);

    private static long RunIl(string code) => RunResult(ExecutionMode.Il, code);

    private static long RunVm(string code) => RunResult(ExecutionMode.Vm, code);

    private static long RunResult(ExecutionMode mode, string code)
    {
        var output = MigratedConformanceBridge.ThrowingRun(mode, code + "\nPrintLine(result)");
        return long.Parse(output.Trim());
    }
}
