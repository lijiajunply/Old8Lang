using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler;

/// <summary>
/// 批 10 的 IL 缺陷回归：文件模块别名导入、类实例成员反射、select 外层通道、
/// 非流式 LINQ 查询结果的 Length 属性。
/// </summary>
/// <remarks>
/// 每条用例都用解释器与 IL 跑同一份代码，期望语言层 Assert 在两个后端都成立，
/// 即 IL 与解释器的契约一致（缺陷修复前 IL 分别是 NAME_ERROR、RUNTIME_ERROR、
/// CompilerException 和 INVALID_OPERATION_ERROR）。
/// </remarks>
public class IlTodoLoweringRegressionTests
{
    private static void RunInterpreterAndIl(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)();
    }

    [Fact]
    public void FileModuleAliasImport_BindsFunctionAndClassAliases()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "old8lang-batch10-il", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "modhelper.old8"), """
                func helpDouble(x:int) -> int {
                    return x*2
                }

                class Point {
                    name:string <- "P"
                    func show() -> string {
                        return this.name
                    }
                }
                """);

            const string main = """
                import { helpDouble as hd, Point as P } from "./modhelper.old8"

                func callAliasFromFunction() -> int {
                    return hd(5)
                }

                Assert.Equal(14, hd(7))
                Assert.Equal(10, callAliasFromFunction())
                Assert.Equal("P", P().show())
                """;
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, main);

            var interpreter = new LangInterpreter();
            interpreter.Build(main, mainPath).Run(interpreter.Manager);

            var ilInterpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(main, mainPath), mainPath, ilInterpreter)();
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void GetMemberInfo_OnClassInstance_ReturnsMethodAndFieldMetadata()
    {
        const string code = """
            class Foo {
                name:string <- "hi"

                func bar() -> int {
                    return 1
                }

                func baz(x:int) -> int {
                    return x
                }
            }

            methodInfo <- GetMemberInfo(Foo(), "bar")
            Assert.Equal("bar", methodInfo["name"])
            Assert.Equal("method", methodInfo["type"])
            Assert.Equal(false, methodInfo["isStatic"])
            Assert.Equal(true, methodInfo["isPublic"])
            Assert.Equal(false, methodInfo["isPrivate"])
            Assert.Equal(0, methodInfo["parameterCount"])
            Assert.Equal(1, methodInfo["overloadCount"])

            WithArg <- GetMemberInfo(Foo(), "baz")
            Assert.Equal(1, WithArg["parameterCount"])

            fieldInfo <- GetMemberInfo(Foo(), "name")
            Assert.Equal("name", fieldInfo["name"])
            Assert.Equal("field", fieldInfo["type"])
            Assert.Equal(false, fieldInfo["isStatic"])
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void GetMemberInfo_OnMissingMember_ThrowsAttributeError()
    {
        const string code = """
            class Foo {
                name:string <- "hi"
            }

            GetMemberInfo(Foo(), "nope")
            """;

        var interpreter = new LangInterpreter();
        Assert.Contains("没有属性 'nope'",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() =>
                interpreter.Build(code).Run(interpreter.Manager)).Message);

        var ilInterpreter = new LangInterpreter();
        Assert.Contains("没有属性 'nope'",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)()).Message);
    }

    [Fact]
    public void SelectInsideFunction_ResolvesTopLevelChannel()
    {
        const string code = """
            ch <- ChannelCreateBounded(1)

            func take() -> int {
                v <- 0
                select { case v from ch -> { } }
                return v
            }

            func trySend() -> int {
                select {
                    case ch <- 9 -> { return 1 }
                    default -> { return 0 }
                }
            }

            ChannelSend(ch, 200)
            Assert.Equal(200, take())
            Assert.Equal(1, trySend())
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void LinqQueryResult_SupportsLengthLikeCount()
    {
        const string code = """
            nums <- {1, 2, 3}

            streaming <- from x in nums select x * 2
            Assert.Equal(3, streaming.Length)
            Assert.Equal(3, streaming.Count())

            groupResult <- from x in nums group x by x % 2
            Assert.Equal(2, groupResult.Length)
            Assert.Equal(2, groupResult.Count())
            """;

        RunInterpreterAndIl(code);
    }
}
