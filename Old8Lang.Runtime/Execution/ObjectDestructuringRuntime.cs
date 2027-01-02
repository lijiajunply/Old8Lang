using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Execution;

/// <summary>
/// 对象解构赋值 <c>{prop: name} &lt;- obj</c> 的运行期字段读取。
/// 解释器基线直接读取实例字段数据（不调用方法、不检查可见性），
/// IL / VM 通过本入口复用同一语义，属性缺失抛 <see cref="NameError"/>，
/// 右侧不是类实例时抛 <see cref="TypeError"/>。
/// </summary>
public static class ObjectDestructuringRuntime
{
    /// <summary>
    /// 读取解构右侧对象的指定字段。
    /// </summary>
    public static object? GetField(object? target, string fieldName)
    {
        if (RecordRuntime.TryGetRecordField(target, fieldName, out var recordValue))
        {
            return recordValue;
        }

        switch (target)
        {
            case DictionaryLangValue dictionary:
                foreach (var (key, item) in dictionary.Value)
                {
                    if (key is StringLangValue { Value: var keyText } && keyText == fieldName)
                        return item;
                }

                throw new NameError(new SourcePosition(), fieldName);

            case IDictionary rawDictionary:
                if (rawDictionary.Contains(fieldName)) return rawDictionary[fieldName];
                throw new NameError(new SourcePosition(), fieldName);

            case NativeAnyLangValue nativeAny when nativeAny.GetNativeObject() is { } nativeTarget:
                return GetField(nativeTarget, fieldName);

            case IlClassInstance ilInstance:
            {
                if (ilInstance.TryGetField(fieldName, out var fieldValue))
                    return fieldValue;
                var getterName = PropertyRuntime.GetterName(fieldName);
                if (ilInstance.TryInvokeMethodValue(getterName, new IlCallArguments([], []), out var getterValue))
                    return getterValue;
                throw new NameError(new SourcePosition(), fieldName);
            }

            case AnyLangValue any:
                if (any.InstanceData.TryGetValue(fieldName, out var instanceValue))
                {
                    return instanceValue;
                }

                throw new NameError(new SourcePosition(), fieldName);

            case BytecodeObjectInstance vmObject:
                if (vmObject.TryGetFieldVmValue(fieldName, out var vmValue))
                {
                    return vmValue.ToObject();
                }

                throw new NameError(new SourcePosition(), fieldName);

            case LangObject:
                var field = target.GetType().GetField(
                    fieldName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
                if (field is not null)
                {
                    return field.GetValue(target);
                }

                throw new NameError(new SourcePosition(), fieldName);

            case null:
                throw new TypeError(new SourcePosition(), "对象解构赋值右侧必须是对象类型");

            default:
                throw new TypeError(new SourcePosition(), "对象解构赋值右侧必须是对象类型");
        }
    }
}
