using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Integration;

/// <summary>
/// 批 12 的 VM 缺陷回归：
/// 1. <c>group ... by ... into g</c> 的分组值在 VM 里是字典，<c>g.Length</c> 曾报
///    「BytecodeObject 没有属性 Length」；
/// 2. <c>extern "js:mod.js"</c> 在 VM 里按字面文件名读取，抛宿主 FileNotFoundException；
/// 3. 文件模块的选择性别名导入（<c>import { value as alias }</c>）需要在三模式下一致。
/// </summary>
/// <remarks>
/// 每条用例都用同一份代码分别跑解释器 / IL / VM（JS extern 的 IL 明确拒绝，单列断言），
/// 用输出对照三个后端的契约。分组查询的分组值是「Key / Values 两个条目的字典」，
/// 因此 <c>g.Length</c> 与解释器一致地等于分组字典的条目数（2），而不是组内元素个数。
/// </remarks>
public class VmModuleIntegrationRegressionTests : IDisposable
{
    private readonly string _directory;

    public VmModuleIntegrationRegressionTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"o8batch12_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Normalize(StringWriter writer) =>
        writer.ToString().Trim().Replace("\r\n", "\n");

    private static string RunInterpreter(string code, string? fileName = null)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, fileName);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            ast.Run(interpreter.Manager);
            return Normalize(writer);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunIl(string code, string? fileName = null)
    {
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code, fileName), fileName ?? "test", interpreter);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return Normalize(writer);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunVm(string code, string? fileName = null, string? baseDirectory = null)
    {
        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code, fileName), fileName);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            new VM(bytecode, baseDirectory).Execute();
            return Normalize(writer);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    /// <summary>同一份代码在三种模式执行后必须输出一致（断言失败时给出模式差异）。</summary>
    private static void AssertThreeModesAgree(string code, string? fileName = null, string? baseDirectory = null)
    {
        var interpreterOutput = RunInterpreter(code, fileName);
        var ilOutput = RunIl(code, fileName);
        var vmOutput = RunVm(code, fileName, baseDirectory);

        Assert.Equal(interpreterOutput, ilOutput);
        Assert.Equal(interpreterOutput, vmOutput);
    }

    // ===== 1. group ... by ... into g 的 Length / Count =====

    [Fact]
    public void GroupByInto_GroupValueExposesLength()
    {
        const string code = """
            items <- [1, 2, 3, 4]
            r <- from x in items group x by x % 2 into g select g.Length
            PrintLine(r)
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("[2, 2]", RunInterpreter(code));
    }

    [Fact]
    public void GroupByInto_GroupValueExposesLengthAndCount_ForUnevenGroups()
    {
        // 分组字典固定有 Key / Values 两个条目，Length 与 Count() 都是 2；
        // 组内元素个数通过 g["Values"].Count() 取（[2, 1]）。
        const string code = """
            items <- [1, 2, 3]
            lens <- from x in items group x by x % 2 into g select g.Length
            counts <- from x in items group x by x % 2 into g select g.Count()
            inner <- from x in items group x by x % 2 into g select g["Values"].Count()
            PrintLine(lens)
            PrintLine(counts)
            PrintLine(inner)
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("[2, 2]\n[2, 2]\n[2, 1]", RunInterpreter(code));
    }

    [Fact]
    public void GroupJoin_GroupValueStillExposesLength()
    {
        // 组连接的分组值是列表，本次字典分派改动不能把它改坏。
        const string code = """
            a <- {1, 2, 3, 4}
            b <- {2, 4, 4, 5}
            res <- from x in a join y in b on x == y into g select g.Length
            PrintLine(res)
            joined <- from x in a join y in b on x == y select x
            PrintLine(joined.Length)
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("[0, 1, 0, 2]\n3", RunInterpreter(code));
    }

    [Fact]
    public void DictionaryLength_MatchesInterpreter()
    {
        // 字典的 Length / Count 是集合属性（解释器 DictionaryLangValue 的行为），VM 需要一致。
        const string code = """
            d <- {"a": 1, "b": 2}
            PrintLine(d.Length)
            PrintLine(d.Count)
            PrintLine(d["a"])
            """;

        AssertThreeModesAgree(code);
    }

    // ===== 2. JavaScript extern 的 js: 前缀 =====

    [Fact]
    public void JsPrefixExtern_StripsPrefix_InInterpreterAndVm()
    {
        WriteFile("mod.js", """
            function add(a, b) {
                return a + b;
            }
            """);
        var mainPath = WriteFile("main_js.old8", """
            extern "js:mod.js" {
                func add(a:int, b:int) -> int
            }
            PrintLine(add(5, 7))
            """);
        var code = File.ReadAllText(mainPath);

        var interpreterOutput = RunInterpreter(code, mainPath);
        var vmOutput = RunVm(code, mainPath, _directory);

        Assert.Equal("12", interpreterOutput);
        Assert.Equal(interpreterOutput, vmOutput);

        // IL 明确拒绝 JS extern，保持既有契约。
        var ilError = Assert.Throws<InvalidOperationError>(() => RunIl(code, mainPath));
        Assert.Contains("不支持 IL 模式", ilError.Message);
    }

    [Fact]
    public void JsPrefixExtern_MissingScript_ThrowsLanguageErrorInBothModes()
    {
        var mainPath = WriteFile("main_js_missing.old8", """
            extern "js:nope.js" {
                func add(a:int, b:int) -> int
            }
            PrintLine(add(1, 2))
            """);
        var code = File.ReadAllText(mainPath);

        var interpreterError = Assert.ThrowsAny<Old8Exception>(() => RunInterpreter(code, mainPath));
        Assert.Contains("JavaScript 脚本文件不存在", interpreterError.Message);

        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code, mainPath), mainPath);
        var vmError = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode, _directory).Execute());
        Assert.Contains("JavaScript 脚本文件不存在", vmError.Message);
    }

    // ===== 3. 文件模块变量别名导入 =====

    [Fact]
    public void SelectiveAliasImport_OfTopLevelVariable_AgreesAcrossModes()
    {
        WriteFile("modhelper.old8", """
            helpValue <- 21

            func helpDouble(x:int) -> int {
                return x * 2
            }
            """);
        var mainPath = WriteFile("main_alias.old8", """
            import { helpValue as hv } from "./modhelper.old8"
            PrintLine(hv)
            """);
        var code = File.ReadAllText(mainPath);

        AssertThreeModesAgree(code, mainPath, _directory);
        Assert.Equal("21", RunInterpreter(code, mainPath));
    }

    [Fact]
    public void SelectiveAliasImport_MixedWithFunctionImport_AgreesAcrossModes()
    {
        WriteFile("mixedmodule.old8", """
            base <- 21
            func triple(x:int) -> int {
                return x * 3
            }
            """);
        var mainPath = WriteFile("main_mixed.old8", """
            import { base as b, triple } from "./mixedmodule.old8"
            PrintLine(b + 1)
            PrintLine(triple(b))
            """);
        var code = File.ReadAllText(mainPath);

        AssertThreeModesAgree(code, mainPath, _directory);
        Assert.Equal("22\n63", RunInterpreter(code, mainPath));
    }
}
