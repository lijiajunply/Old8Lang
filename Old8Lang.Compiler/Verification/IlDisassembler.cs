using System.Reflection;
using System.Text;
using System.Globalization;

namespace Old8Lang.Compiler.Verification;

/// <summary>
/// 轻量 IL 反汇编器。
/// </summary>
/// <remarks>
/// 传入位置映射后，反汇编会在每条语句的标记指令前输出
/// <c>.old8</c> 源码位置与该行原文，便于把 IL 指令和源码对照起来。
/// 元数据 Token（字符串/方法/字段/类型）会解析成可读名称；解析失败时退回十六进制。
/// </remarks>
public static class IlDisassembler
{
    /// <summary>反汇编方法的 IL（不穿插源码）。</summary>
    public static string Disassemble(MethodBase method)
    {
        return Disassemble(method, debugMap: null);
    }

    /// <summary>
    /// 反汇编方法的 IL；提供位置映射时穿插源码位置与源码行。
    /// </summary>
    /// <param name="method">目标方法。</param>
    /// <param name="debugMap">编译器记录的位置映射，可为空。</param>
    public static string Disassemble(MethodBase method, IlDebugMap? debugMap)
    {
        var body = method.GetMethodBody();
        if (body == null) return $"{IlInstructionDecoder.DescribeMethod(method)}: <no body>";

        var il = body.GetILAsByteArray();
        if (il == null || il.Length == 0) return $"{IlInstructionDecoder.DescribeMethod(method)}: <empty>";

        var locations = BuildLocationLookup(debugMap, method);
        var sourceLines = new Dictionary<string, string[]?>(StringComparer.Ordinal);
        var sb = new StringBuilder();
        sb.AppendLine(IlInstructionDecoder.DescribeMethod(method));

        int offset = 0;
        IlDebugLocation? lastLocation = null;
        while (offset < il.Length)
        {
            int start = offset;

            if (locations.TryGetValue(start, out var location) && location != lastLocation)
            {
                AppendSourceLocation(sb, location, sourceLines);
                lastLocation = location;
            }

            var op = IlInstructionDecoder.ReadOpCode(il, ref offset);
            sb.Append(start.ToString("X4"));
            sb.Append(": ");
            sb.Append(op.Name);

            int token;
            switch (op.OperandType)
            {
                case IlOperandType.InlineNone:
                    break;
                case IlOperandType.ShortInlineI:
                    sb.Append(' ');
                    sb.Append((sbyte)il[offset]);
                    offset += 1;
                    break;
                case IlOperandType.InlineI:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToInt32(il, offset));
                    offset += 4;
                    break;
                case IlOperandType.InlineI8:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToInt64(il, offset));
                    offset += 8;
                    break;
                case IlOperandType.ShortInlineR:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToSingle(il, offset).ToString(CultureInfo.InvariantCulture));
                    offset += 4;
                    break;
                case IlOperandType.InlineR:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToDouble(il, offset).ToString(CultureInfo.InvariantCulture));
                    offset += 8;
                    break;
                case IlOperandType.ShortInlineBrTarget:
                    {
                        sbyte delta = (sbyte)il[offset];
                        offset += 1;
                        int target = offset + delta;
                        sb.Append(' ');
                        sb.Append(target.ToString("X4"));
                        break;
                    }
                case IlOperandType.InlineBrTarget:
                    {
                        int delta = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        int target = offset + delta;
                        sb.Append(' ');
                        sb.Append(target.ToString("X4"));
                        break;
                    }
                case IlOperandType.InlineSwitch:
                    {
                        int count = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        sb.Append(" (");
                        for (int i = 0; i < count; i++)
                        {
                            int delta = BitConverter.ToInt32(il, offset);
                            offset += 4;
                            int target = offset + delta;
                            if (i > 0) sb.Append(", ");
                            sb.Append(target.ToString("X4"));
                        }
                        sb.Append(')');
                        break;
                    }
                case IlOperandType.InlineString:
                case IlOperandType.InlineField:
                case IlOperandType.InlineMethod:
                case IlOperandType.InlineType:
                case IlOperandType.InlineTok:
                case IlOperandType.InlineSig:
                    {
                        token = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        sb.Append(' ');
                        sb.Append(ResolveToken(method, op.OperandType, token));
                        break;
                    }
                case IlOperandType.ShortInlineVar:
                    sb.Append(' ');
                    sb.Append(il[offset]);
                    offset += 1;
                    break;
                case IlOperandType.InlineVar:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToUInt16(il, offset));
                    offset += 2;
                    break;
                default:
                    sb.Append(" <unknown>");
                    break;
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>
    /// 结构化反汇编方法 IL（与文本反汇编共用同一解码器和 <see cref="IlDebugMap"/> 源码映射）。
    /// 绝不执行目标方法。
    /// </summary>
    public static StructuredIlMethod DisassembleStructured(
        MethodBase method,
        IlDebugMap? debugMap = null,
        bool isEntryMethod = false)
    {
        var signature = IlInstructionDecoder.DescribeMethod(method);
        const bool isDynamic = false;
        var body = method.GetMethodBody();
        if (body is null)
        {
            return new StructuredIlMethod(
                method.Name,
                method.DeclaringType?.FullName,
                signature,
                isEntryMethod,
                false,
                "no_body",
                "方法没有托管 IL 方法体。",
                0,
                []);
        }

        var il = body.GetILAsByteArray();
        if (il is null || il.Length == 0)
        {
            return new StructuredIlMethod(
                method.Name,
                method.DeclaringType?.FullName,
                signature,
                isEntryMethod,
                false,
                "empty",
                "方法体为空。",
                0,
                []);
        }

        var locations = BuildLocationLookup(debugMap, method);
        var instructions = new List<StructuredIlInstruction>();
        int offset = 0;
        IlDebugLocation? currentLocation = null;

        while (offset < il.Length)
        {
            int start = offset;
            if (locations.TryGetValue(start, out var loc))
            {
                currentLocation = loc;
            }

            var op = IlInstructionDecoder.ReadOpCode(il, ref offset);
            string operandDisplay = "";
            var branchTargets = new List<int>();

            switch (op.OperandType)
            {
                case IlOperandType.InlineNone:
                    break;
                case IlOperandType.ShortInlineI:
                    operandDisplay = ((sbyte)il[offset]).ToString();
                    offset += 1;
                    break;
                case IlOperandType.InlineI:
                    operandDisplay = BitConverter.ToInt32(il, offset).ToString();
                    offset += 4;
                    break;
                case IlOperandType.InlineI8:
                    operandDisplay = BitConverter.ToInt64(il, offset).ToString();
                    offset += 8;
                    break;
                case IlOperandType.ShortInlineR:
                    operandDisplay = BitConverter.ToSingle(il, offset).ToString(CultureInfo.InvariantCulture);
                    offset += 4;
                    break;
                case IlOperandType.InlineR:
                    operandDisplay = BitConverter.ToDouble(il, offset).ToString(CultureInfo.InvariantCulture);
                    offset += 8;
                    break;
                case IlOperandType.ShortInlineBrTarget:
                {
                    sbyte delta = (sbyte)il[offset];
                    offset += 1;
                    int target = offset + delta;
                    branchTargets.Add(target);
                    operandDisplay = $"IL_{target:X4}";
                    break;
                }
                case IlOperandType.InlineBrTarget:
                {
                    int delta = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    int target = offset + delta;
                    branchTargets.Add(target);
                    operandDisplay = $"IL_{target:X4}";
                    break;
                }
                case IlOperandType.InlineSwitch:
                {
                    int count = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    var targets = new List<string>(count);
                    for (int i = 0; i < count; i++)
                    {
                        int delta = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        int target = offset + delta;
                        branchTargets.Add(target);
                        targets.Add($"IL_{target:X4}");
                    }
                    operandDisplay = $"({string.Join(", ", targets)})";
                    break;
                }
                case IlOperandType.InlineString:
                case IlOperandType.InlineField:
                case IlOperandType.InlineMethod:
                case IlOperandType.InlineType:
                case IlOperandType.InlineTok:
                case IlOperandType.InlineSig:
                {
                    int token = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    operandDisplay = ResolveToken(method, op.OperandType, token);
                    break;
                }
                case IlOperandType.ShortInlineVar:
                    operandDisplay = il[offset].ToString();
                    offset += 1;
                    break;
                case IlOperandType.InlineVar:
                    operandDisplay = BitConverter.ToUInt16(il, offset).ToString();
                    offset += 2;
                    break;
                default:
                    operandDisplay = "<unknown>";
                    break;
            }

            instructions.Add(new StructuredIlInstruction(
                Offset: start,
                OffsetHex: $"IL_{start:X4}",
                OpCode: op.Name ?? "unknown",
                OperandDisplay: operandDisplay,
                BranchTargets: branchTargets,
                SourceFile: currentLocation?.FilePath,
                SourceLine: currentLocation?.Line ?? 0,
                SourceColumn: currentLocation?.Column ?? 0,
                HasSourceMapping: currentLocation is not null && currentLocation.Line > 0));
        }

        return new StructuredIlMethod(
            method.Name,
            method.DeclaringType?.FullName,
            signature,
            isEntryMethod,
            isDynamic,
            "ok",
            null,
            il.Length,
            instructions);
    }

    private static Dictionary<int, IlDebugLocation> BuildLocationLookup(
        IlDebugMap? debugMap,
        MethodBase method)
    {
        var lookup = new Dictionary<int, IlDebugLocation>();
        if (debugMap == null)
        {
            return lookup;
        }

        foreach (var location in debugMap.GetLocations(method))
        {
            lookup.TryAdd(location.Offset, location);
        }

        return lookup;
    }

    private static void AppendSourceLocation(
        StringBuilder sb,
        IlDebugLocation location,
        Dictionary<string, string[]?> sourceLines)
    {
        var fileName = string.IsNullOrEmpty(location.FilePath) ? "<unknown>" : location.FilePath;
        sb.Append("// ").Append(fileName).Append(':').Append(location.Line).Append(':')
            .Append(location.Column + 1).AppendLine();

        var line = ReadSourceLine(fileName, location.Line, sourceLines);
        if (line != null)
        {
            sb.Append("//   ").AppendLine(line);
        }
    }

    private static string? ReadSourceLine(
        string fileName,
        int line,
        Dictionary<string, string[]?> cache)
    {
        if (line <= 0 || fileName == "<unknown>")
        {
            return null;
        }

        if (!cache.TryGetValue(fileName, out var lines))
        {
            try
            {
                lines = File.Exists(fileName) ? File.ReadAllLines(fileName) : null;
            }
            catch (IOException)
            {
                lines = null;
            }
            catch (UnauthorizedAccessException)
            {
                lines = null;
            }

            cache[fileName] = lines;
        }

        if (lines == null || line > lines.Length)
        {
            return null;
        }

        return lines[line - 1].Trim();
    }

    private static string ResolveToken(MethodBase method, IlOperandType operandType, int token)
    {
        if (operandType == IlOperandType.InlineSig)
        {
            return $"<sig 0x{token:X8}>";
        }

        try
        {
            var module = method.Module;
            switch (operandType)
            {
                case IlOperandType.InlineString:
                    {
                        var value = module.ResolveString(token);
                        return value.Length <= 120 ? $"\"{value}\"" : $"\"{value[..117]}...\"";
                    }
                case IlOperandType.InlineMethod:
                    {
                        var resolved = module.ResolveMethod(token, method.DeclaringType?.GetGenericArguments(), null);
                        return resolved == null ? $"0x{token:X8}" : IlInstructionDecoder.DescribeMethod(resolved);
                    }
                case IlOperandType.InlineField:
                    {
                        var resolved = module.ResolveField(token, method.DeclaringType?.GetGenericArguments(), null);
                        return resolved == null
                            ? $"0x{token:X8}"
                            : $"{resolved.DeclaringType?.Name}::{resolved.Name}";
                    }
                case IlOperandType.InlineType:
                case IlOperandType.InlineTok:
                    {
                        var resolved = module.ResolveType(token, method.DeclaringType?.GetGenericArguments(), null);
                        return resolved == null ? $"0x{token:X8}" : resolved.FullName ?? resolved.Name;
                    }
                default:
                    return $"0x{token:X8}";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return $"0x{token:X8}";
        }
    }

}


/// <summary>
/// 单个方法的结构化 IL 反汇编结果。
/// </summary>
public sealed record StructuredIlMethod(
    string Name,
    string? DeclaringType,
    string Signature,
    bool IsEntryMethod,
    bool IsDynamicMethod,
    string IlReadStatus,
    string? DiagnosticMessage,
    int IlByteLength,
    IReadOnlyList<StructuredIlInstruction> Instructions);

/// <summary>
/// 单条结构化 .NET IL 指令。
/// </summary>
public sealed record StructuredIlInstruction(
    int Offset,
    string OffsetHex,
    string OpCode,
    string OperandDisplay,
    IReadOnlyList<int> BranchTargets,
    string? SourceFile,
    int SourceLine,
    int SourceColumn,
    bool HasSourceMapping);
