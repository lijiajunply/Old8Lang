using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

public static partial class IlBuiltInBridge
{
    private static bool TryInvokeAsyncSequence(object? receiver, string methodName,
        object?[] arguments, KeyValuePair<string, object?>[]? namedArguments)
    {
        if (!AsyncSequenceInstanceRuntime.IsAsyncMethodName(methodName))
        {
            return false;
        }

        var canStart = methodName == "AsAsync" &&
                       AsyncSequenceInstanceRuntime.CanHandleAsAsync(receiver);
        var isAsync = AsyncSequenceInstanceRuntime.IsAsyncReceiver(receiver);
        return canStart || isAsync;
    }
}
