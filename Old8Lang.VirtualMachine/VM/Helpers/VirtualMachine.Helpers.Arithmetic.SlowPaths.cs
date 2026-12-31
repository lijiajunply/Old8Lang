using System.Runtime.CompilerServices;
using System.Text;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>VirtualMachine 算术运算的慢路径（动态值、重载与字符串重复）。</summary>
public partial class VirtualMachine
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private object AddSlow(object? a, object? b, SourcePosition position)
    {
        // 检查是否是 BytecodeObjectInstance（运算符重载）
        if (a is BytecodeObjectInstance objA)
        {
            // 尝试调用 _add 方法
            var result = TryCallOperatorMethod(objA, "_add", b);
            if (result != null)
                return result;

            throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _add: " + objA.ClassName);
        }

        // 检查是否是 AnyLangValue（运算符重载）
        if (a is AnyLangValue anyA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return anyA.Plus(bValue);
            }
            catch (InvalidOperationError)
            {
                // 如果没有定义 _add 方法，抛出错误
                throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _add: " + anyA.ClassId.IdName);
            }
        }

        // 检查是否是 LangValueType（IntLangValue, DoubleLangValue 等）
        if (a is LangValueType langValueA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return PlusLang(langValueA, bValue, position);
            }
            catch (InvalidOperationError ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行加法: {ex.Message}");
            }
        }

        // 检查 b 是否是 LangValueType（处理基本类型 + LangValueType 的情况）
        if (b is LangValueType langValueB)
        {
            var aValue = ConvertToLangValueType(a);
            try
            {
                return PlusLang(aValue, langValueB, position);
            }
            catch (InvalidOperationError ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行加法: {ex.Message}");
            }
        }

        // 字符串 + 任意值：按语言显示规则转换（bool -> true、列表 -> [1, 2]、null -> null），
        // 与解释器/IL 一致；CLR ToString 会得到 True / System.Int32[]。
        if (a is string || b is string)
        {
            return Runtime.VMValueFormatter.ToDisplayString(a) +
                   Runtime.VMValueFormatter.ToDisplayString(b);
        }

        // 数组拼接：arr + [item] 或 [item] + arr
        if (a is object[] arrA && b is object[] arrB)
        {
            var result = new object[arrA.Length + arrB.Length];
            Array.Copy(arrA, 0, result, 0, arrA.Length);
            Array.Copy(arrB, 0, result, arrA.Length, arrB.Length);
            return result;
        }

        // 列表拼接：VM 的列表字面量是原生 List<object?>（与解释器 ListLangValue 对应）。
        if (a is List<object?> listA && b is List<object?> listB)
        {
            var result = new List<object?>(listA.Count + listB.Count);
            result.AddRange(listA);
            result.AddRange(listB);
            return result;
        }

        throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行加法");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object SubSlow(object? a, object? b, SourcePosition position)
    {
        // 检查是否是 BytecodeObjectInstance（运算符重载）
        if (a is BytecodeObjectInstance objA)
        {
            var result = TryCallOperatorMethod(objA, "_sub", b);
            if (result != null)
                return result;
            throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _sub: " + objA.ClassName);
        }

        // 检查是否是 AnyLangValue（运算符重载）
        if (a is AnyLangValue anyA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return anyA.Minus(bValue);
            }
            catch (InvalidOperationError)
            {
                throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _sub: " + anyA.ClassId.IdName);
            }
        }

        // 检查是否是 LangValueType（IntLangValue, DoubleLangValue 等）
        if (a is LangValueType langValueA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return MinusLang(langValueA, bValue, position);
            }
            catch (InvalidOperationError ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行减法: {ex.Message}");
            }
        }

        throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行减法");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object MulSlow(object? a, object? b, SourcePosition position)
    {
        // 检查是否是 BytecodeObjectInstance（运算符重载）
        if (a is BytecodeObjectInstance objA)
        {
            var result = TryCallOperatorMethod(objA, "_mul", b);
            if (result != null)
                return result;
            throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _mul: " + objA.ClassName);
        }

        // 检查是否是 AnyLangValue（运算符重载）
        if (a is AnyLangValue anyA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return anyA.Times(bValue);
            }
            catch (InvalidOperationError)
            {
                throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _mul: " + anyA.ClassId.IdName);
            }
        }

        // 字符串重复：“abc” * 3 与 3 * “abc”
        // 与解释器 StringLangValue.Times 同口径：次数为 0 或负数得到空串。
        if (TryGetStringRepeat(a, b, out var repeated, out var repeatCount))
        {
            return RepeatText(repeated, repeatCount);
        }

        // 检查是否是 LangValueType（IntLangValue, DoubleLangValue 等）
        if (a is LangValueType langValueA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return TimesLang(langValueA, bValue, position);
            }
            catch (InvalidOperationError ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行乘法: {ex.Message}");
            }
        }

        throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行乘法");
    }

    /// <summary>
    /// 识别字符串 × 整数（两种操作数顺序都接受）。
    /// </summary>
    private static bool TryGetStringRepeat(object? a, object? b, out string text, out int count)
    {
        if (a is string leftText && TryGetRepeatCount(b, out count))
        {
            text = leftText;
            return true;
        }

        if (b is string rightText && TryGetRepeatCount(a, out count))
        {
            text = rightText;
            return true;
        }

        text = string.Empty;
        count = 0;
        return false;
    }

    private static bool TryGetRepeatCount(object? value, out int count)
    {
        switch (value)
        {
            case int intCount:
                count = intCount;
                return true;
            case long longCount:
                count = (int)Math.Clamp(longCount, int.MinValue, int.MaxValue);
                return true;
            default:
                count = 0;
                return false;
        }
    }

    private static string RepeatText(string text, int count)
    {
        if (count <= 0 || text.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length * count > 0 ? text.Length * count : text.Length);
        for (var i = 0; i < count; i++)
        {
            builder.Append(text);
        }

        return builder.ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object DivSlow(object? a, object? b, SourcePosition position)
    {
        // 检查是否是 BytecodeObjectInstance（运算符重载）
        if (a is BytecodeObjectInstance objA)
        {
            var result = TryCallOperatorMethod(objA, "_div", b);
            if (result != null)
                return result;
            throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _div: " + objA.ClassName);
        }

        // 检查是否是 AnyLangValue（运算符重载）
        if (a is AnyLangValue anyA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return anyA.Divide(bValue);
            }
            catch (InvalidOperationError)
            {
                throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _div: " + anyA.ClassId.IdName);
            }
        }

        // 检查是否是 LangValueType（IntLangValue, DoubleLangValue 等）
        if (a is LangValueType langValueA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return DivideLang(langValueA, bValue, position);
            }
            catch (InvalidOperationError ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行除法: {ex.Message}");
            }
        }

        throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行除法");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private object ModSlow(object? a, object? b)
    {
        // 检查是否是 BytecodeObjectInstance（运算符重载）
        if (a is BytecodeObjectInstance objA)
        {
            var result = TryCallOperatorMethod(objA, "_mod", b);
            if (result != null)
                return result;
            throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _mod: " + objA.ClassName);
        }

        // 检查是否是 AnyLangValue（运算符重载）
        if (a is AnyLangValue anyA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return anyA.Mod(bValue);
            }
            catch (InvalidOperationError)
            {
                throw new InvalidOperationError(new SourcePosition(), "不支持运算符 _mod: " + anyA.ClassId.IdName);
            }
        }

        // 检查是否是 LangValueType（IntLangValue, DoubleLangValue 等）
        if (a is LangValueType langValueA)
        {
            var bValue = ConvertToLangValueType(b);
            try
            {
                return langValueA.Mod(bValue);
            }
            catch (InvalidOperationError ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行取模: {ex.Message}");
            }
        }

        throw new InvalidOperationError(new SourcePosition(), $"无法对类型 {DescribeValueType(a)} 和 {DescribeValueType(b)} 执行取模");
    }
}
