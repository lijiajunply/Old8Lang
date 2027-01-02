namespace Old8Lang.Bytecode.Core;

/// <summary>
/// 字节码指令
/// </summary>
public class Instruction
{
    /// <summary>操作码</summary>
    public OpCode OpCode { get; set; }

    /// <summary>
    /// 整数操作数快速缓存（当 <see cref="Operand"/> 为 <see cref="int"/> 时自动同步，
    /// 供 VM 热路径直接读取，避免每条指令执行 <c>(int)Operand</c> 拆箱）。
    /// </summary>
    internal int IntOperand;

    /// <summary>操作数(可选)</summary>
    public object? Operand
    {
        get => field;
        set
        {
            field = value;
            IntOperand = value is int intVal ? intVal : 0;
        }
    }

    public Instruction(OpCode opCode, object? operand = null)
    {
        OpCode = opCode;
        Operand = operand;
    }

    /// <summary>源文件路径(用于调试)</summary>
    public string? SourceFile { get; set; }

    /// <summary>源代码行号(用于调试)</summary>
    public int? LineNumber { get; set; }

    /// <summary>源代码列号(用于调试)</summary>
    public int? ColumnNumber { get; set; }

    /// <summary>
    /// 全局变量槽位的内联缓存（仅 <c>LoadGlobal</c> / <c>StoreGlobal</c> 使用）。
    /// </summary>
    /// <remarks>
    /// 运行时按需填充，不参与序列化。缓存会校验槽位的归属（见
    /// <see cref="Old8Lang.Bytecode.VM.GlobalSlot"/>），因此同一份字节码被多个虚拟机实例复用时
    /// 只会退化为一次重新解析，不会读到别的实例的全局值。
    /// </remarks>
    internal VM.GlobalSlot? CachedGlobalSlot;

    /// <summary>
    /// 闭包环境局部槽位索引提示（仅 <c>LoadGlobal</c> / <c>StoreGlobal</c> 在闭包帧内使用）。
    /// 纯整数索引，不持有任何对象引用，命中时通过变量名比对校验，跨宿主与跨线程安全。
    /// </summary>
    internal int CachedClosureSlotIndex = -1;

    /// <summary>
    /// 通用内联缓存槽（运行时按需填充，不参与序列化）。
    /// 供 GetField / SetField / CallMethod / Call / CallNative 等指令缓存分派元数据。
    /// </summary>
    internal object? InlineCache;

    /// <summary>
    /// VM 带检查整数写回融合的静态分析结果（运行时按需填充，不参与序列化）。
    /// 只描述指令序列结构，不保存任何宿主或变量值，可跨虚拟机实例安全复用。
    /// </summary>
    internal object? VmFusionHint;

    /// <summary>
    /// 设置调试信息
    /// </summary>
    public Instruction WithDebugInfo(string? sourceFile, int? lineNumber, int? columnNumber = null)
    {
        SourceFile = sourceFile;
        LineNumber = lineNumber;
        ColumnNumber = columnNumber;
        return this;
    }

    /// <summary>
    /// 写入二进制流
    /// </summary>
    public void WriteTo(BinaryWriter writer)
    {
        // 写入操作码
        writer.Write((byte)OpCode);

        // 写入操作数类型标记和值
        if (Operand == null)
        {
            writer.Write((byte)0); // 无操作数
        }
        else if (Operand is int intValue)
        {
            writer.Write((byte)1);
            writer.Write(intValue);
        }
        else if (Operand is long longValue)
        {
            writer.Write((byte)2);
            writer.Write(longValue);
        }
        else if (Operand is double doubleValue)
        {
            writer.Write((byte)3);
            writer.Write(doubleValue);
        }
        else if (Operand is string stringValue)
        {
            writer.Write((byte)4);
            writer.Write(stringValue);
        }
        else if (Operand is bool boolValue)
        {
            writer.Write((byte)5);
            writer.Write(boolValue);
        }
        else if (Operand is int[] intArrayValue)
        {
            // 2.6：整数数组操作数（LoadExtern / ImportNative 等的紧凑编码）
            writer.Write((byte)8);
            writer.Write(intArrayValue.Length);
            foreach (var item in intArrayValue)
                writer.Write(item);
        }
        else if (Operand is object?[] arrayValue)
        {
            // 支持数组类型的操作数
            writer.Write((byte)6);
            writer.Write(arrayValue.Length);
            foreach (var item in arrayValue)
            {
                // 递归序列化数组元素
                if (item == null)
                {
                    writer.Write((byte)0);
                }
                else if (item is int intItem)
                {
                    writer.Write((byte)1);
                    writer.Write(intItem);
                }
                else if (item is string stringItem)
                {
                    writer.Write((byte)4);
                    writer.Write(stringItem);
                }
                else if (item is string[] stringItems)
                {
                    writer.Write((byte)7);
                    writer.Write(stringItems.Length);
                    foreach (var value in stringItems)
                        writer.Write(value);
                }
                else
                {
                    throw new NotSupportedException($"不支持的数组元素类型: {item.GetType()}");
                }
            }
        }
        else
        {
            throw new NotSupportedException($"不支持的操作数类型: {Operand.GetType()}, OpCode: {OpCode}");
        }
    }

    /// <summary>
    /// 从二进制流读取
    /// </summary>
    public static Instruction ReadFrom(BinaryReader reader)
    {
        var opCode = (OpCode)reader.ReadByte();
        var operandType = reader.ReadByte();

        object? operand = operandType switch
        {
            0 => null,
            1 => reader.ReadInt32(),
            2 => reader.ReadInt64(),
            3 => reader.ReadDouble(),
            4 => BytecodeReadScope.ReadString(reader, "指令字符串操作数"),
            5 => reader.ReadBoolean(),
            6 => ReadArray(reader),
            8 => ReadIntArray(reader),
            _ => throw new InvalidOperationException($"未知的操作数类型: {operandType}")
        };

        return new Instruction(opCode, operand);
    }

    /// <summary>
    /// 读取数组操作数
    /// </summary>
    private static object?[] ReadArray(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        BytecodeReadScope.CheckCount(length, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "指令数组操作数");
        var array = new object?[length];

        for (int i = 0; i < length; i++)
        {
            var elementType = reader.ReadByte();
            array[i] = elementType switch
            {
                0 => null,
                1 => reader.ReadInt32(),
                4 => BytecodeReadScope.ReadString(reader, "指令字符串操作数"),
                7 => ReadStringArray(reader),
                _ => throw new InvalidOperationException($"未知的数组元素类型: {elementType}")
            };
        }

        return array;
    }

    private static int[] ReadIntArray(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        BytecodeReadScope.CheckCount(length, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "指令整数数组操作数");
        if (length is < 0 or > 1_000_000)
            throw new InvalidDataException($"无效的整数数组操作数长度: {length}");
        var values = new int[length];
        for (var i = 0; i < length; i++)
            values[i] = reader.ReadInt32();
        return values;
    }

    private static string[] ReadStringArray(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        BytecodeReadScope.CheckCount(length, BytecodeReadScope.Options?.MaxCollectionEntries ?? int.MaxValue, "指令字符串数组操作数");
        var values = new string[length];
        for (var i = 0; i < length; i++)
            values[i] = BytecodeReadScope.ReadString(reader, "指令字符串操作数");
        return values;
    }

    public override string ToString()
    {
        if (Operand != null)
            return $"{OpCode} {Operand}";
        return OpCode.ToString();
    }
}
