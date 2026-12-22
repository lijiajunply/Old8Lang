using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 元组越界与 CreateInstance 构造参数校验的跨模式错误契约回归：
/// 两种场景都必须是运行期可捕获的语言错误，且三种模式错误码一致。
/// </summary>
public class TupleIndexAndCreateInstanceErrorTests
{
    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    [Fact]
    public void TupleIndexOutOfBounds_ThrowsIndexErrorInAllModes()
    {
        const string code = """
            t <- (1, 2, 3)
            x <- t[5]
            """;

        var interpreterError = Assert.IsType<IndexError>(Assert.Throws<IndexError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code)));
        Assert.Equal("INDEX_ERROR", ((Old8Exception)interpreterError).ErrorCode);
        Assert.Contains("索引 5 超出范围 [0, 2]", interpreterError.Message);

        // IL：常量越界下标改为运行期检查，不再在编译期抛宿主 InvalidOperationException。
        var ilError = Assert.IsType<IndexError>(Unwrap(Assert.ThrowsAny<Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "tuple_oob"))));
        Assert.Equal("INDEX_ERROR", ((Old8Exception)ilError).ErrorCode);
        Assert.Contains("索引 5 超出范围 [0, 2]", ilError.Message);

        var vmError = Assert.IsType<IndexError>(Assert.Throws<IndexError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code)));
        Assert.Equal("INDEX_ERROR", ((Old8Exception)vmError).ErrorCode);
        Assert.Contains("索引 5 超出范围 [0, 2]", vmError.Message);
    }

    [Fact]
    public void CreateInstance_MissingRequiredInitArgument_ThrowsArgumentErrorInAllModes()
    {
        const string code = """
            class X {
                name: string
                func init(n: string) {
                    this.name <- n
                }
            }
            obj <- CreateInstance("X", {})
            """;

        var interpreterError = Assert.IsType<ArgumentError>(Assert.Throws<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code)));
        Assert.Equal("ARGUMENT_ERROR", ((Old8Exception)interpreterError).ErrorCode);
        Assert.Contains("参数 'n' 缺少实参且没有默认值", interpreterError.Message);

        // IL：此前会静默跳过 init 并返回实例；现在必须与解释器同错误码和消息。
        var ilError = Assert.IsType<ArgumentError>(Unwrap(Assert.ThrowsAny<Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "create_instance_missing_init"))));
        Assert.Equal("ARGUMENT_ERROR", ((Old8Exception)ilError).ErrorCode);
        Assert.Contains("参数 'n' 缺少实参且没有默认值", ilError.Message);

        var vmError = Assert.IsType<ArgumentError>(Assert.Throws<ArgumentError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code)));
        Assert.Equal("ARGUMENT_ERROR", ((Old8Exception)vmError).ErrorCode);
        Assert.Contains("参数 'n'", vmError.Message);
        Assert.Contains("没有默认值", vmError.Message);
    }

    [Fact]
    public void CreateInstance_RequiredArgumentProvidedOrAllDefaults_StillCreatesInstance()
    {
        // 正例守卫：参数校验只拦截缺失的必需参数，不拒绝合法调用或全部带默认值的 init。
        const string code = """
            class X {
                name: string
                func init(n: string) {
                    this.name <- n
                }
            }

            class Y {
                value: int
                func init(a: 7) {
                    this.value <- a
                }
            }

            x <- CreateInstance("X", {"bob"})
            Assert.Equal("bob", x.name)
            y <- CreateInstance("Y", {})
            Assert.True(IsInstanceOf(y, "Y"))
            """;

        MigratedConformanceBridge.VerifyAllModes(code, "create_instance_valid");
    }
}
