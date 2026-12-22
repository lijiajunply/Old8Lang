using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// IL 后端运算符与注解赋值的类型安全回归（批次 13）。
/// </summary>
/// <remarks>
/// 这些用例的共同契约：非法运算、注解不匹配与可选链后的空接收者都必须是语言层
/// <see cref="Old8Exception"/>（可被 <c>try/catch</c> 捕获），不能再返回垃圾整数或泄漏宿主异常。
/// 每个用例都跑解释器、IL、虚拟机三种模式，并核对错误码与关键诊断片段。
/// </remarks>
public class IlOperatorSafetyTests
{
    private static void RunAllThreeModes(string code)
    {
        MigratedConformanceBridge.VerifyAllModes(code);
    }

    /// <summary>三种模式都必须抛出同码语言错误，且诊断里带指定片段。</summary>
    private static void AssertAllThreeModesRaise(string code, string expectedCode, string messageFragment)
    {
        var interpError = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
        Assert.Equal(expectedCode, interpError.ErrorCode);
        Assert.Contains(messageFragment, interpError.Message);

        var ilError = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code));
        Assert.Equal(expectedCode, ilError.ErrorCode);
        Assert.Contains(messageFragment, ilError.Message);

        var vmError = MigratedConformanceBridge.RunOutcome(ExecutionMode.Vm, code).Error;
        Assert.NotNull(vmError);
        Assert.Contains(messageFragment, vmError.Message);
        // 虚拟机对部分运行期检查会包一层 VmException；是语言异常时继续核对错误码。
        if (vmError is Old8Exception vmLangError)
            Assert.Equal(expectedCode, vmLangError.ErrorCode);
    }

    [Theory]
    // ++ 是 +1 的语法糖，落在加法路径上；字符串拼接必须保持可用。
    [InlineData("value <- true++", "INVALID_OPERATION_ERROR", "加法")]
    [InlineData("value <- [1, 2]++", "INVALID_OPERATION_ERROR", "加法")]
    public void IncrementOnBoolAndList_RaisesLanguageError(string code, string expectedCode, string fragment)
        => AssertAllThreeModesRaise(code, expectedCode, fragment);

    [Fact]
    public void StringConcatAndListAddition_KeepWorking()
    {
        RunAllThreeModes("""
            text <- "ab" + "cd"
            Assert.Equal("abcd", text)
            numbers <- [1, 2] + [3]
            Assert.Equal(3, numbers.Length)
            """);
    }

    [Fact]
    public void DictionaryAddition_RaisesLanguageError()
        => AssertAllThreeModesRaise("""value <- {"a": 1} + {"b": 2}""",
            "INVALID_OPERATION_ERROR", "加法");

    [Theory]
    [InlineData("""value <- "hello" - 1""", "INVALID_OPERATION_ERROR", "减法")]
    [InlineData("""value <- "hello" / 2""", "INVALID_OPERATION_ERROR", "除法")]
    [InlineData("value <- [1] + {2}", "INVALID_OPERATION_ERROR", "加法")]
    public void InvalidArithmeticOnStringsAndMixedCollections_RaisesLanguageError(
        string code, string expectedCode, string fragment)
        => AssertAllThreeModesRaise(code, expectedCode, fragment);

    [Theory]
    [InlineData("value <- true + 1", "INVALID_OPERATION_ERROR", "加法")]
    [InlineData("""value <- "hello" < 5""", "INVALID_OPERATION_ERROR", "比较")]
    [InlineData("""value <- "hello" >= 5""", "INVALID_OPERATION_ERROR", "比较")]
    public void ImplicitBoolAndMixedOrdering_RaisesLanguageError(
        string code, string expectedCode, string fragment)
        => AssertAllThreeModesRaise(code, expectedCode, fragment);

    [Fact]
    public void BoolOrdering_IsRejectedByIlAtCompileTime()
    {
        // 既有契约：IL 在编译期就拒绝布尔大小比较，解释器/虚拟机在运行期拒绝。
        const string code = """value <- true < "hello" """;

        var interpError = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
        Assert.Equal("INVALID_OPERATION_ERROR", interpError.ErrorCode);

        var ilError = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code));
        Assert.Equal("INVALID_OPERATION_ERROR", ilError.ErrorCode);
        Assert.Contains("布尔值不支持大小比较", ilError.Message);

        Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
    }

    [Fact]
    public void AnnotatedLocalReassignment_RejectsIncompatibleType()
        => AssertAllThreeModesRaise("""
            x : int <- 42
            x <- "hello"
            """, "TYPE_ERROR", "期望 int");

    [Fact]
    public void AnnotatedLocalReassignment_AllowsCompatibleValues()
    {
        RunAllThreeModes("""
            x : int <- 42
            x <- 43
            Assert.Equal(43, x)
            ratio : double <- 1.5
            ratio <- 2
            Assert.Equal(2.0, ratio)
            payload : object <- 1
            payload <- "text"
            Assert.Equal("text", payload)
            """);
    }

    [Fact]
    public void AnnotatedLocalReassignment_RejectsCharToText()
        => AssertAllThreeModesRaise("""
            letter : char <- 'a'
            letter <- "zz"
            """, "TYPE_ERROR", "期望 char");

    [Fact]
    public void OptionalChainThenPlainAccess_OnNullChild_RaisesLanguageError()
    {
        const string code = """
            class Child {
                tag <- "t"
            }
            class Parent {
                public child : Child <- null
            }
            holder <- Parent()
            value <- holder?.child.tag
            """;

        // 解释器报「属性不存在」，IL/虚拟机报空引用；三者都必须是语言层错误，
        // 不能泄漏宿主 NullReferenceException（RUNTIME_ERROR）。
        var interpError = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
        Assert.Contains("tag", interpError.Message);

        var ilError = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code));
        Assert.Equal("NULL_REFERENCE_ERROR", ilError.ErrorCode);
        Assert.Contains("tag", ilError.Message);

        var vmError = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
        Assert.Equal("NULL_REFERENCE_ERROR", vmError.ErrorCode);

        // 正常可选链：接收者为空时结果为空，不报错。
        RunAllThreeModes("""
            class Node {
                label <- "n"
            }
            empty <- null
            probe <- empty?.label
            Assert.Equal(null, probe)
            """);
    }
}
