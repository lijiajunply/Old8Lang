using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Helpers;

/// <summary>
/// 计算表达式在编译期的逻辑类型（<see cref="ITypeInfo"/>），保留联合类型与集合元素类型。
/// </summary>
/// <remarks>
/// IL 发射仍然使用 <see cref="TypeInferenceVisitor"/> 返回的 CLR 类型；
/// 逻辑类型只写入 <see cref="LocalManager.LogicalVarTypes"/>，供窄化与后续逻辑推理使用。
/// </remarks>
internal static class LogicalTypeResolver
{
    /// <summary>
    /// 计算表达式的逻辑类型。
    /// </summary>
    public static ITypeInfo Resolve(LangExpression? expression, LocalManager local)
    {
        switch (expression)
        {
            case null:
                return VoidTypeInfo.Instance;

            case ScalarLiteralExpression literal:
                return literal.Kind switch
                {
                    LiteralKind.Int => new PrimitiveTypeInfo("int"),
                    LiteralKind.Double => new PrimitiveTypeInfo("double"),
                    LiteralKind.String => new PrimitiveTypeInfo("string"),
                    LiteralKind.RawString => new PrimitiveTypeInfo("string"),
                    LiteralKind.Bool => new PrimitiveTypeInfo("bool"),
                    LiteralKind.Char => new PrimitiveTypeInfo("char"),
                    LiteralKind.Null => NullTypeInfo.Instance,
                    _ => AnyTypeInfo.Instance
                };

            // 集合字面量：物理容器仍是 List<object>/object[]，逻辑元素类型取所有元素的合并。
            case ListLiteralExpression list:
            {
                var elementType = TypeUnifier.FindLogicalCommonType(
                    list.Elements.Select(element => Resolve(element, local)));
                return GenericOf("list", elementType);
            }

            case ArrayLiteralExpression array:
            {
                var elementType = TypeUnifier.FindLogicalCommonType(
                    array.Elements.Select(element => Resolve(element, local)));
                return GenericOf("array", elementType);
            }

            case DictionaryLiteralExpression dictionary:
            {
                var keyType = TypeUnifier.FindLogicalCommonType(
                    dictionary.Entries.Select(entry => Resolve(entry.Key, local)));
                var valueType = TypeUnifier.FindLogicalCommonType(
                    dictionary.Entries.Select(entry => Resolve(entry.Value, local)));
                return GenericOf("dict", keyType, valueType);
            }

            case LangId id:
            {
                if (local.NarrowedVarTypes.TryGetValue(id.IdName, out var narrowed))
                {
                    return ClrTypeLowering.FromClrType(narrowed);
                }

                if (local.LogicalVarTypes.TryGetValue(id.IdName, out var logical))
                {
                    return logical;
                }

                return ClrTypeLowering.FromClrType(
                    id.Accept(new TypeInferenceVisitor(local)));
            }

            default:
                return ClrTypeLowering.FromClrType(expression.Accept(new TypeInferenceVisitor(local)));
        }
    }

    private static ITypeInfo GenericOf(string name, params ITypeInfo[] arguments)
    {
        var parameters = Enumerable.Range(0, arguments.Length).Select(index => $"T{index}").ToList();
        var definition = new GenericTypeInfo(name, parameters);
        var mapping = new Dictionary<string, ITypeInfo>();
        for (var i = 0; i < parameters.Count; i++)
        {
            mapping[parameters[i]] = arguments[i];
        }

        return definition.Instantiate(mapping);
    }
}
