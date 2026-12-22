
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 复审修复回归：字典 GetOrAdd 的 null 键在 IL/VM 都先于工厂调用报错，保持副作用顺序一致。
/// </summary>
public class ReviewFixRegressionTests
{
    [Fact]
    public void L1_GetOrAddNullKey_RejectsBeforeFactory_ThreeModes()
    {
        const string code = """
            calls <- 0
            func Factory() -> int {
                calls <- calls + 1
                return 1
            }
            d <- {"seed": 0}
            caught <- false
            try {
                d.GetOrAdd(null, Factory)
            } catch (e) {
                caught <- true
            }
            PrintLine(caught.ToStr() + ":" + calls.ToStr())
            """;

        Assert.Equal("true:0\n", RunInterpreter(code));
        Assert.Equal("true:0\n", RunIl(code));
        Assert.Equal("true:0\n", RunVm(code));
    }

    private static string RunInterpreter(string code)
    {
        return MigratedConformanceBridge.Interpreter(code);
    }

    private static string RunIl(string code)
    {
        return MigratedConformanceBridge.Il(code);
    }

    private static string RunVm(string code)
    {
        return MigratedConformanceBridge.Vm(code);
    }
}
