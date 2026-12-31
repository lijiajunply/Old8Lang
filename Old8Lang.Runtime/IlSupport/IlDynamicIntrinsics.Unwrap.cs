using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Execution;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;
namespace Old8Lang.Runtime.IlSupport;

public static partial class IlDynamicIntrinsics
{
    public static object? UnwrapResult(LangValueType value) => value switch
    {
        VoidLangValue or TupleLangValue => value,
        ListLangValue { IsImmutable: true } => value,
        DictionaryLangValue { IsImmutable: true } => value,
        _ => IlValueBridge.Unwrap(value)
    };

    private static object? UnwrapNative(object? value) =>
        value is LangValueType langValue ? IlValueBridge.Unwrap(langValue) : value;
}
