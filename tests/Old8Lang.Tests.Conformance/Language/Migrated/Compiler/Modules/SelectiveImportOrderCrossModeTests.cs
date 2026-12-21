using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 文件模块同名符号导入的跨模式契约（Todo：模块命名空间隔离与提升顺序）。
/// </summary>
/// <remarks>
/// 解释器/VM 对两个模块的选择性导入按「后导入覆盖先导入」生效；
/// IL 的模块体内联原先用 <c>TryAdd</c> 保留首个定义，两个模块导出的同名函数
/// 永远指向第一个模块。现模块内联期间允许覆盖，与解释器的提升顺序一致；
/// 选择性别名在每次导入时按当时生效的符号复制，因此 <c>greetA</c>/<c>greetB</c>
/// 仍分别绑定各自模块。
/// 命名空间别名成员访问（<c>a.greet()</c>）在 IL 已按别名的模块导出快照解析，
/// 不同模块的同名函数/变量互不串扰，见 <see cref="ModuleImportScopeCrossModeTests"/>。
/// </remarks>
public class SelectiveImportOrderCrossModeTests
{
    private const string ModuleA = """
        func greet() -> string {
            return "from A"
        }
        """;

    private const string ModuleB = """
        func greet() -> string {
            return "from B"
        }
        """;

    private const string MainCode = """
        import { greet } from "./mod_a.old8"
        import { greet } from "./mod_b.old8"
        PrintLine(greet())

        import { greet as greetA } from "./mod_a.old8"
        import { greet as greetB } from "./mod_b.old8"
        PrintLine(greetA())
        PrintLine(greetB())
        """;

    private const string Expected = "from B\nfrom A\nfrom B\n";

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string Normalize(string output) => string.Join('\n', output.Split('\n')
        .Where(line => !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

    [Fact]
    public void SameNameSelectiveImports_LaterWinsAndAliasesKeepOwnModule_AllModes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-b29-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod_a.old8"), ModuleA);
            File.WriteAllText(Path.Combine(tempDir, "mod_b.old8"), ModuleB);
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, MainCode);

            var interp = new LangInterpreter();
            var interpreted = Capture(() => interp.Build(MainCode, mainPath).Run(interp.Manager));
            Assert.Equal(Expected, interpreted);

            var ilInterp = new LangInterpreter();
            var il = Capture(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(MainCode, mainPath), mainPath, ilInterp)());
            Assert.Equal(Expected, Normalize(il));

            var vmInterp = new LangInterpreter();
            var vm = Capture(() =>
                new Old8Lang.Bytecode.VM.VirtualMachine(
                        new BytecodeCompiler().Compile(vmInterp.Build(MainCode, mainPath)), baseDirectory: tempDir)
                    .Execute());
            Assert.Equal(Expected, vm);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
