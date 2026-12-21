using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Visitor;

public partial class InterpreterVisitor
{
    internal bool IsUnresolvedName(string name)
    {
        if (manager is null)
            return true;
        var id = new LangId(name);
        return manager.GetValue(id) is null && manager.GetAny(id) is null;
    }

    internal LangValueType ConstructBuiltinError(string typeName, IReadOnlyList<LangExpression> positional,
        IReadOnlyList<NamedArgument> named, SourcePosition position)
    {
        var values = positional.Select(argument => (object?)argument.Accept(this)).ToList();
        var namedValues = named
            .Select(argument => new KeyValuePair<string, object?>(argument.Name, argument.Value.Accept(this)))
            .ToList();
        var body = LangErrorFactory.Create(typeName, values, namedValues, position);
        return new ErrorLangValue(body);
    }

    internal LangValueType InvokeErrorStaticApi(string owner, Instance call)
    {
        var values = call.Ids.Select(argument => (object?)argument.Accept(this)).ToList();
        var namedValues = call.NamedArgs
            .Select(argument => new KeyValuePair<string, object?>(argument.Name, argument.Value.Accept(this)))
            .ToList();
        var result = LangErrorStaticApi.Invoke(owner, call.Id.IdName, values, namedValues, call.Position);
        return ConvertStaticApiResult(result, call.Position);
    }

    internal LangValueType InvokeErrorStaticApi(string owner, FunctionCallExpression call, LangId method)
    {
        var values = call.Arguments.Select(argument => (object?)argument.Accept(this)).ToList();
        var namedValues = call.NamedArguments
            .Select(argument => new KeyValuePair<string, object?>(argument.Name, argument.Value.Accept(this)))
            .ToList();
        var result = LangErrorStaticApi.Invoke(owner, method.IdName, values, namedValues, call.Position);
        return ConvertStaticApiResult(result, call.Position);
    }

    private static LangValueType ConvertStaticApiResult(object? result, SourcePosition position)
    {
        return result switch
        {
            LangValueType value => value,
            null => new NullLangValue(position),
            Old8Exception exception => new ErrorLangValue(exception),
            Old8Lang.Runtime.IlSupport.ExceptionWrapper wrapper => FromCaptured(LangErrorRuntime.FromException(wrapper.Exception)),
            CapturedLangError captured => new ErrorLangValue(captured.Body, captured.Record),
            _ => FromCaptured(LangErrorRuntime.FromException(new InvalidOperationException(result?.ToString() ?? "null")))
        };
    }

    private static LangValueType FromCaptured(CapturedLangError captured) =>
        new ErrorLangValue(captured.Body, captured.Record);
}
