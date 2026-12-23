using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error.Enhanced;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Tests.Runtime.Concurrency;

public class StructuredConcurrencyRuntimeTests
{
    [Fact]
    public void CompleteScope_MultipleFailures_BodyFirstThenRegistrationOrder()
    {
        var firstSource = new TaskCompletionSource<LangValueType>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSource = new TaskCompletionSource<LangValueType>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handle = StructuredConcurrencyRuntime.BeginScope();
        StructuredConcurrencyRuntime.RegisterTask(new TaskLangValue(firstSource.Task));
        StructuredConcurrencyRuntime.RegisterTask(new TaskLangValue(secondSource.Task));
        firstSource.SetException(new InvalidOperationError(new SourcePosition(), "first"));
        secondSource.SetException(new InvalidOperationError(new SourcePosition(), "second"));

        var body = new InvalidOperationError(new SourcePosition(), "body");
        var error = Assert.Throws<LangErrorException>(() =>
            StructuredConcurrencyRuntime.CompleteScopeFailure(handle, body, new SourcePosition()));

        Assert.Equal("AggregateError", error.TypeName);
        Assert.Equal(["body", "first", "second"], [.. error.Body.Errors.Select(item => item.Message)]);
    }

    [Fact]
    public void CompleteScope_DuplicateBodyAndChildFailure_KeepsSingleError()
    {
        var source = new TaskCompletionSource<LangValueType>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handle = StructuredConcurrencyRuntime.BeginScope();
        StructuredConcurrencyRuntime.RegisterTask(new TaskLangValue(source.Task));
        var body = new InvalidOperationError(new SourcePosition(), "same");
        source.SetException(body);
        var error = Assert.Throws<InvalidOperationError>(() =>
            StructuredConcurrencyRuntime.CompleteScopeFailure(handle, body, new SourcePosition()));

        Assert.Same(body, error);
    }

    [Fact]
    public void CompleteScope_IndependentFailuresWithSameMessage_PreservesBoth()
    {
        using var handle = StructuredConcurrencyRuntime.BeginScope();
        var child = new InvalidOperationError(new SourcePosition(), "same");
        StructuredConcurrencyRuntime.RegisterTask(Task.FromException<LangValueType>(child));

        var body = new InvalidOperationError(new SourcePosition(), "same");
        var error = Assert.Throws<LangErrorException>(() =>
            StructuredConcurrencyRuntime.CompleteScopeFailure(handle, body, new SourcePosition()));

        Assert.Equal("AggregateError", error.TypeName);
        Assert.Equal(["same", "same"], [.. error.Body.Errors.Select(item => item.Message)]);
    }
}
