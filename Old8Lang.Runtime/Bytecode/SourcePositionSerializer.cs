namespace Old8Lang.Bytecode;

/// <summary>
/// 字节码格式 2.0 的源位置编码：行、列与文件名，令牌值不落盘。
/// </summary>
internal static class SourcePositionSerializer
{
    internal static void Write(BinaryWriter writer, SourcePosition position)
    {
        writer.Write(position.Line);
        writer.Write(position.Column);
        writer.Write(position.FileName ?? string.Empty);
    }

    internal static SourcePosition Read(BinaryReader reader)
    {
        var line = reader.ReadInt32();
        var column = reader.ReadInt32();
        var fileName = BytecodeReadScope.ReadString(reader, "源码位置文件名");
        return new SourcePosition(line, column, string.IsNullOrEmpty(fileName) ? null : fileName);
    }
}