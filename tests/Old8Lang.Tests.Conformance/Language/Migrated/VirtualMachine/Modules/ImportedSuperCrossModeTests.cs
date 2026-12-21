using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Modules;

/// <summary>
/// VM 跨模块继承调用 super 的回归（V1）：父类方法要按声明类所在模块解析父链、常量池与函数。
/// </summary>
/// <remarks>
/// 契约：
/// <list type="bullet">
/// <item>导入父类后主文件派生类用 extends 与 <c>:</c> 两种语法调用 super 均正确。</item>
/// <item>模块内派生类被主文件导入后，super 仍按模块内父类解析。</item>
/// <item>三级跨模块继承逐层调用 super，父类方法读取声明模块的常量。</item>
/// <item>两个模块存在同名基类与同名派生类时按导入别名各自解析，不串到先加载的模块。</item>
/// <item>缺方法 / 参数错误 / 无父类分别报 METHOD_NOT_FOUND_ERROR / ARGUMENT_ERROR / INVALID_OPERATION_ERROR。</item>
/// </list>
/// </remarks>
public class ImportedSuperCrossModeTests
{
    private const string BaseModule = """
        class Base {
            func get() -> string {
                return "base-A"
            }
        }
        """;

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

    private static T InWorkspace<T>(
        string mainCode,
        (string Name, string Code)[] files,
        Func<string, string, T> action)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-imported-super-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var (name, code) in files)
            {
                var fullPath = Path.Combine(tempDir, name);
                var parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }
                File.WriteAllText(fullPath, code);
            }

            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);
            return action(mainPath, tempDir);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string RunInterpreter(string mainCode, string mainPath)
    {
        var interpreter = new LangInterpreter();
        return Capture(() => interpreter.Build(mainCode, mainPath).Run(interpreter.Manager));
    }

    private static string RunIl(string mainCode, string mainPath)
    {
        var interpreter = new LangInterpreter();
        return Normalize(Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(mainCode, mainPath), mainPath, interpreter)()));
    }

    private static string RunVm(string mainCode, string mainPath, string tempDir)
    {
        var interpreter = new LangInterpreter();
        return Capture(() =>
            new VM(new BytecodeCompiler().Compile(interpreter.Build(mainCode, mainPath)), baseDirectory: tempDir)
                .Execute());
    }

    private static string RunVmRoundTrip(string mainCode, string mainPath, string tempDir)
    {
        var interpreter = new LangInterpreter();
        return Capture(() =>
        {
            var bytecode = new BytecodeCompiler().Compile(interpreter.Build(mainCode, mainPath));
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                bytecode.WriteTo(writer);
            }

            stream.Position = 0;
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: false);
            var restored = BytecodeFile.ReadFrom(reader);
            new VM(restored, baseDirectory: tempDir).Execute();
        });
    }

    private static void AssertAllModes(string expected, string mainCode, params (string Name, string Code)[] files)
    {
        InWorkspace<object?>(mainCode, files, (mainPath, tempDir) =>
        {
            Assert.Equal(expected, RunInterpreter(mainCode, mainPath));
            Assert.Equal(expected, RunIl(mainCode, mainPath));
            Assert.Equal(expected, RunVm(mainCode, mainPath, tempDir));
            return null;
        });
    }

    private static Old8Exception? CaptureError(Action action)
    {
        try
        {
            action();
        }
        catch (System.Exception exception)
        {
            while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner })
            {
                exception = inner;
            }

            return exception as Old8Exception;
        }

        return null;
    }

    private static void AssertErrorAllModes(
        string mainCode,
        string expectedCode,
        string expectedMessage,
        params (string Name, string Code)[] files)
    {
        InWorkspace<object?>(mainCode, files, (mainPath, tempDir) =>
        {
            var interpreterError = CaptureError(() => RunInterpreter(mainCode, mainPath));
            Assert.NotNull(interpreterError);
            Assert.Equal(expectedCode, interpreterError.ErrorCode);
            Assert.Equal(expectedMessage, interpreterError.OriginalMessage);

            var ilError = CaptureError(() => RunIl(mainCode, mainPath));
            Assert.NotNull(ilError);
            Assert.Equal(expectedCode, ilError.ErrorCode);
            Assert.Equal(expectedMessage, ilError.OriginalMessage);

            var vmError = CaptureError(() => RunVm(mainCode, mainPath, tempDir));
            Assert.NotNull(vmError);
            Assert.Equal(expectedCode, vmError.ErrorCode);
            Assert.Equal(expectedMessage, vmError.OriginalMessage);

            return null;
        });
    }

    [Fact]
    public void ImportedParent_Extends_AllModes()
    {
        const string main = """
            import { Base } from "./base.old8"
            class ChildExtends extends Base {
                func get() -> string {
                    return super.get() + ":extends"
                }
            }
            ce <- ChildExtends()
            PrintLine(ce.get())
            """;

        AssertAllModes("base-A:extends\n", main, ("base.old8", BaseModule));
    }

    [Fact]
    public void ImportedParent_Colon_AllModes()
    {
        const string main = """
            import { Base } from "./base.old8"
            class ChildColon : Base {
                func get() -> string {
                    return super.get() + ":colon"
                }
            }
            cc <- ChildColon()
            PrintLine(cc.get())
            """;

        AssertAllModes("base-A:colon\n", main, ("base.old8", BaseModule));
    }

    [Fact]
    public void ImportedAliasMixin_ColonInheritance_InvokesMixinMethod_AllModes()
    {
        const string module = """
            mixin ModLogger {
                func tag() -> string {
                    return "log"
                }
            }
            """;
        const string main = """
            import { ModLogger as L } from "./ma.old8"
            class Sub : L {
                func run() -> string {
                    return this.tag()
                }
            }
            s <- Sub()
            PrintLine(s.run())
            """;

        AssertAllModes("log\n", main, ("ma.old8", module));
    }

    [Fact]
    public void ImportedSuperAndAliasMixin_SurviveBytecodeRoundTrip_Vm()
    {
        const string module = """
            class Base {
                func greet() -> string {
                    return "base"
                }
            }
            mixin ModLogger {
                func tag(s: string) -> string {
                    return "log:" + s
                }
            }
            """;
        const string main = """
            import { Base, ModLogger as L } from "./ma.old8"
            class Sub : Base, L {
                func run() -> string {
                    return this.tag(super.greet())
                }
            }
            s <- Sub()
            PrintLine(s.run())
            """;

        InWorkspace<object?>(main, [("ma.old8", module)], (mainPath, tempDir) =>
        {
            Assert.Equal("log:base\n", RunVm(main, mainPath, tempDir));
            Assert.Equal("log:base\n", RunVmRoundTrip(main, mainPath, tempDir));
            return null;
        });
    }

    [Fact]
    public void ImportedMixinWithParentMethod_ColonInheritance_AllModes()
    {
        const string main = """
            import "colon_base_mod"
            class Sub : ModBase, ModDrawable, ModLogger {
                func draw() -> string {
                    return this.log(super.greet())
                }
            }
            s <- Sub()
            PrintLine(s.draw())
            """;
        const string module = """
            class ModBase {
                func greet() -> string { return "mod-base" }
            }
            interface ModDrawable {
                func draw() -> string
            }
            mixin ModLogger {
                func log(s:string) -> string { return "mod:" + s }
            }
            """;

        AssertAllModes("mod:mod-base\n", main, ("colon_base_mod.old8", module));
    }

    [Fact]
    public void ImportedDerivedClass_SuperInsideModule_AllModes()
    {
        const string main = """
            import { ChildInModule } from "./derived.old8"
            c <- ChildInModule()
            PrintLine(c.get())
            """;
        const string derived = """
            import { Base } from "./base.old8"
            class ChildInModule extends Base {
                func get() -> string {
                    return super.get() + ":module"
                }
            }
            """;

        AssertAllModes("base-A:module\n", main,
            ("base.old8", BaseModule),
            ("derived.old8", derived));
    }

    [Fact]
    public void ThreeLevelInheritanceAcrossModules_AllModes()
    {
        const string main = """
            import { Mid } from "./mid.old8"
            class Leaf extends Mid {
                func get() -> string {
                    return super.get() + ":leaf"
                }
            }
            l <- Leaf()
            PrintLine(l.get())
            """;
        const string mid = """
            import { Base } from "./base.old8"
            class Mid extends Base {
                func get() -> string {
                    return super.get() + ":mid"
                }
            }
            """;

        AssertAllModes("base-A:mid:leaf\n", main,
            ("base.old8", BaseModule),
            ("mid.old8", mid));
    }

    [Fact]
    public void ImportedParentMethod_CallsFunctionInOwnModule_AllModes()
    {
        const string baseModule = """
            func tagA() -> string {
                return "A"
            }
            class Base {
                func withHelper() -> string {
                    return tagA() + "-helper"
                }
            }
            """;
        const string main = """
            import { Base } from "./base.old8"
            class Child extends Base {
                func get() -> string {
                    return super.withHelper() + ":child"
                }
            }
            c <- Child()
            PrintLine(c.get())
            """;

        AssertAllModes("A-helper:child\n", main, ("base.old8", baseModule));

        const string localSameNameMain = """
            import { Base } from "./base.old8"
            func tagA() -> string {
                return "LOCAL"
            }
            class Child extends Base {
                func get() -> string {
                    return super.withHelper() + ":child"
                }
            }
            c <- Child()
            PrintLine(c.get())
            PrintLine(tagA())
            """;
        InWorkspace<object?>(localSameNameMain, [("base.old8", baseModule)], (mainPath, _) =>
        {
            Assert.Equal("A-helper:child\nLOCAL\n", RunIl(localSameNameMain, mainPath));
            return null;
        });
    }

    [Fact]
    public void SameNameBaseAndChildClassesInTwoModules_AllModes()
    {
        const string moduleA = """
            class Base {
                func get() -> string {
                    return "A"
                }
            }
            class Child extends Base {
                func get() -> string {
                    return super.get() + "-child"
                }
            }
            """;
        const string moduleC = """
            class Base {
                func get() -> string {
                    return "C"
                }
            }
            class Child extends Base {
                func get() -> string {
                    return super.get() + "-child"
                }
            }
            """;
        const string main = """
            import { Child as ChildA } from "./a.old8"
            import { Child as ChildC } from "./c.old8"
            a <- ChildA()
            c <- ChildC()
            PrintLine(a.get())
            PrintLine(c.get())
            """;

        AssertAllModes("A-child\nC-child\n", main,
            ("a.old8", moduleA), ("c.old8", moduleC));
    }

    [Fact]
    public void SameNameBaseAliasesInMain_SuperStaysWithDeclaringModule_AllModes()
    {
        const string baseOne = """
            class Base {
                func get() -> string {
                    return "one"
                }
            }
            """;
        const string baseTwo = """
            class Base {
                func get() -> string {
                    return "two"
                }
            }
            """;
        const string main = """
            import { Base as BaseA } from "./base_one.old8"
            import { Base as BaseB } from "./base_two.old8"
            class ChildA extends BaseA {
                func get() -> string {
                    return super.get() + ":one"
                }
            }
            class ChildB extends BaseB {
                func get() -> string {
                    return super.get() + ":two"
                }
            }
            PrintLine(ChildA().get())
            PrintLine(ChildB().get())
            """;

        AssertAllModes("one:one\ntwo:two\n", main,
            ("base_one.old8", baseOne), ("base_two.old8", baseTwo));

        const string reversed = """
            import { Base as BaseB } from "./base_two.old8"
            import { Base as BaseA } from "./base_one.old8"
            class ChildB extends BaseB {
                func get() -> string {
                    return super.get() + ":two"
                }
            }
            class ChildA extends BaseA {
                func get() -> string {
                    return super.get() + ":one"
                }
            }
            PrintLine(ChildB().get())
            PrintLine(ChildA().get())
            """;
        AssertAllModes("two:two\none:one\n", reversed,
            ("base_one.old8", baseOne), ("base_two.old8", baseTwo));
    }

    [Fact]
    public void NestedRelativeImport_ResolvesFromDeclaringModuleDirectory_AllModes()
    {
        const string main = """
            import { Leaf } from "./lib/mid.old8"
            PrintLine(Leaf())
            """;
        const string mid = """
            import { Base } from "./base.old8"
            func Leaf() -> string {
                return Base() + ":leaf"
            }
            """;
        const string baseModule = """
            func Base() -> string {
                return "base"
            }
            """;

        AssertAllModes("base:leaf\n", main,
            ("lib/mid.old8", mid), ("lib/base.old8", baseModule));
    }

    [Fact]
    public void SameRelativeImportNameInDifferentDirectories_UsesCanonicalIdentity_AllModes()
    {
        const string baseOne = """
            class Base {
                func get() -> string {
                    return "ONE"
                }
            }
            """;
        const string baseTwo = """
            class Base {
                func get() -> string {
                    return "TWO"
                }
            }
            """;
        const string midOne = """
            import { Base } from "./base.old8"
            class Child extends Base {
                func get() -> string {
                    return super.get() + ":one"
                }
            }
            """;
        const string midTwo = """
            import { Base } from "./base.old8"
            class Child extends Base {
                func get() -> string {
                    return super.get() + ":two"
                }
            }
            """;
        const string main = """
            import { Child as C1 } from "./sub1/mid1.old8"
            import { Child as C2 } from "./sub2/mid2.old8"
            PrintLine(C1().get())
            PrintLine(C2().get())
            """;
        const string reversed = """
            import { Child as C2 } from "./sub2/mid2.old8"
            import { Child as C1 } from "./sub1/mid1.old8"
            PrintLine(C1().get())
            PrintLine(C2().get())
            """;

        AssertAllModes("ONE:one\nTWO:two\n", main,
            ("sub1/base.old8", baseOne), ("sub1/mid1.old8", midOne),
            ("sub2/base.old8", baseTwo), ("sub2/mid2.old8", midTwo));
        AssertAllModes("ONE:one\nTWO:two\n", reversed,
            ("sub1/base.old8", baseOne), ("sub1/mid1.old8", midOne),
            ("sub2/base.old8", baseTwo), ("sub2/mid2.old8", midTwo));
    }

    [Fact]
    public void ModuleClassMethod_ReadsAndUpdatesDeclaringModuleVariable_Vm()
    {
        const string baseModule = """
            baseValue <- 43
            class Base {
                func read() -> int {
                    return baseValue
                }
                func bump() -> int {
                    baseValue <- baseValue + 1
                    return baseValue
                }
            }
            """;
        const string main = """
            import { Base } from "./base.old8"
            baseValue <- 999
            b <- Base()
            PrintLine("read:" + b.read().ToStr())
            PrintLine("bump:" + b.bump().ToStr())
            PrintLine("after:" + b.read().ToStr())
            PrintLine("caller:" + baseValue.ToStr())
            """;

        InWorkspace<object?>(main, [("base.old8", baseModule)], (mainPath, tempDir) =>
        {
            Assert.Equal("read:43\nbump:44\nafter:44\ncaller:999\n", RunVm(main, mainPath, tempDir));
            return null;
        });
    }

    [Fact]
    public void ImportedModule_RelativeAliasesInitializeSameFileOnce_Vm()
    {
        const string module = """
            PrintLine("init")
            value <- 7
            func get() -> int {
                return value
            }
            """;
        const string main = """
            import "./lib/counter.old8" as c1
            import "./lib/../lib/counter.old8" as c2
            PrintLine("v1:" + c1.get().ToStr())
            PrintLine("v2:" + c2.get().ToStr())
            """;

        InWorkspace<object?>(main, [("lib/counter.old8", module)], (mainPath, tempDir) =>
        {
            Assert.Equal("init\nv1:7\nv2:7\n", RunVm(main, mainPath, tempDir));
            return null;
        });
    }

    [Fact]
    public void SameNameBaseInTwoModules_ResolutionUsesDeclaringModuleImportScope_Vm()
    {
        // 声明模块 mid_c 只导入 c.old8 的 Base；主文件先加载 a.old8 不能让 MidC 错绑 a.Base。
        const string moduleA = """
            class Base {
                func get() -> string {
                    return "A"
                }
            }
            """;
        const string moduleC = """
            class Base {
                func get() -> string {
                    return "C"
                }
            }
            """;
        const string moduleMidC = """
            import { Base } from "./c.old8"
            class MidC extends Base {
                func get() -> string {
                    return super.get() + ":midC"
                }
            }
            """;
        const string main = """
            import { Base as BaseA } from "./a.old8"
            import { MidC } from "./mid_c.old8"
            m <- MidC()
            PrintLine(m.get())
            """;

        InWorkspace<object?>(main,
            [("a.old8", moduleA), ("c.old8", moduleC), ("mid_c.old8", moduleMidC)],
            (mainPath, tempDir) =>
            {
                Assert.Equal("C:midC\n", RunVm(main, mainPath, tempDir));
                return null;
            });
    }

    [Fact]
    public void SameNameMixinInTwoModules_ResolutionUsesDeclaringModuleImportScope_Vm()
    {
        // mid_c 选择性导入 c.old8 的 Base 与 Tag；a.old8 先加载且导出同名 Base/Tag，
        // 父类与 mixin 都必须按 mid_c 自己的导入作用域解析到 c.old8。
        const string moduleA = """
            class Base {
                func get() -> string {
                    return "A"
                }
            }
            mixin Tag {
                func tag() -> string {
                    return "A-tag"
                }
            }
            """;
        const string moduleC = """
            class Base {
                func get() -> string {
                    return "C"
                }
            }
            mixin Tag {
                func tag() -> string {
                    return "C-tag"
                }
            }
            """;
        const string moduleMidC = """
            import { Base, Tag } from "./c.old8"
            class MidC extends Base with Tag {
                func get() -> string {
                    return super.get() + ":midC"
                }
            }
            """;
        const string main = """
            import { Base as BaseA } from "./a.old8"
            import { MidC } from "./mid_c.old8"
            m <- MidC()
            PrintLine(m.get())
            PrintLine(m.tag())
            """;

        InWorkspace<object?>(main,
            [("a.old8", moduleA), ("c.old8", moduleC), ("mid_c.old8", moduleMidC)],
            (mainPath, tempDir) =>
            {
                Assert.Equal("C:midC\nC-tag\n", RunVm(main, mainPath, tempDir));
                return null;
            });
    }

    [Fact]
    public void ImportedParentAliasesInMain_VmSelectsOwnParent()
    {
        const string moduleA = """
            class Base {
                func get() -> string {
                    return "A"
                }
            }
            """;
        const string moduleC = """
            class Base {
                func get() -> string {
                    return "C"
                }
            }
            """;
        const string main = """
            import { Base as BaseA } from "./a.old8"
            import { Base as BaseC } from "./c.old8"
            class ChildA extends BaseA {
                func get() -> string {
                    return super.get() + "-childA"
                }
            }
            class ChildC extends BaseC {
                func get() -> string {
                    return super.get() + "-childC"
                }
            }
            a <- ChildA()
            c <- ChildC()
            PrintLine(a.get())
            PrintLine(c.get())
            """;

        InWorkspace<object?>(main,
            [("a.old8", moduleA), ("c.old8", moduleC)],
            (mainPath, tempDir) =>
            {
                Assert.Equal("A-childA\nC-childC\n", RunVm(main, mainPath, tempDir));
                return null;
            });
    }

    [Fact]
    public void ImportedParent_MissingMethod_ReportsMethodNotFoundInAllModes()
    {
        const string main = """
            import { Base } from "./base.old8"
            class Child extends Base {
                func callMissing() -> string {
                    return super.nope()
                }
            }
            c <- Child()
            PrintLine(c.callMissing())
            """;

        AssertErrorAllModes(main, "METHOD_NOT_FOUND_ERROR", "类 'Base' 中未找到方法 'nope'",
            ("base.old8", BaseModule));
    }

    [Fact]
    public void ImportedParent_ArgumentMismatch_ReportsArgumentErrorInAllModes()
    {
        const string main = """
            import { Base } from "./base.old8"
            class Child extends Base {
                func callBad() -> string {
                    return super.get(1)
                }
            }
            c <- Child()
            PrintLine(c.callBad())
            """;

        AssertErrorAllModes(main, "ARGUMENT_ERROR",
            "参数错误：函数 'get' 期望最多 0 个参数，但实际提供了 1 个参数",
            ("base.old8", BaseModule));
    }

    [Fact]
    public void NoParentInImportingFile_ReportsInvalidOperationInAllModes()
    {
        const string main = """
            import { Base } from "./base.old8"
            class Alone {
                func get() -> string {
                    return super.get()
                }
            }
            a <- Alone()
            PrintLine(a.get())
            """;

        AssertErrorAllModes(main, "INVALID_OPERATION_ERROR", "类 'Alone' 没有父类",
            ("base.old8", BaseModule));
    }
}
