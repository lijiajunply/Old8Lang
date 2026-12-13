using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;

namespace Old8Lang.Compiler.Verification;

/// <summary>
/// 轻量 IL 反汇编器。
/// </summary>
/// <remarks>
/// <see cref="DynamicMethod"/> 没有 PDB，<c>-il</c> 的诊断只能依赖编译器记录的
/// <see cref="IlDebugMap"/>。传入位置映射后，反汇编会在每条语句的标记指令前输出
/// <c>.old8</c> 源码位置与该行原文，便于把 IL 指令和源码对照起来。
/// 元数据 Token（字符串/方法/字段/类型）会解析成可读名称；解析失败时退回十六进制。
/// </remarks>
public static class IlDisassembler
{
    private static readonly Dictionary<short, OpCode> OpCodeMap = BuildOpCodeMap();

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
        byte[]? il;
        object? dynamicScope = null;
        ILGenerator? generator = null;
        if (method is DynamicMethod dynamicMethod)
        {
            // DynamicMethod 不支持 GetMethodBody()，改为反射读取 ILGenerator 的 IL 流。
            il = DynamicMethodIlReader.TryGetIl(dynamicMethod, out var length, out dynamicScope, out generator);
            if (il == null) return $"{DescribeMethod(method)}: <dynamic method IL unavailable>";
            if (length <= 0) return $"{DescribeMethod(method)}: <empty>";
            if (length < il.Length)
            {
                var trimmed = new byte[length];
                Array.Copy(il, trimmed, length);
                il = trimmed;
            }
        }
        else
        {
            var body = method.GetMethodBody();
            if (body == null) return $"{DescribeMethod(method)}: <no body>";

            il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return $"{DescribeMethod(method)}: <empty>";
        }

        var locations = BuildLocationLookup(debugMap, generator);
        var sourceLines = new Dictionary<string, string[]?>(StringComparer.Ordinal);
        var sb = new StringBuilder();
        sb.AppendLine(DescribeMethod(method));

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

            var op = ReadOpCode(il, ref offset);
            sb.Append(start.ToString("X4"));
            sb.Append(": ");
            sb.Append(op.Name);

            int token;
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineI:
                    sb.Append(' ');
                    sb.Append((sbyte)il[offset]);
                    offset += 1;
                    break;
                case OperandType.InlineI:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToInt32(il, offset));
                    offset += 4;
                    break;
                case OperandType.InlineI8:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToInt64(il, offset));
                    offset += 8;
                    break;
                case OperandType.ShortInlineR:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToSingle(il, offset));
                    offset += 4;
                    break;
                case OperandType.InlineR:
                    sb.Append(' ');
                    sb.Append(BitConverter.ToDouble(il, offset));
                    offset += 8;
                    break;
                case OperandType.ShortInlineBrTarget:
                    {
                        sbyte delta = (sbyte)il[offset];
                        offset += 1;
                        int target = offset + delta;
                        sb.Append(' ');
                        sb.Append(target.ToString("X4"));
                        break;
                    }
                case OperandType.InlineBrTarget:
                    {
                        int delta = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        int target = offset + delta;
                        sb.Append(' ');
                        sb.Append(target.ToString("X4"));
                        break;
                    }
                case OperandType.InlineSwitch:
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
                case OperandType.InlineString:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineSig:
                    {
                        token = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        sb.Append(' ');
                        sb.Append(dynamicScope != null
                            ? DynamicMethodIlReader.ResolveToken(dynamicScope, token)
                            : ResolveToken(method, op.OperandType, token));
                        break;
                    }
                case OperandType.ShortInlineVar:
                    sb.Append(' ');
                    sb.Append(il[offset]);
                    offset += 1;
                    break;
                case OperandType.InlineVar:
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
    /// 结构化反汇编方法 IL（与文本反汇编共用同一解码器、动态 Token 解析和 <see cref="IlDebugMap"/> 源码映射）。
    /// 绝不执行目标方法。
    /// </summary>
    public static StructuredIlMethod DisassembleStructured(
        MethodBase method,
        IlDebugMap? debugMap = null,
        bool isEntryMethod = false)
    {
        var signature = DescribeMethod(method);
        var isDynamic = method is DynamicMethod;
        byte[]? il;
        object? dynamicScope = null;
        ILGenerator? generator = null;

        if (method is DynamicMethod dynamicMethod)
        {
            il = DynamicMethodIlReader.TryGetIl(dynamicMethod, out var length, out dynamicScope, out generator);
            if (il is null)
            {
                return new StructuredIlMethod(
                    method.Name,
                    method.DeclaringType?.FullName,
                    signature,
                    isEntryMethod,
                    true,
                    "unavailable",
                    "当前运行时无法读取此 DynamicMethod 的 IL 字节流。",
                    0,
                    []);
            }

            if (length <= 0)
            {
                return new StructuredIlMethod(
                    method.Name,
                    method.DeclaringType?.FullName,
                    signature,
                    isEntryMethod,
                    true,
                    "empty",
                    "方法体为空。",
                    0,
                    []);
            }

            if (length < il.Length)
            {
                var trimmed = new byte[length];
                Array.Copy(il, trimmed, length);
                il = trimmed;
            }
        }
        else
        {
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

            il = body.GetILAsByteArray();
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
        }

        var locations = BuildLocationLookup(debugMap, generator);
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

            var op = ReadOpCode(il, ref offset);
            string operandDisplay = "";
            var branchTargets = new List<int>();

            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineI:
                    operandDisplay = ((sbyte)il[offset]).ToString();
                    offset += 1;
                    break;
                case OperandType.InlineI:
                    operandDisplay = BitConverter.ToInt32(il, offset).ToString();
                    offset += 4;
                    break;
                case OperandType.InlineI8:
                    operandDisplay = BitConverter.ToInt64(il, offset).ToString();
                    offset += 8;
                    break;
                case OperandType.ShortInlineR:
                    operandDisplay = BitConverter.ToSingle(il, offset).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    offset += 4;
                    break;
                case OperandType.InlineR:
                    operandDisplay = BitConverter.ToDouble(il, offset).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    offset += 8;
                    break;
                case OperandType.ShortInlineBrTarget:
                {
                    sbyte delta = (sbyte)il[offset];
                    offset += 1;
                    int target = offset + delta;
                    branchTargets.Add(target);
                    operandDisplay = $"IL_{target:X4}";
                    break;
                }
                case OperandType.InlineBrTarget:
                {
                    int delta = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    int target = offset + delta;
                    branchTargets.Add(target);
                    operandDisplay = $"IL_{target:X4}";
                    break;
                }
                case OperandType.InlineSwitch:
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
                case OperandType.InlineString:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineSig:
                {
                    int token = BitConverter.ToInt32(il, offset);
                    offset += 4;
                    operandDisplay = dynamicScope is not null
                        ? DynamicMethodIlReader.ResolveToken(dynamicScope, token)
                        : ResolveToken(method, op.OperandType, token);
                    break;
                }
                case OperandType.ShortInlineVar:
                    operandDisplay = il[offset].ToString();
                    offset += 1;
                    break;
                case OperandType.InlineVar:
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
        ILGenerator? generator)
    {
        var lookup = new Dictionary<int, IlDebugLocation>();
        if (debugMap == null || generator == null)
        {
            return lookup;
        }

        foreach (var location in debugMap.GetLocations(generator))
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

    private static string ResolveToken(MethodBase method, OperandType operandType, int token)
    {
        if (operandType == OperandType.InlineSig)
        {
            return $"<sig 0x{token:X8}>";
        }

        try
        {
            var module = method.Module;
            switch (operandType)
            {
                case OperandType.InlineString:
                    {
                        var value = module.ResolveString(token);
                        return value.Length <= 120 ? $"\"{value}\"" : $"\"{value[..117]}...\"";
                    }
                case OperandType.InlineMethod:
                    {
                        var resolved = module.ResolveMethod(token, method.DeclaringType?.GetGenericArguments(), null);
                        return resolved == null ? $"0x{token:X8}" : DescribeMethod(resolved);
                    }
                case OperandType.InlineField:
                    {
                        var resolved = module.ResolveField(token, method.DeclaringType?.GetGenericArguments(), null);
                        return resolved == null
                            ? $"0x{token:X8}"
                            : $"{resolved.DeclaringType?.Name}::{resolved.Name}";
                    }
                case OperandType.InlineType:
                case OperandType.InlineTok:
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

    private static string DescribeMethod(MethodBase method)
    {
        var declaringType = method.DeclaringType?.FullName;
        return string.IsNullOrEmpty(declaringType) ? method.Name : $"{declaringType}.{method.Name}";
    }

    private static OpCode ReadOpCode(byte[] il, ref int offset)
    {
        byte code = il[offset++];
        if (code != 0xFE)
        {
            return OpCodeMap[(short)code];
        }

        byte code2 = il[offset++];
        short value = (short)(0xFE00 | code2);
        return OpCodeMap[value];
    }

    private static Dictionary<short, OpCode> BuildOpCodeMap()
    {
        var map = new Dictionary<short, OpCode>();
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is OpCode op)
            {
                map[op.Value] = op;
            }
        }
        return map;
    }

    /// <summary>
    /// 反射读取 <see cref="DynamicMethod"/> 的 IL 流与动态 Token 表。
    /// </summary>
    /// <remarks>
    /// 这是 .NET 未公开的运行时结构，仅在诊断/反汇编路径使用；任何一步失败都退化为
    /// “无法读取”，不影响正常编译与执行。
    /// </remarks>
    private static class DynamicMethodIlReader
    {
        private static FieldInfo? FindField(object target, string name)
        {
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
                if (field != null)
                {
                    return field;
                }
            }
            return null;
        }

        public static byte[]? TryGetIl(
            DynamicMethod method,
            out int length,
            out object? scope,
            out ILGenerator? generator)
        {
            length = 0;
            scope = null;
            generator = null;
            try
            {
                if ((FindField(method, "_ilGenerator") ?? FindField(method, "m_ILGenerator"))?.GetValue(method)
                    is not ILGenerator ilGenerator)
                {
                    return null;
                }

                generator = ilGenerator;
                scope = FindField(ilGenerator, "m_scope")?.GetValue(ilGenerator);
                var stream = FindField(ilGenerator, "m_ILStream")?.GetValue(ilGenerator) as byte[];
                length = FindField(ilGenerator, "m_length")?.GetValue(ilGenerator) is int value ? value : 0;
                return stream;
            }
            catch (Exception ex) when (ex is FieldAccessException or InvalidOperationException or NotSupportedException)
            {
                return null;
            }
        }

        private static string DescribeDynamicMethod(RuntimeMethodHandle handle)
        {
            try
            {
                var method = MethodBase.GetMethodFromHandle(handle);
                return method == null ? $"<method 0x{handle.Value:X}>" : DescribeMethod(method);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return "<method handle>";
            }
        }

        private static string DescribeDynamicField(RuntimeFieldHandle handle)
        {
            try
            {
                var field = FieldInfo.GetFieldFromHandle(handle);
                return $"{field.DeclaringType?.Name}::{field.Name}";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return "<field handle>";
            }
        }

        public static string ResolveToken(object scope, int token)
        {
            try
            {
                if (FindField(scope, "m_tokens")?.GetValue(scope) is not IList tokens)
                {
                    return $"0x{token:X8}";
                }

                // 动态 Token 的 rid 直接是 m_tokens 的下标（0 号槽位保留为空）。
                var index = token & 0x00FFFFFF;
                if (index < 0 || index >= tokens.Count)
                {
                    return $"0x{token:X8}";
                }

                return tokens[index] switch
                {
                    string text => text.Length <= 120 ? $"\"{text}\"" : $"\"{text[..117]}...\"",
                    RuntimeMethodHandle handle => DescribeDynamicMethod(handle),
                    RuntimeFieldHandle handle => DescribeDynamicField(handle),
                    MethodBase resolved => DescribeMethod(resolved),
                    FieldInfo field => $"{field.DeclaringType?.Name}::{field.Name}",
                    Type type => type.FullName ?? type.Name,
                    null => $"0x{token:X8}",
                    var other => other.ToString() ?? $"0x{token:X8}"
                };
            }
            catch (Exception ex) when (ex is FieldAccessException or InvalidOperationException or NotSupportedException)
            {
                return $"0x{token:X8}";
            }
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
