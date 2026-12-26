using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode;

/// <summary>
/// 指令源位置尾部段：按函数顺序保存每条指令的行列，相邻且位置相同的指令合并为一段。
/// </summary>
/// <remarks>
/// 该段位于类型别名快照之后。先前的 2.3 加载器读完别名快照即结束，会忽略它，因此不需要提升格式版本。
/// 只保存行列，不保存源文件路径：<see cref="Instruction.SourceFile"/> 是构建机器上的路径，
/// 并且参与类型别名解析，恢复它会改变加载后的执行语义。
/// 没有位置的指令写为 0:0，读回时仍为空，不推测位置；旧文件没有该段，指令同样保持无位置。
/// </remarks>
internal static class InstructionPositionSection
{
    // "SPOS"
    private const uint Marker = 0x534F5053;
    private const byte Version = 1;

    /// <summary>是否有指令带源位置；没有时不写该段，文件字节保持原有布局。</summary>
    internal static bool IsNeeded(BytecodeFile file) =>
        EnumerateFunctions(file).Any(f => f.Instructions.Any(i => i.LineNumber > 0));

    internal static void Write(BinaryWriter writer, BytecodeFile file)
    {
        List<FunctionMetadata> functions = [.. EnumerateFunctions(file)];
        writer.Write(Marker);
        writer.Write(Version);
        writer.Write7BitEncodedInt(functions.Count);
        foreach (var function in functions)
        {
            var runs = CollectRuns(function.Instructions);
            writer.Write7BitEncodedInt(function.Instructions.Count);
            writer.Write7BitEncodedInt(runs.Count);
            foreach (var (length, line, column) in runs)
            {
                writer.Write7BitEncodedInt(length);
                writer.Write7BitEncodedInt(line);
                writer.Write7BitEncodedInt(column);
            }
        }
    }

    /// <summary>读取该段并写回指令；内容与函数、指令数量不符时拒绝整个文件，不恢复部分位置。</summary>
    internal static void Read(BinaryReader reader, BytecodeFile file)
    {
        try
        {
            ReadCore(reader, file);
        }
        catch (FormatException e)
        {
            throw new InvalidDataException("无效的指令源位置段: 整数编码错误", e);
        }
    }

    private static void ReadCore(BinaryReader reader, BytecodeFile file)
    {
        var marker = reader.ReadUInt32();
        if (marker != Marker)
            throw new InvalidDataException($"无效的字节码尾部段标记: 0x{marker:X8}");

        var version = reader.ReadByte();
        if (version != Version)
            throw new InvalidDataException($"不支持的指令源位置段版本: {version}（支持: {Version}）");

        List<FunctionMetadata> functions = [.. EnumerateFunctions(file)];
        var functionCount = reader.Read7BitEncodedInt();
        if (functionCount != functions.Count)
            throw new InvalidDataException($"指令源位置段的函数数量不符: {functionCount}，应为 {functions.Count}");

        foreach (var function in functions)
            ReadFunction(reader, function);

        if (reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException("指令源位置段之后存在多余数据");
    }

    private static void ReadFunction(BinaryReader reader, FunctionMetadata function)
    {
        var instructions = function.Instructions;
        var instructionCount = reader.Read7BitEncodedInt();
        if (instructionCount != instructions.Count)
        {
            throw new InvalidDataException(
                $"指令源位置段的指令数量不符: {function.Name} 为 {instructionCount}，应为 {instructions.Count}");
        }

        var runCount = reader.Read7BitEncodedInt();
        var next = 0;
        for (var run = 0; run < runCount; run++)
        {
            var length = reader.Read7BitEncodedInt();
            var line = reader.Read7BitEncodedInt();
            var column = reader.Read7BitEncodedInt();
            if (length <= 0 || length > instructions.Count - next || line < 0 || column < 0 ||
                (line == 0 && column != 0))
            {
                throw new InvalidDataException(
                    $"无效的指令源位置: {function.Name} [指令 {next}，长度 {length}，位置 {line}:{column}]，" +
                    $"指令数 {instructions.Count}");
            }

            for (var end = next + length; next < end; next++)
            {
                if (line > 0)
                    instructions[next].WithDebugInfo(null, line, column > 0 ? column : null);
            }
        }

        if (runCount < 0 || next != instructions.Count)
        {
            throw new InvalidDataException(
                $"指令源位置未覆盖全部指令: {function.Name} 覆盖 {next}，指令数 {instructions.Count}");
        }
    }

    private static List<(int Length, int Line, int Column)> CollectRuns(List<Instruction> instructions)
    {
        List<(int Length, int Line, int Column)> runs = [];
        foreach (var instruction in instructions)
        {
            var line = Math.Max(instruction.LineNumber ?? 0, 0);
            var column = line > 0 ? Math.Max(instruction.ColumnNumber ?? 0, 0) : 0;
            if (runs.Count > 0 && runs[^1] is var last && last.Line == line && last.Column == column)
                runs[^1] = last with { Length = last.Length + 1 };
            else
                runs.Add((1, line, column));
        }

        return runs;
    }

    /// <summary>所有带指令的函数，顺序与文件中的写入顺序一致。</summary>
    private static IEnumerable<FunctionMetadata> EnumerateFunctions(BytecodeFile file) =>
    [
        .. file.Functions,
        .. file.Classes.SelectMany(c => c.Methods.Concat(c.StaticMethods)).Select(m => m.Function),
        .. file.Mixins.SelectMany(m => m.Methods).Select(m => m.Function),
        .. file.Extensions.SelectMany(e => e.Methods)
    ];
}
