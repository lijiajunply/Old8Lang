using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.VirtualMachine.BytecodeSerialization;

/// <summary>字节码保存并重新加载后，指令源位置与运行期错误的行列（CMD-036）。</summary>
public class InstructionPositionRoundTripTests
{
    // 每个入口在不同形式的函数体内出错；末尾一次未捕获
    private const string Program = """
        mixin Halver {
            func Half(x) {
                return x / 0
            }
        }
        class Calc : Halver {
            func Run(x) {
                y <- x + 1
                return y / 0
            }
            static func Make(x) {
                return x / 0
            }
        }
        extension int {
            func Bad() {
                return this / 0
            }
        }
        func outer(x) {
            func inner(y) {
                z <- y * 2
                return z / 0
            }
            return inner(x)
        }
        async func later(x) {
            await Task.Delay(1)
            return x / 0
        }
        func folded() {
            a <- 1 + 2 * 3
            if not false {
                a <- a + 1
            }
            return a / 0
        }
        func probe(name, f) {
            try {
                f()
            } catch e {
                PrintLine(name + " " + e.ErrorCode + " " + e.Line.ToStr() + ":" + e.Column.ToStr())
            }
        }
        probe("method", () -> Calc().Run(1))
        probe("mixin", () -> Calc().Half(1))
        probe("static", () -> Calc.Make(1))
        probe("extension", () -> 5.Bad())
        probe("nested", () -> outer(1))
        probe("folded", () -> folded())
        probe("lambda", () -> 1 / 0)
        try {
            await later(1)
        } catch e {
            PrintLine("async " + e.Line.ToStr() + ":" + e.Column.ToStr())
        }
        outer(1)
        """;

    // 由增加源位置段之前的编译器生成（2.3，无该段），源码为：
    // func f(x) { return 1 / x }，在 try 中调用 f(0) 并打印 "line=" + e.Line，然后再次调用 f(0)
    private const string PositionlessVersion23 =
        "OERMTwIAAwAGAAAAAQEAAAABAAAAAAEGAAAAAQoAAAAEC2xlZ2FjeS5vbGQ4BAVsaW5lPQAAAAACAAAAAWYBAAAAAXgBAAAAAAEAAAAAAAUAAA" +
        "DBAAEBAAAAAAIBAAAAABMARQABAAAAAgAAAAAAAAAA//////////8AAAAAAAAAAAEAAAAAAAAAC2xlZ2FjeS5vbGQ4AAY8bWFpbj4AAAAAAAAA" +
        "AAAAAAAAKQAAAEkBAAAAAAUEAWZEBgIAAAABAAAAAAQNX19lcnJvcl9kZXB0aAMBAAAAAAEBAQAAAEMGAwAAAAEBAAAABAFmAQAAAABSBBQCX1" +
        "92YWxpZGF0ZV9yZXF1aXJlZAYAQAElAAAAAwEBAAAAAgEBAAAAAQECAAAAAQEDAAAAAQEEAAAARAYCAAAAAQQAAAAED19fZXJyb3JfY2FwdHVy" +
        "ZQMBAgAAAAIBAAAAAEQGAgAAAAEBAAAABAxfX2Vycm9yX3RyaW0GAAIBAQAAAAIBAgAAAAIBAAAAAEQGAgAAAAEDAAAABAxfX2Vycm9yX3B1c2" +
        "gGAAIBAQAAAAwBAwAAAAMBAwAAAAEBBQAAAAIBAwAAAFEEBExpbmVVBgIAAAABAQAAAAQFVG9TdHIQAEQGAgAAAAEBAAAABAlQcmludExpbmVS" +
        "BBQCX192YWxpZGF0ZV9yZXF1aXJlZAYARAYCAAAAAQAAAAAEC19fZXJyb3JfcG9wBgABAQEAAABDBgMAAAABAQAAAAQBZgEAAAAAUgQUAl9fdm" +
        "FsaWRhdGVfcmVxdWlyZWQGAAQAAAAEAAAAAAAAAAD//////////wEAAAAEAAAACAAAAAkAAAAlAAAA//////////8AAP////8AAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAA==";

    private const uint Marker = 0x534F5053;

    [Fact]
    public void RoundTrip_ReportsSameErrorPositionsAsDirectExecution()
    {
        var direct = Compile(Program);
        var loaded = Load(Save(direct));

        var (directOutput, directError) = Run(direct);
        var (loadedOutput, loadedError) = Run(loaded);

        Assert.Equal("""
            method ZERO_DIVISION_ERROR 9:20
            mixin ZERO_DIVISION_ERROR 3:20
            static ZERO_DIVISION_ERROR 12:20
            extension ZERO_DIVISION_ERROR 17:23
            nested ZERO_DIVISION_ERROR 23:20
            folded ZERO_DIVISION_ERROR 36:16
            lambda ZERO_DIVISION_ERROR 51:27
            async 29:16
            """.ReplaceLineEndings("\n"), directOutput);
        Assert.Equal(directOutput, loadedOutput);

        var expected = Assert.IsType<ZeroDivisionError>(directError);
        var actual = Assert.IsType<ZeroDivisionError>(loadedError);
        // Position 的列从 0 开始，脚本中的 e.Column 从 1 开始
        Assert.Equal((23, 19), (expected.Position.Line, expected.Position.Column));
        Assert.Equal((23, 19), (actual.Position.Line, actual.Position.Column));
    }

    [Fact]
    public void RoundTrip_PreservesPositionOfEveryInstruction()
    {
        var original = Compile(Program);
        var loaded = Load(Save(original));

        var expected = Positions(original);
        Assert.Contains(expected, p => p.Line > 0);
        Assert.Equal(expected, Positions(loaded));
        // 再次保存不丢失位置
        Assert.Equal(expected, Positions(Load(Save(loaded))));
    }

    [Fact]
    public void RoundTrip_DoesNotPersistInstructionSourceFile()
    {
        var file = SampleFile();
        foreach (var instruction in file.Functions[0].Instructions)
            instruction.SourceFile = "/build/private/app.old8";

        var bytes = Save(file);

        Assert.DoesNotContain("/build/private", Encoding.UTF8.GetString(bytes));
        Assert.All(Load(bytes).Functions[0].Instructions, i => Assert.Null(i.SourceFile));
    }

    [Fact]
    public void RoundTrip_UnknownPositionStaysUnknown()
    {
        var instructions = Load(Save(SampleFile())).Functions[0].Instructions;

        Assert.Equal([(3, 5), (3, 5), (null, null), (4, null)],
            instructions.Select(i => (i.LineNumber, i.ColumnNumber)));
    }

    [Fact]
    public void RoundTrip_AliasesAndPositionsCoexist()
    {
        var file = Compile("""
            type Age <- int where 0 <= value <= 150
            func f(x) {
                a:Age <- x
                return a
            }
            f(200)
            """);
        Assert.NotEmpty(file.TypeAliases);

        var loaded = Load(Save(file));

        Assert.Equal(file.TypeAliases.Select(a => a.Name), loaded.TypeAliases.Select(a => a.Name));
        var direct = Assert.IsType<Old8Exception>(Run(file).Error, exactMatch: false);
        var error = Assert.IsType<Old8Exception>(Run(loaded).Error, exactMatch: false);
        Assert.Equal(3, direct.Position.Line);
        Assert.Equal((direct.ErrorCode, direct.Position.Line, direct.Position.Column),
            (error.ErrorCode, error.Position.Line, error.Position.Column));
    }

    [Fact]
    public void WithoutPositions_KeepsExistingLayout()
    {
        var old = Convert.FromBase64String(PositionlessVersion23);
        var migrated = Save(Load(old));

        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x04, 0x00 }, migrated[..8]);
        Assert.Equal(migrated, Save(Load(migrated)));
    }

    [Fact]
    public void PositionlessVersion23File_ExecutesWithoutPosition()
    {
        var file = Load(Convert.FromBase64String(PositionlessVersion23));
        Assert.All(Positions(file), p => Assert.Equal((0, 0), (p.Line, p.Column)));

        var (output, error) = Run(file);

        Assert.Equal("line=0", output);
        Assert.Equal(0, Assert.IsType<ZeroDivisionError>(error).Position.Line);
    }

    /// <summary>每组为标记、版本、函数数量，其后是唯一函数的指令数、段数与各段（长度、行、列）。</summary>
    [Theory]
    [InlineData(0x12345678u, 1, new[] { 1, 4, 1, 4, 3, 5 }, "标记")]
    [InlineData(Marker, 2, new[] { 1, 4, 1, 4, 3, 5 }, "版本")]
    [InlineData(Marker, 1, new[] { 2, 4, 1, 4, 3, 5 }, "函数数量")]
    [InlineData(Marker, 1, new[] { -1, 4, 1, 4, 3, 5 }, "函数数量")]
    [InlineData(Marker, 1, new[] { 1, 5, 1, 5, 3, 5 }, "指令数量")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, 5, 3, 5 }, "无效的指令源位置")]
    [InlineData(Marker, 1, new[] { 1, 4, 2, 4, 3, 5, 1, 3, 5 }, "无效的指令源位置")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, int.MaxValue, 3, 5 }, "无效的指令源位置")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, 0, 3, 5 }, "无效的指令源位置")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, 4, -3, 5 }, "无效的指令源位置")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, 4, 3, -5 }, "无效的指令源位置")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, 4, 0, 5 }, "无效的指令源位置")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, 3, 3, 5 }, "未覆盖")]
    [InlineData(Marker, 1, new[] { 1, 4, -1, 4, 3, 5 }, "未覆盖")]
    [InlineData(Marker, 1, new[] { 1, 4, 1, 4, 3, 5, 0 }, "多余数据")]
    public void CorruptPositionSection_IsRejected(uint marker, byte version, int[] values, string message)
    {
        var error = Assert.Throws<InvalidDataException>(() => Load(WithSection(marker, version, values)));

        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void HandWrittenValidSection_IsAccepted()
    {
        // 对照：损坏用例的其余字节有效，拒绝只由被改动的字段引起
        var file = Load(WithSection(Marker, 1, [1, 4, 1, 4, 3, 5]));

        Assert.All(file.Functions[0].Instructions, i => Assert.Equal((3, 5), (i.LineNumber, i.ColumnNumber)));
    }

    [Fact]
    public void TruncatedPositionSection_IsRejectedAtEveryLength()
    {
        var bytes = Save(SampleFile());
        var start = SectionStart(bytes);

        for (var length = start + 1; length < bytes.Length; length++)
            Assert.Throws<EndOfStreamException>(() => Load(bytes[..length]));

        // 段数超过实际数据时同样停在文件末尾
        Assert.Throws<EndOfStreamException>(() => Load(WithSection(Marker, 1, [1, 4, int.MaxValue, 1, 3, 5])));
    }

    [Fact]
    public void OverlongEncodedInteger_IsRejected()
    {
        byte[] bytes = [.. WithSection(Marker, 1, []), 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

        var error = Assert.Throws<InvalidDataException>(() => Load(bytes));

        Assert.Contains("整数编码错误", error.Message);
    }

    private static BytecodeFile SampleFile()
    {
        var function = new FunctionMetadata { Name = "f" };
        function.Instructions.Add(new Instruction(OpCode.LoadNull).WithDebugInfo(null, 3, 5));
        function.Instructions.Add(new Instruction(OpCode.Pop).WithDebugInfo(null, 3, 5));
        function.Instructions.Add(new Instruction(OpCode.LoadNull));
        function.Instructions.Add(new Instruction(OpCode.Return).WithDebugInfo(null, 4));
        var file = new BytecodeFile { EntryPointIndex = 0 };
        file.Functions.Add(function);
        return file;
    }

    private static byte[] WithSection(uint marker, byte version, int[] values)
    {
        var bytes = Save(SampleFile());
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(bytes, 0, SectionStart(bytes));
        writer.Write(marker);
        writer.Write(version);
        foreach (var value in values)
            writer.Write7BitEncodedInt(value);
        return stream.ToArray();
    }

    private static int SectionStart(byte[] bytes)
    {
        var start = bytes.AsSpan().LastIndexOf(BitConverter.GetBytes(Marker));
        Assert.True(start > 0, "文件中没有指令源位置段");
        return start;
    }

    private static List<(string Function, int Index, int Line, int Column)> Positions(BytecodeFile file)
    {
        IEnumerable<FunctionMetadata> functions =
        [
            .. file.Functions,
            .. file.Classes.SelectMany(c => c.Methods.Concat(c.StaticMethods)).Select(m => m.Function),
            .. file.Mixins.SelectMany(m => m.Methods).Select(m => m.Function),
            .. file.Extensions.SelectMany(e => e.Methods)
        ];
        return [.. functions.SelectMany(f => f.Instructions.Select((instruction, index) =>
            (f.Name, index, instruction.LineNumber ?? 0, instruction.ColumnNumber ?? 0)))];
    }

    private static BytecodeFile Compile(string code) => new BytecodeCompiler().Compile(new LangInterpreter().Build(code));

    private static byte[] Save(BytecodeFile file)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        file.WriteTo(writer);
        return stream.ToArray();
    }

    private static BytecodeFile Load(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        return BytecodeFile.ReadFrom(reader);
    }

    private static (string Output, Exception? Error) Run(BytecodeFile file)
    {
        var originalOut = TestOutput.Out;
        using var output = new StringWriter();
        TestOutput.SetOut(output);
        try
        {
            var error = Record.Exception(() => new Bytecode.VM.VirtualMachine(file).Execute());
            return (output.ToString().ReplaceLineEndings("\n").Trim(), error);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }
}
