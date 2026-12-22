
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>标准库 import 在解释 / IL / VM 三种模式下的行为一致性回归。</summary>
public class StandardLibraryCrossModeImportRetainedTests
{
    private static void RunIl(string code)
    {
        MigratedConformanceBridge.Il(code);
    }

    private static void RunVm(string code, bool roundTrip = true)
    {
        if (roundTrip)
            MigratedConformanceBridge.VmRoundTrip(code);
        else
            MigratedConformanceBridge.Vm(code);
    }

    private static void RunInterpreter(string code) => MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code);

    private static void VerifyAll(string code)
    {
        RunInterpreter(code);
        RunIl(code);
        RunVm(code);
    }







    [Fact]
    public void ClassExports_ModuleQualified_NativeClass()
    {
        VerifyAll(@"
import ""Vector""
a <- Vector.Vector2(3.0, 4.0)
b <- Vector.Vector2(1.0, 2.0)
Assert.Equal(3.0, a.X)
Assert.Equal(2.0, b.Y)
Assert.Equal(4.0, a.Y)
");
    }

    [Fact]
    public void ClassExports_FromImport_NativeClassAndStaticMember()
    {
        VerifyAll(@"
import { Vector2 } from ""Vector""
a <- Vector2(3.0, 4.0)
z <- Vector2.Zero
Assert.Equal(3.0, a.X)
Assert.Equal(0.0, z.Y)
");
    }

    [Fact]
    public void ClassExports_NoArgConstructor_FromNetModule()
    {
        VerifyAll(@"
import ""Net""
client <- Net.HttpWebClient()
client.SetTimeout(5000)
Assert.Equal(true, client != null)
client.Dispose()
");
    }
}
