using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;

namespace Old8Lang.Compiler.Verification;

/// <summary>Partial implementation split from IlDisassembler.</summary>
public static partial class IlDisassembler
{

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
