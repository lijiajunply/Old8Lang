
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 批次 22 的模块导入契约回归：
/// 1. 文件模块别名（含 lazy import ... as）在 VM 绑定为符号视图，成员读取与调用可用；
/// 2. 条件导入（if 分支内的 import）在三模式按当前分支生效。
/// </summary>
public class ModuleImportCrossModeTests
{
    private const string ModeInterpreter = "interpreter";
    private const string ModeIl = "il";
    private const string ModeVm = "vm";

    private static readonly string[] Modes = [ModeInterpreter, ModeIl, ModeVm];

    private static string CreateWorkspace()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-batch22-import",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string CaptureOutput(string code, string workspace, string mode)
    {
        var entry = Path.Combine(workspace, "main.old8");
        File.WriteAllText(entry, code);
        var output = mode switch
        {
            ModeInterpreter => MigratedConformanceBridge.Interpreter(code, entry),
            ModeIl => MigratedConformanceBridge.Il(code, entry),
            _ => MigratedConformanceBridge.Vm(code, entry, workspace)
        };
        return output.Trim();
    }

    [Fact]
    public void LazyImportAlias_BindsModuleMembersAcrossModes()
    {
        // VM 原先对 import "mod" as m 不生成任何绑定指令，别名读取报 NAME_ERROR；
        // 文件模块现在也提供模块符号视图，变量与函数经别名可用。
        const string module = """
            value <- 42
            func twice(n:int) -> int { return n * 2 }
            """;

        const string code = """
            lazy import "mod" as m
            PrintLine(m.value.ToStr())
            PrintLine(m.twice(21).ToStr())
            """;

        foreach (var mode in Modes)
        {
            var workspace = CreateWorkspace();
            File.WriteAllText(Path.Combine(workspace, "mod.old8"), module);
            var output = CaptureOutput(code, workspace, mode);
            Assert.EndsWith($"42{System.Environment.NewLine}42", output);
        }
    }

    [Fact]
    public void ConditionalImport_TakenBranchLoadsModuleAcrossModes()
    {
        const string module = """
            func debugLog(message:string) -> string { return "[DEBUG] " + message }
            """;

        const string code = """
            is_debug <- true
            result <- ""
            if (is_debug) {
                import "debug_module" as debug
                result <- debug.debugLog("hi")
            } else {
                result <- "Production mode"
            }
            PrintLine(result)
            """;

        foreach (var mode in Modes)
        {
            var workspace = CreateWorkspace();
            File.WriteAllText(Path.Combine(workspace, "debug_module.old8"), module);
            var output = CaptureOutput(code, workspace, mode);
            Assert.EndsWith("[DEBUG] hi", output);
        }
    }

    [Fact]
    public void ConditionalImport_SkippedBranchKeepsModuleUnusedAcrossModes()
    {
        const string module = """
            func debugLog(message:string) -> string { return "[DEBUG] " + message }
            """;

        const string code = """
            is_debug <- false
            result <- ""
            if (is_debug) {
                import "debug_module" as debug
                result <- debug.debugLog("hi")
            } else {
                result <- "Production mode"
            }
            PrintLine(result)
            """;

        foreach (var mode in Modes)
        {
            var workspace = CreateWorkspace();
            File.WriteAllText(Path.Combine(workspace, "debug_module.old8"), module);
            var output = CaptureOutput(code, workspace, mode);
            Assert.EndsWith("Production mode", output);
        }
    }
}
