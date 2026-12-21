using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 别名成员调用作为另一个别名函数实参时的跨模式契约（批次 51 探针顺带发现）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：<c>m.greet(m.hello())</c> 中 <c>m.hello()</c>
/// 在 IL 里按 <c>object</c> 压栈（别名链的统一约定），转给 <c>string</c> 形参时
/// 必须取到运行期字符串值 <c>"ok"</c>。此前该转换对引用类型用非虚 <c>Call</c> 调
/// <c>object.ToString()</c>，不经过 <c>String</c> 的覆写，输出类型名 <c>System.String</c>。
/// </remarks>
public class AliasMemberArgumentConversionCrossModeTests
{
    private const string Module = """
        base <- 41
        func hello() -> string {
            return "ok"
        }
        func greet(x: string) -> string {
            return "hi " + x
        }
        """;

    private const string MainCode = """
        import "./mod.old8" as m
        PrintLine(m.greet(m.hello()))
        """;

    private const string Expected = "hi ok\n";

    private static string Normalize(string output) => string.Join('\n', output.Split('\n')
        .Where(line => !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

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

    [Fact]
    public void AliasMemberCallAsStringArgument_AllModes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-alias-arg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod.old8"), Module);
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, MainCode);

            var interpreter = new LangInterpreter();
            var interpreted = Capture(() => interpreter.Build(MainCode, mainPath).Run(interpreter.Manager));
            Assert.Equal(Expected, interpreted);

            var ilInterpreter = new LangInterpreter();
            var il = Normalize(Capture(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(MainCode, mainPath), mainPath, ilInterpreter)()));
            Assert.Equal(Expected, il);

            var vmInterpreter = new LangInterpreter();
            var vm = Capture(() =>
                new Old8Lang.Bytecode.VM.VirtualMachine(
                        new BytecodeCompiler().Compile(vmInterpreter.Build(MainCode, mainPath)), baseDirectory: tempDir)
                    .Execute());
            Assert.Equal(Expected, vm);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
