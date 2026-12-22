using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.AnyValues;

/// <summary>
/// AnyLangValue 的反射扩展：绕过访问权限检查读写字段与调用方法。
/// </summary>
public static class AnyLangValueReflectionExtensions
{
    extension(AnyLangValue instance)
    {
        public LangValueType ReflectionGetField(string fieldName)
        {
            if (!instance.InstanceData.TryGetValue(fieldName, out var fieldValue))
            {
                throw new AttributeError(instance, fieldName, instance.ClassId.IdName);
            }

            return fieldValue;
        }

        public void ReflectionSetField(string fieldName, LangValueType value)
        {
            var fieldDef = instance.Metadata.FieldTable.LookupField(fieldName);
            if (fieldDef is null)
            {
                throw new AttributeError(instance, fieldName, instance.ClassId.IdName);
            }

            instance.InstanceData[fieldName] = value;
        }

        public LangValueType ReflectionInvokeMethod(string methodName, List<LangExpression> arguments, VariateManager manager)
        {
            var methods = instance.Metadata.MethodTable.LookupMethod(methodName);
            if (methods is null || methods.Count == 0)
            {
                throw new AttributeError(instance, methodName, instance.ClassId.IdName);
            }

            LangMethodInfo? matchedMethod = null;
            foreach (var method in methods)
            {
                if (method.ParameterCount == arguments.Count)
                {
                    matchedMethod = method;
                    break;
                }
            }

            if (matchedMethod is null)
            {
                throw new ArgumentError(instance.Position,
                    $"找不到匹配的方法 {methodName}，参数数量: {arguments.Count}");
            }

            return instance.ExecuteMethod(matchedMethod, arguments, null, manager);
        }
    }
}
