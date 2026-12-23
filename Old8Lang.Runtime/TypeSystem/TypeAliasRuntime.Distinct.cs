using System.Collections;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.TypeSystem;

/// <summary>模块级类型声明的运行期登记与共享校验（透明别名、字面量类型、精化类型与强类型前缀）。</summary>

public static partial class TypeAliasRuntime
{
    public static bool IsDistinctTypeName(string name) =>
        Aliases.TryGetValue(name, out var info) && info.IsDistinct;

    public static bool TryCreateDistinct(string name, IReadOnlyList<LangValueType> arguments,
        SourcePosition position, out LangValueType result)
    {
        if (!Aliases.TryGetValue(name, out var info) || !info.IsDistinct)
        {
            result = NullLangValue.Instance;
            return false;
        }

        var displayName = info.Name;
        if (arguments.Count != 1)
            throw new ArgumentError(position, $"强类型别名 '{displayName}' 构造需要且只能接受 1 个底层标量实参");

        var baseType = info.BaseType ?? info.TargetType;
        var argument = arguments[0];
        if (argument is NullLangValue or DistinctValueLangValue)
            throw new TypeError(position, baseType, argument.TypeToString(),
                $"强类型别名 '{displayName}' 只能由显式底层标量构造");
        var actualType = TypeChecker.GetLangValueType(argument);
        if (!string.Equals(ActualScalarType(argument), baseType, StringComparison.Ordinal) &&
            !TypeChecker.IsAssignmentCompatible(baseType, actualType))
        {
            throw new TypeError(position, baseType, actualType,
                $"强类型别名 '{displayName}' 构造实参类型不匹配");
        }

        result = new DistinctValueLangValue(info.Identity, info.Name, argument, position);
        return true;
    }

    private static string ActualScalarType(LangValueType value) => value switch
    {
        IntLangValue => "int",
        DoubleLangValue => "double",
        BoolLangValue => "bool",
        StringLangValue => "string",
        CharLangValue => "char",
        _ => value.TypeToString()
    };

    /// <summary>IL/VM 构造入口：把运行期原始标量包成强类型别名值。</summary>
    public static object CreateDistinctFromObjects(string name, object?[] arguments, SourcePosition position)
    {
        var values = arguments.Select(Old8Lang.InstanceMethods.Core.IlValueBridge.Wrap).ToList();
        TryCreateDistinct(name, values, position, out var result);
        return result;
    }


    /// <summary>返回模块块中直接声明的类型别名名称集合。</summary>
    public static HashSet<string> DeclaredAliasNames(BlockStatement block) =>
        [.. CollectDeclarations(block).Keys];
}
