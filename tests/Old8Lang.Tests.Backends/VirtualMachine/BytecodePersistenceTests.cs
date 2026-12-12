using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine;

/// <summary>
/// 字节码文件往返兼容性测试：编译产物写入磁盘后重新读入并执行，行为保持不变。
/// </summary>
[Collection("Sequential")]
public class BytecodePersistenceTests
{
    [Fact]
    public void BytecodeFile_RoundTripsThroughDiskAndExecutes()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("result <- 19 + 23\nPrintLine(result.ToStr())");
        var compiler = new BytecodeCompiler();
        var original = compiler.Compile(ast);
        var path = Path.Combine(Path.GetTempPath(), $"old8lang-{Guid.NewGuid():N}.o8c");

        try
        {
            original.SaveToFile(path);
            Assert.True(new FileInfo(path).Length > 0);

            var loaded = BytecodeFile.LoadFromFile(path);

            Assert.Equal(original.Functions.Count, loaded.Functions.Count);
            Assert.Equal(original.EntryPointIndex, loaded.EntryPointIndex);
            Assert.Equal(original.GlobalVariables.Count, loaded.GlobalVariables.Count);

            var originalOut = Console.Out;
            using var stringWriter = new StringWriter();
            Console.SetOut(stringWriter);
            try
            {
                new Bytecode.VM.VirtualMachine(loaded).Execute();
            }
            finally
            {
                Console.SetOut(originalOut);
            }

            Assert.Equal("42", stringWriter.ToString().Trim());
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void IsNullInstruction_RoundTripsThroughDiskAndExecutes()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("none <- null\nvalue <- none ?? 41\nPrintLine(value.ToStr())");
        var compiler = new BytecodeCompiler();
        var original = compiler.Compile(ast);
        var path = Path.Combine(Path.GetTempPath(), $"old8lang-isnull-{Guid.NewGuid():N}.o8c");

        try
        {
            // ?? 的 null 身份判定必须编译成专用 IsNull 指令，且序列化后原样恢复
            Assert.Contains(original.Functions.SelectMany(function => function.Instructions),
                instruction => instruction.OpCode == OpCode.IsNull);

            original.SaveToFile(path);
            var loaded = BytecodeFile.LoadFromFile(path);

            Assert.Contains(loaded.Functions.SelectMany(function => function.Instructions),
                instruction => instruction.OpCode == OpCode.IsNull);

            var originalOut = Console.Out;
            using var stringWriter = new StringWriter();
            Console.SetOut(stringWriter);
            try
            {
                new Bytecode.VM.VirtualMachine(loaded).Execute();
            }
            finally
            {
                Console.SetOut(originalOut);
            }

            Assert.Equal("41", stringWriter.ToString().Trim());
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
