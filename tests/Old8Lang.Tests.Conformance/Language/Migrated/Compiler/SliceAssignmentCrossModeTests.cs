using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 切片赋值/删除的跨模式契约：列表可替换、插入、删除与省略边界，数组只允许等长替换，
/// 字符串不可写，步长必须为 1。
/// </summary>
public class SliceAssignmentCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        MigratedConformanceBridge.VerifyAllModes(code);
    }

    [Fact]
    public void ListSliceAssignment_ReplaceInsertDeleteAndOpenBounds_AcrossAllModes()
    {
        const string code = """
            xs <- {1, 2, 3, 4, 5}
            xs[1:3] <- {9, 9}
            Assert.Equal("1,9,9,4,5", xs.Join(","))
            xs[1:1] <- {7, 8}
            Assert.Equal("1,7,8,9,9,4,5", xs.Join(","))
            xs[2:4] <- {}
            Assert.Equal("1,7,9,4,5", xs.Join(","))
            xs[2:] <- {0}
            Assert.Equal("1,7,0", xs.Join(","))
            xs[:1] <- {5}
            Assert.Equal("5,7,0", xs.Join(","))
            ys <- {1, 2, 3, 4}
            ys[-2:] <- {9}
            Assert.Equal("1,2,9", ys.Join(","))
            zs <- {1, 2, 3, 4}
            zs[3:1] <- {8}
            Assert.Equal("1,8,4", zs.Join(","))
            os <- {1, 2, 3}
            os[1:99] <- {6, 7}
            Assert.Equal("1,6,7", os.Join(","))
            arr <- [1, 2, 3, 4]
            arr[1:3] <- {8, 9}
            Assert.Equal("1,8,9,4", arr.Join(","))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void NestedSliceAssignment_MutatesInnerCollection_AcrossAllModes()
    {
        const string code = """
            a <- {{1, 2, 3}, {4, 5, 6}}
            a[0][1:3] <- {9}
            Assert.Equal("1,9", a[0].Join(","))
            Assert.Equal("4,5,6", a[1].Join(","))
            m <- [[1, 2, 3], [4, 5, 6]]
            m[1][0:2] <- {8, 8}
            Assert.Equal("8,8,6", m[1].Join(","))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void SliceAssignment_RejectsStepStringAndArrayResize_AcrossAllModes()
    {
        AssertAllThreeModesThrow("""
            bs <- {1, 2, 3}
            bs[0:2:2] <- {9}
            """, "切片赋值不支持步长参数");

        AssertAllThreeModesThrow("""
            s <- "abcd"
            s[1:3] <- {1}
            """, "字符串是不可变类型，不支持切片赋值操作");

        AssertAllThreeModesThrow("""
            ar <- [1, 2, 3]
            ar[1:2] <- {1, 2}
            """, "数组切片赋值不支持改变数组大小");
    }

    private static void AssertAllThreeModesThrow(string code, string message)
    {
        var interpreted = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
        Assert.Contains(message, interpreted.Message);

        var compiled = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code));
        Assert.Contains(message, compiled.Message);

        var virtualMachine = Assert.ThrowsAny<Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
        Assert.Contains(message, virtualMachine.Message);
    }
}
