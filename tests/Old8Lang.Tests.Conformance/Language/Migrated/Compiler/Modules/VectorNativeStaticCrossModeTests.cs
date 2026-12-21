using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// Vector 模块的原生类静态成员 / 构造 / 实例方法在解释、IL、VM 三种模式下的一致性回归：
/// 模块链与别名链的静态成员解析、选择性导入的静态工厂、多余实参与非法实参的语言级错误，
/// 以及 <c>params double[]</c> 构造（VectorN）与 <c>Normalize</c> 的可用性。
/// </summary>
public class VectorNativeStaticCrossModeTests
{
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

    private static string WithoutCompilerInfo(string stdout) =>
        string.Join('\n', stdout.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

    /// <summary>三种模式执行同一段代码，输出必须完全一致且等于 <paramref name="expected"/>。</summary>
    private static void AssertSameInAllModes(string code, string expected)
    {
        var interpreter = new LangInterpreter();
        Assert.Equal(expected, Capture(() => interpreter.Build(code).Run(interpreter.Manager)));

        var ilInterpreter = new LangInterpreter();
        var ilStdout = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)());
        Assert.Equal(expected, WithoutCompilerInfo(ilStdout));

        var vmInterpreter = new LangInterpreter();
        Assert.Equal(expected, Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(
                new BytecodeCompiler().Compile(vmInterpreter.Build(code))).Execute()));
    }

    [Fact]
    public void ModuleQualifiedStaticMembers_PropertyAndFactory_AllModes()
    {
        AssertSameInAllModes("""
            import "Vector"
            PrintLine(Vector.Vector2.Zero.ToString())
            PrintLine(Vector.Vector3.Zero.ToString())
            PrintLine(Vector.Vector4.Zero.ToString())
            PrintLine(Vector.Vector2.One.ToString())
            nz <- Vector.VectorN.Zero(3)
            PrintLine(nz.ToString())
            un <- Vector.VectorN.Unit(3, 1)
            PrintLine(un.ToString())
            """,
            "(0, 0)\n(0, 0, 0)\n(0, 0, 0, 0)\n(1, 1)\n(0, 0, 0)\n(0, 1, 0)\n");
    }

    [Fact]
    public void ModuleAliasAndSelectiveImport_StaticMembers_AllModes()
    {
        AssertSameInAllModes("""
            import "Vector" as V
            import { Vector2, VectorN } from "Vector"
            PrintLine(V.Vector2.Zero.ToString())
            PrintLine(V.VectorN.Zero(2).ToString())
            PrintLine(V.VectorN.Unit(2, 1).ToString())
            PrintLine(Vector2.Zero.ToString())
            PrintLine(VectorN.Zero(3).ToString())
            PrintLine(VectorN.Unit(2, 0).ToString())
            aliased <- V.Vector2(5.0, 6.0)
            PrintLine(aliased.ToString())
            """,
            "(0, 0)\n(0, 0)\n(0, 1)\n(0, 0)\n(0, 0, 0)\n(1, 0)\n(5, 6)\n");
    }

    [Fact]
    public void ZeroParameterMethods_ExtraArguments_RejectedInAllModes()
    {
        AssertSameInAllModes("""
            import "Vector"
            v <- Vector.Vector2(3.0, 4.0)
            try {
                v.GetHashCode(1)
                PrintLine("hash-ok")
            } catch (e) {
                PrintLine("hash-caught")
            }
            try {
                v.ToString(1)
                PrintLine("str-ok")
            } catch (e) {
                PrintLine("str-caught")
            }
            try {
                v.Normalize(1)
                PrintLine("norm-ok")
            } catch (e) {
                PrintLine("norm-caught")
            }
            n <- Vector.VectorN(3.0, 4.0, 0.0)
            try {
                n.ToArray(1)
                PrintLine("arr-ok")
            } catch (e) {
                PrintLine("arr-caught")
            }
            """,
            "hash-caught\nstr-caught\nnorm-caught\narr-caught\n");
    }

    /// <summary>
    /// Todo 845 的验收口径：零参实例方法的多余实参在三种模式下都被捕获（caught=4），
    /// 且捕获后实例状态未被破坏，合法的零参调用仍然可用。
    /// </summary>
    [Fact]
    public void ZeroParameterMethods_ExtraArguments_CaughtCounterAndRecovery_AllModes()
    {
        AssertSameInAllModes("""
            import "Vector"
            v <- Vector.Vector2(3.0, 4.0)
            n <- Vector.VectorN(3.0, 4.0, 0.0)
            caught <- 0
            try { v.GetHashCode(1) } catch (e) { caught <- caught + 1 }
            try { v.ToString(1) } catch (e) { caught <- caught + 1 }
            try { v.Normalize(1) } catch (e) { caught <- caught + 1 }
            try { n.ToArray(1) } catch (e) { caught <- caught + 1 }
            PrintLine("caught=" + caught.ToStr())
            PrintLine("recover=" + v.ToString())
            PrintLine("arr=" + n.ToArray().Length.ToStr())
            """,
            "caught=4\nrecover=(3, 4)\narr=3\n");
    }

    [Fact]
    public void InvalidConstructorAndFactoryArguments_AreCatchableLanguageErrors_AllModes()
    {
        AssertSameInAllModes("""
            import "Vector"
            try {
                Vector.Vector2(1.0)
                PrintLine("v2half-ok")
            } catch (e) {
                PrintLine("v2half-caught")
            }
            try {
                Vector.VectorN("x")
                PrintLine("vnx-ok")
            } catch (e) {
                PrintLine("vnx-caught")
            }
            try {
                Vector.VectorN.Unit()
                PrintLine("unit0-ok")
            } catch (e) {
                PrintLine("unit0-caught")
            }
            try {
                Vector.VectorN.Unit(3)
                PrintLine("unit3-ok")
            } catch (e) {
                PrintLine("unit3-caught")
            }
            try {
                Vector.VectorN.Unit(3, 9)
                PrintLine("unit39-ok")
            } catch (e) {
                PrintLine("unit39-caught")
            }
            """,
            "v2half-caught\nvnx-caught\nunit0-caught\nunit3-caught\nunit39-caught\n");
    }

    [Fact]
    public void VectorN_ParamsConstructorAndNormalize_AllModes()
    {
        AssertSameInAllModes("""
            import "Vector"
            v <- Vector.VectorN(3.0, 4.0, 0.0)
            PrintLine(v.ToString())
            PrintLine(v.Dimension.ToString())
            v.Normalize()
            PrintLine(v.ToString())
            u <- Vector.VectorN.Unit(2, 1)
            u.Normalize()
            PrintLine(u.ToString())
            i <- Vector.VectorN(3)
            PrintLine(i.ToString())
            """,
            "(3, 4, 0)\n3\n(0.6, 0.8, 0)\n(0, 1)\n(0, 0, 0)\n");
    }

    [Fact]
    public void ZeroVectorNormalize_IsCatchableInAllModes()
    {
        AssertSameInAllModes("""
            import "Vector"
            z <- Vector.VectorN.Zero(2)
            try {
                z.Normalize()
                PrintLine("norm-ok")
            } catch (e) {
                PrintLine("norm-caught")
            }
            """,
            "norm-caught\n");
    }
}
