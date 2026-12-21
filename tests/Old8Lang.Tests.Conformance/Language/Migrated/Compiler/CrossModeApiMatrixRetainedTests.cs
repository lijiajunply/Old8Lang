using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 跨模式 API 矩阵中依赖临时文件或宿主环境的机制用例，无法收敛为共享 stdout 契约。
/// </summary>
public class CrossModeApiMatrixRetainedTests
{
    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "cross_mode_api", ilInterp);
        ilAction();

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new VM(bytecode).Execute();
    }

    [Fact]
    public void JsonFileSerialization_RoundTripsAcrossAllModes()
    {
        var tempJsonFile = Path.Combine(Path.GetTempPath(), $"old8_json_retained_{Guid.NewGuid():N}.json");
        var escapedJsonPath = tempJsonFile.Replace('\\', '/');

        try
        {
            var code = $$"""
                jsonPath <- "{{escapedJsonPath}}"
                JsonSerializeToFile({"ok": true, "n": 7}, jsonPath)
                loaded <- JsonDeserializeFromFile(jsonPath)
                Assert.NotNull(loaded)
                """;

            RunAllThreeModes(code);
        }
        finally
        {
            if (File.Exists(tempJsonFile))
                File.Delete(tempJsonFile);
        }
    }

    [Fact]
    public void Api06_StandardLibraryModules_ConsistentAcrossAllModes()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"old8_api_matrix_{Guid.NewGuid():N}.txt");
        var escapedPath = tempFile.Replace('\\', '/');

        try
        {
            var code = $$"""
                import "Math"
                import "File"
                import "Time"
                import "Csv"
                import "Crypto"
                import "Regex"
                import "OS"

                // Math
                Assert.Equal(4.0, Math.Sqrt(16.0))
                Assert.Equal(8.0, Math.Pow(2.0, 3.0))
                Assert.Equal(5.0, Math.Abs(-5.0))
                Assert.Equal(4.0, Math.Ceil(3.2))
                Assert.Equal(3.0, Math.Floor(3.9))
                Assert.Equal(120, Math.Factorial(5))
                Assert.Equal(5.0, Math.VectorMagnitude([3.0, 4.0]))
                Assert.Equal(11.0, Math.VectorDotProduct([1.0, 2.0], [3.0, 4.0]))

                // File
                path <- "{{escapedPath}}"
                File.FileWrite(path, "hello old8")
                Assert.True(File.FileExists(path))
                Assert.Equal("hello old8", File.FileRead(path))
                File.FileAppend(path, "!")
                Assert.Equal("hello old8!", File.FileRead(path))
                File.DeleteFile(path)
                Assert.False(File.FileExists(path))

                // Time
                ts <- Time.GetUnixTimeSeconds()
                Assert.Greater(ts, 1700000000)
                Assert.Greater(Time.GetLocalTime("yyyy-MM-dd").Length(), 0)
                Assert.Greater(Time.GetUtcTime("yyyy-MM-dd").Length(), 0)

                // Csv
                csvRow <- Csv.ParseCsvLine("alpha,beta,gamma", 44, 34)
                Assert.Equal(3, csvRow.Length)
                Assert.Equal("beta", csvRow[1])

                // Crypto
                h256 <- Crypto.Sha256Hash("old8lang")
                Assert.Equal(64, h256.Length())
                enc <- Crypto.Base64Encode("secret")
                Assert.Equal("secret", Crypto.Base64Decode(enc))
                xEnc <- Crypto.XorEncrypt("hello", "k")
                Assert.Equal("hello", Crypto.XorDecrypt(xEnc, "k"))

                // Regex
                Assert.True(Regex.RegexIsMatch("abc123", "^[a-z]+[0-9]+$", false))
                Assert.Equal("123", Regex.RegexMatch("abc123def", "[0-9]+", false))
                matches <- Regex.RegexMatches("a1b22c333", "[0-9]+", false)
                Assert.Equal(3, matches.Length)
                Assert.Equal("a#b#c", Regex.RegexReplace("a1b2c", "[0-9]", "#", false))

                // OS
                Assert.Greater(OS.OsInfo().Length(), 0)
                """;

            RunAllThreeModes(code);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
}
