using Old8Lang.InstanceMethods.Core;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.InstanceMethods.Implementations.Generic;

/// <summary>
/// ILangList.ToDict() - 转换为字典类型
/// 要求列表元素是键值对（元组或包含两个元素的列表）
/// </summary>
public class LangListToDictMethod : BaseLangListMethod, IIlNativeValueInstanceMethod
{
    public override string[] Names => ["ToDict", "toDict"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;
    public override Type? DeclaredReturnType => typeof(DictionaryLangValue);

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        if (instance is not ILangList langList)
            throw new InvalidOperationException("ToDict 要求实例实现 ILangList 接口");
        return ToDictLangValue(langList);
    }

    private static DictionaryLangValue ToDictLangValue(ILangList instance)
    {
        if (instance is DictionaryLangValue dictValue)
            return dictValue.IsImmutable ? dictValue.ToMutableCopy() : dictValue;

        var tuples = new List<TupleLangValue>();
        foreach (var item in instance.GetItems())
        {
            if (item is TupleLangValue tuple)
            {
                tuples.Add(tuple);
            }
            else if (item is ILangList list)
            {
                var listItems = list.GetItems().ToList();
                if (listItems.Count >= 2)
                {
                    var key = listItems[0] as LangExpression ?? new LangId(listItems[0].ToString() ?? "");
                    var value = listItems[1] as LangExpression ?? new LangId(listItems[1].ToString() ?? "");
                    tuples.Add(new TupleLangValue(key, value));
                }
            }
            else
            {
                throw new InvalidOperationException($"ToDict 要求列表元素是键值对（元组或包含两个元素的列表），但得到了 {item.GetType().Name}");
            }
        }

        return new DictionaryLangValue(tuples);
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlValueBridge.EmitLoadWrapped(instance, ilGenerator, local);
        var helper = typeof(LangListToDictMethod).GetMethod(nameof(ToDictNativeHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    public static Dictionary<object, object?> ToDictNativeHelper(LangValueType instance)
    {
        if (instance is not ILangList langList)
            throw new ArgumentException($"实例必须实现 ILangList 接口，实际是 {instance.GetType().Name}");
        var converted = ToDictLangValue(langList);
        if (converted.Value.Count == 0 && converted.Tuples.Count > 0)
            converted.Accept(RuntimeVisitors.CreateInterpreter(new VariateManager()));
        var result = new Dictionary<object, object?>();
        foreach (var (key, value) in converted.Value)
        {
            var nativeKey = IlValueBridge.Unwrap(key);
            if (nativeKey is not null)
                result[nativeKey] = IlValueBridge.Unwrap(value);
        }
        return result;
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(Dictionary<object, object?>);
    }

    protected override object? ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        // 在 VM 模式下，字典表示为 Dictionary<object, object?>
        if (instance is Dictionary<object, object?> existingDict)
        {
            return existingDict;
        }

        if (instance is DictionaryLangValue langDict)
        {
            var copy = new Dictionary<object, object?>();
            foreach (var (key, value) in langDict.Value)
            {
                var nativeKey = IlValueBridge.Unwrap(key);
                if (nativeKey is not null)
                    copy[nativeKey] = IlValueBridge.Unwrap(value);
            }

            return copy;
        }

        // 使用基类的辅助方法获取元素列表
        var items = GetItemsForVM(instance);
        var dict = new Dictionary<object, object?>();

        foreach (var item in items)
        {
            // 每个元素应该是一个包含两个元素的元组（原生或语言值）或数组/列表
            if (!TryGetPair(item, out var key, out var value))
            {
                throw new InvalidOperationException($"ToDict 要求列表元素是键值对（元组或包含两个元素的列表）");
            }

            if (key is not null)
            {
                dict[key] = value;
            }
        }

        return dict;
    }

    /// <summary>
    /// 按「键值对」语义取出前两个元素，兼容 VM 原生元组/数组/列表与语言值元组/列表。
    /// </summary>
    /// <remarks>
    /// 元组实例方法在 VM 里会先被包成 <see cref="TupleLangValue"/> 再分派，
    /// 此时元素是语言值而不是原生表示，两者都要认。
    /// </remarks>
    private static bool TryGetPair(object? item, out object? key, out object? value)
    {
        switch (item)
        {
            case Tuple<object?, object?> tuple:
                key = tuple.Item1;
                value = tuple.Item2;
                return true;
            case object?[] array when array.Length >= 2:
                key = array[0];
                value = array[1];
                return true;
            case List<object?> list when list.Count >= 2:
                key = list[0];
                value = list[1];
                return true;
            case ILangList langList:
            {
                var langItems = langList.GetItems().ToList();
                if (langItems.Count < 2)
                {
                    key = null;
                    value = null;
                    return false;
                }

                key = ToVmValue(langItems[0]);
                value = ToVmValue(langItems[1]);
                return true;
            }
            default:
                key = null;
                value = null;
                return false;
        }
    }

    /// <summary>
    /// 把语言值还原成虚拟机栈上的原生表示；元组要还原成元组编码而不是 <c>object[]</c>，
    /// 否则字典里的元组值会显示成列表。
    /// </summary>
    private static object? ToVmValue(LangValueType value)
    {
        if (value is TupleLangValue tuple)
        {
            return VmTupleShape.FromElements(tuple.GetItems().Select(item => ToVmValue(item)).ToArray());
        }

        return IlValueBridge.Unwrap(value);
    }
}
