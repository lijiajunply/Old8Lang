using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.InstanceMethods.Implementations.Generic;

/// <summary>
/// ILangList.Count() - 返回列表长度
/// 适用于所有实现 ILangList 接口的类型
/// </summary>
public class LangListCountMethod : BaseLangListMethod
{
    // Length 与 Count 同为集合长度口径（IL/VM 原生支持 Length）。
    public override string[] Names => ["Count", "count", "Length", "length"];
    public override string[]? ParameterNames => null;
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var length = GetLength(instance);
        return IntLangValue.Create(length, position);
    }

    public static int CountNativeHelper(LangValueType instance)
    {
        if (instance is not ILangList langList)
            throw new ArgumentException($"实例必须实现 ILangList 接口，实际是 {instance.GetType().Name}");
        return CountHelper(langList);
    }

    public static int CountHelper(ILangList langList)
    {
        return langList.GetLength();
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters)
    {
        return typeof(int);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        if (instance is ListLangValue listLangValue)
        {
            lock (listLangValue.GetSyncRoot())
            {
                return listLangValue.GetLength();
            }
        }

        // VM 下的表示是原生对象：object[] / List<object?> / Tuple<,> / Dictionary……
        // 走基类统一入口，元组（Tuple<object?, object?> 嵌套表示）也能取到长度。
        try
        {
            return GetLengthForVM(instance);
        }
        catch (ArgumentException)
        {
            throw new ArgumentException(
                $"Count 需要列表、数组或元组，当前类型：{Runtime.VMReflectionHelper.DescribeValueType(instance)}");
        }
    }
}
