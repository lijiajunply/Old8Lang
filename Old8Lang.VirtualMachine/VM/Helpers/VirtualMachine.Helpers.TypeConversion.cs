using System.Collections;
using System.Globalization;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 类型转换
/// </summary>
public partial class VirtualMachine
{
    private BytecodeObjectInstance ConvertDictionaryToObject(
        IDictionary dictionary, ClassMetadata targetClass, Instruction instruction)
    {
        var classFile = FindClassModule(targetClass)?.BytecodeFile ?? _bytecodeFile;
        var instance = AllocateObjectInstance(targetClass, classFile);

        foreach (DictionaryEntry entry in dictionary)
        {
            var fieldName = entry.Key switch
            {
                string name => name,
                StringLangValue name => name.Value,
                _ => null
            };
            if (fieldName == null)
                continue;

            var (declaringClass, field) = GetClassHierarchyWithFiles(targetClass, classFile)
                .SelectMany(entry => entry.Metadata.Fields.Select(field => (entry.Metadata, field)))
                .FirstOrDefault(candidate => candidate.field.Name == fieldName);
            if (field == null)
                throw new AttributeError(GetPosition(instruction), fieldName, targetClass.Name);

            ValidateFieldAccess(declaringClass, field, instruction);
            ValidateFieldType(targetClass, field, entry.Value, instruction);
            instance.Fields[fieldName] = entry.Value;
        }

        return instance;
    }

    private Dictionary<object, object?> ConvertToDict(object? value)
    {
        if (value == null) return new Dictionary<object, object?>();
        if (value is Dictionary<object, object?> dict) return dict;
        if (value is IDictionary d)
        {
            var newDict = new Dictionary<object, object?>();
            foreach (DictionaryEntry entry in d)
            {
                newDict[entry.Key] = entry.Value;
            }

            return newDict;
        }

        throw new InvalidCastException($"无法将类型 {DescribeValueType(value)} 转换为 dict");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ToStrictConditionBool(VmValue value, SourcePosition position)
    {
        return value.Kind switch
        {
            VmValueKind.Bool => value.AsBool,
            _ when value.ObjectRef is BoolLangValue boolLangValue => boolLangValue.Value,
            _ => throw new TypeError(position, "布尔类型", GetValueTypeName(value),
                "if / elif 条件必须是布尔类型")
        };
    }

    private static bool ToBool(VmValue value)
    {
        return value.Kind switch
        {
            VmValueKind.Bool => value.AsBool,
            VmValueKind.Int => value.AsInt != 0,
            VmValueKind.Null => false,
            VmValueKind.Double => Math.Abs(value.AsDouble) > 1e-10,
            VmValueKind.Long => value.AsLong != 0,
            VmValueKind.Char => true,
            _ => value.ObjectRef switch
            {
                null => false,
                BoolLangValue boolLangValue => boolLangValue.Value,
                string s => !string.IsNullOrEmpty(s),
                _ => true
            }
        };
    }

    private double ToDouble(object? value)
    {
        if (value is int i) return i;
        if (value is double d) return d;
        if (value is string s && double.TryParse(s, out double result)) return result;
        throw new CastError(new SourcePosition(), DescribeValueType(value), "double");
    }


    private string ToString(object? value)
    {
        if (value == null) return "null";
        if (value is string s) return s;

        // 处理 LangValueType（使用 ToDisplayString 而不是 ToString）
        if (value is LangValueType langValue)
        {
            return langValue.ToDisplayString();
        }

        // 处理数组
        if (value is Array array)
        {
            var items = (from object? item in array select ToString(item)).ToList();

            return "[" + string.Join(", ", items) + "]";
        }

        // 处理列表
        if (value is IList list)
        {
            var items = (from object? item in list select ToString(item)).ToList();

            return "{" + string.Join(", ", items) + "}";
        }

        // 处理字典
        if (value is IDictionary dict)
        {
            var items = (from DictionaryEntry entry in dict select $"{ToString(entry.Key)}: {ToString(entry.Value)}").ToList();

            return "{" + string.Join(", ", items) + "}";
        }

        // 处理数字类型，确保不使用科学计数法
        if (value is int || value is long || value is short || value is byte)
        {
            return value.ToString() ?? "";
        }

        if (value is double d)
        {
            // 与解释器 DoubleLangValue.ToString / VMValueFormatter 同一口径：
            // InvariantCulture 最短往返格式，整数值不带小数点，超大/超小值用科学计数法。
            return d.ToString(CultureInfo.InvariantCulture);
        }

        return value.ToString() ?? "";
    }

    /// <summary>
    /// 调用原生函数
    /// </summary>

}
