using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using System.Reflection;
using Old8Lang.AST.Visitor;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression;
/// <summary>
/// GenericInstanceExpression 的执行/编译辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class GenericInstanceExpressionRuntimeExtensions
{

    private static string GenericArgumentTypeName(Type type)
    {
        // 容器类型用解释器的叫法，便于三模式错误信息对齐。
        if (type == typeof(object[])) return "array";
        if (type == typeof(List<object>)) return "list";
        if (type == typeof(Dictionary<object, object>)) return "dict";
        return IlTypeErrors.TypeName(type);
    }

    private static bool NeedInitConversion(Type from, Type to)
    {
        if (from == to) return false;
        if (to == typeof(object)) return from.IsValueType;
        if (to.IsValueType) return from == typeof(object) || IsNumericInitType(from) || IsNumericInitType(to);
        return !to.IsValueType && !to.IsAssignableFrom(from);
    }

    private static bool IsNumericInitType(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
        type == typeof(double) || type == typeof(float);
    extension(GenericInstanceExpression node)
    {
        /// <summary>
        /// 将 ParsedTypeAnnotation 转换为 ITypeInfo
        /// </summary>
        internal ITypeInfo? ConvertParsedTypeToTypeInfo(ParsedTypeAnnotation parsedType, TypeAnnotationManager typeAnnotationManager, VariateManager manager)
        {
            // 可空类型、联合类型、交叉类型保留完整的类型名称字符串。
            // 类型推断阶段使用 NullableTypeInfo / UnionTypeInfo 表达语义；交叉类型暂无专用类型信息。
            if (parsedType.IsNullable || parsedType.IsUnion || parsedType.IsIntersection)
            {
                // 使用完整的类型名称（包括可空标记、联合、交叉等）
                var fullTypeName = parsedType.GetFullName();
                // 尝试从 TypeFamily 获取
                var existingType = typeAnnotationManager.GetTypeFamily().GetType(fullTypeName);
                if (existingType != null)
                {
                    return existingType;
                }
                // 如果不存在，创建一个 PrimitiveTypeInfo 作为占位符
                // 这样可以保留类型名称信息，供后续使用
                return new PrimitiveTypeInfo(fullTypeName);
            }

            // 处理泛型类型
            if (parsedType is { IsGeneric: true, GenericArguments: not null })
            {
                var baseType = typeAnnotationManager.GetTypeFamily().GetType(parsedType.BaseType);
                if (baseType is GenericTypeInfo genericType)
                {
                    var typeArgs = new Dictionary<string, ITypeInfo>();
                    for (int i = 0; i < parsedType.GenericArguments.Count && i < genericType.TypeParameters.Count; i++)
                    {
                        var paramName = genericType.TypeParameters[i];
                        var argType = node.ConvertParsedTypeToTypeInfo(parsedType.GenericArguments[i], typeAnnotationManager, manager);
                        if (argType != null)
                        {
                            typeArgs[paramName] = argType;
                        }
                    }
                    return genericType.Instantiate(typeArgs);
                }
            }

            // 优先从当前泛型上下文（泛型函数 / 泛型类方法）解析类型参数
            if (manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } currentMapping &&
                currentMapping.TryGetValue(parsedType.BaseType, out var mappedTypeInfo))
            {
                return mappedTypeInfo;
            }

            // 处理基本类型
            var typeInfo = typeAnnotationManager.GetTypeFamily().GetType(parsedType.BaseType);
            if (typeInfo != null)
            {
                return typeInfo;
            }

            // 尝试从 manager 中获取用户定义的类
            var value = manager.GetAny(new LangId(parsedType.BaseType));
            if (value is TypeTemplate tt)
            {
                // 创建 ClassTypeInfo 代理
                return new ClassTypeInfo(
                    tt.ClassName,
                    baseType: null, // 暂时为 null，因为需要递归解析父类
                    interfaceNames: tt.ImplementsNames
                );
            }

            return null;
        }
    }
}
