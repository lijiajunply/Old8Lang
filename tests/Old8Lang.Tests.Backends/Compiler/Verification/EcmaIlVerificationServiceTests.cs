using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Verification;

public class EcmaIlVerificationServiceTests
{
    [Fact]
    public void VerifySource_Collections_IsValid()
    {
        var snippets = new (string Name, string Code)[]
        {
            ("line1", "e <- []\ns <- [42]\nl <- {1, 2}\nd <- {\"a\": 1}\nt <- (7, \"ok\", true)\nPrintLine(e.Length.ToStr() + \",\" + s[0].ToStr() + \",\" + l.Count().ToStr() + \",\" + d.Count().ToStr() + \",\" + t[2].ToStr())"),
            ("nested", "n <- [[1, 2], [3]]\nnn <- {\"k\": [1, 2], \"m\": {\"x\": 3}}\nPrintLine(n[0][1].ToStr() + \",\" + n[1][0].ToStr() + \",\" + nn[\"k\"][1].ToStr() + \",\" + nn[\"m\"][\"x\"].ToStr())"),
            ("chained", "PrintLine(1.ToStr() + \",\" + 2.ToStr() + \",\" + 3.ToStr() + \",\" + 4.ToStr() + \",\" + 5.ToStr())"),
            ("combined", "e <- []\ns <- [42]\nl <- {1, 2}\nd <- {\"a\": 1}\nt <- (7, \"ok\", true)\nn <- [[1, 2], [3]]\nnn <- {\"k\": [1, 2], \"m\": {\"x\": 3}}\nPrintLine(e.Length.ToStr() + \",\" + s[0].ToStr() + \",\" + l.Count().ToStr() + \",\" + d.Count().ToStr() + \",\" + t[2].ToStr())\nPrintLine(n[0][1].ToStr() + \",\" + n[1][0].ToStr() + \",\" + nn[\"k\"][1].ToStr() + \",\" + nn[\"m\"][\"x\"].ToStr())"),
        };
        var failures = new List<string>();
        foreach (var (name, code) in snippets)
        {
            var result = EcmaIlVerificationService.Verify(new LangInterpreter(), code);
            if (!result.IsValid)
            {
                failures.Add($"{name}: {result.ErrorSummary}");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void VerifySource_LargeMethodWithBranches_IsValid()
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("total <- 0");
        for (var i = 0; i < 80; i++)
        {
            builder.AppendLine($"if {i} >= 0 {{ total <- total + {i}; PrintLine(\"branch-{i}:\" + total.ToStr()) }} else {{ total <- total - 1 }}");
        }
        builder.AppendLine("PrintLine(total.ToStr())");

        var result = EcmaIlVerificationService.Verify(new LangInterpreter(), builder.ToString());
        Assert.True(result.IsValid, result.ErrorSummary);
    }

    [Fact]
    public void VerifyAssemblyBytes_AcceptValidPersistedAssembly()
    {
        var bytes = BuildAssembly(valid: true);
        var result = EcmaIlVerificationService.VerifyAssemblyBytes(bytes);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void VerifyAssemblyBytes_RejectsUnreachableStackImbalance()
    {
        var bytes = BuildAssembly(valid: false);
        var result = EcmaIlVerificationService.VerifyAssemblyBytes(bytes);
        Assert.NotEmpty(result.Issues);
        Assert.Contains(result.Issues, issue => issue.MethodName.Contains("Run", StringComparison.Ordinal));
    }

    private static byte[] BuildAssembly(bool valid)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName("VerifyFixture"), typeof(object).Assembly);
        var module = builder.DefineDynamicModule("VerifyFixture.dll");
        var type = module.DefineType("Fixture", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var method = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
        var il = method.GetILGenerator();
        var elseLabel = il.DefineLabel();
        var endLabel = il.DefineLabel();

        // 未执行分支（else）故意多压栈一个值，JIT 编译整方法时必须报 InvalidProgramException。
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Brfalse, elseLabel);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Br, endLabel);
        il.MarkLabel(elseLabel);
        if (!valid)
        {
            il.Emit(OpCodes.Dup);
        }
        il.Emit(OpCodes.Ldc_I4_0);
        il.MarkLabel(endLabel);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ret);
        type.CreateType();

        using var stream = new MemoryStream();
        builder.Save(stream);
        return stream.ToArray();
    }
}
