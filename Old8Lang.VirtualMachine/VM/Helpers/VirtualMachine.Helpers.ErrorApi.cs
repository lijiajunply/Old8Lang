using System.Runtime.CompilerServices;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private object? InvokeErrorNativeHelper(string funcName, object?[] args)
    {
        switch (funcName)
        {
            case "__error_construct":
            {
                var typeName = (string)args[0]!;
                int positionalCount = Convert.ToInt32(args[1]);
                int namedCount = Convert.ToInt32(args[2]);
                var names = new string?[namedCount];
                for (int i = 0; i < namedCount; i++)
                    names[i] = args[3 + i] as string;
                var tail = 3 + namedCount;
                int line = Convert.ToInt32(args[tail]);
                int column = Convert.ToInt32(args[tail + 1]);
                var fileName = args[tail + 2] as string;
                var valuesStart = tail + 3;
                var positional = new object?[positionalCount];
                Array.Copy(args, valuesStart, positional, 0, positionalCount);
                var namedValues = new object?[namedCount];
                Array.Copy(args, valuesStart + positionalCount, namedValues, 0, namedCount);
                return UnwrapToVmValue(LangErrorBridge.ConstructFromArgs(
                    typeName, positional, names, namedValues, line, column, fileName));
            }
            case "__error_static":
            {
                var owner = (string)args[0]!;
                var method = (string)args[1]!;
                int positionalCount = Convert.ToInt32(args[2]);
                int namedCount = Convert.ToInt32(args[3]);
                var names = new string?[namedCount];
                for (int i = 0; i < namedCount; i++)
                    names[i] = args[4 + i] as string;
                var tail = 4 + namedCount;
                int line = Convert.ToInt32(args[tail]);
                int column = Convert.ToInt32(args[tail + 1]);
                var fileName = args[tail + 2] as string;
                var valuesStart = tail + 3;
                var positional = new object?[positionalCount];
                Array.Copy(args, valuesStart, positional, 0, positionalCount);
                var namedValues = new object?[namedCount];
                Array.Copy(args, valuesStart + positionalCount, namedValues, 0, namedCount);
                return UnwrapToVmValue(LangErrorBridge.InvokeStaticFromArgs(
                    owner, method, positional, names, namedValues, line, column, fileName));
            }
            case "__error_business_default_init":
            {
                var receiver = args[0];
                int positionalCount = Convert.ToInt32(args[1]);
                int namedCount = Convert.ToInt32(args[2]);
                var names = new string?[namedCount];
                for (int i = 0; i < namedCount; i++)
                    names[i] = args[3 + i] as string;
                var tail = 3 + namedCount;
                int line = Convert.ToInt32(args[tail]);
                int column = Convert.ToInt32(args[tail + 1]);
                var fileName = args[tail + 2] as string;
                var valuesStart = tail + 3;
                var positional = new object?[positionalCount];
                Array.Copy(args, valuesStart, positional, 0, positionalCount);
                var namedValues = new object?[namedCount];
                Array.Copy(args, valuesStart + positionalCount, namedValues, 0, namedCount);
                BusinessErrorRuntime.InitializeDefaultBusiness(
                    receiver, positional, names, namedValues, line, column, fileName);
                return null;
            }
            case "__error_business_ensure":
                BusinessErrorRuntime.EnsureInitializedAt(args[0],
                    Convert.ToInt32(args[1]), Convert.ToInt32(args[2]), args[3] as string);
                return null;
            case "__error_prepare_throw":
                return LangErrorBridge.PrepareVmThrow(args[0],
                    Convert.ToInt32(args[1]), Convert.ToInt32(args[2]), args[3] as string);
            case "__error_note_throw_position":
                return LangErrorBridge.NoteVmThrowPosition(args[0],
                    Convert.ToInt32(args[1]), Convert.ToInt32(args[2]), args[3] as string);
            case "__error_prepare_throw_from":
                return LangErrorBridge.PrepareVmThrowWithCause(args[0], args[1],
                    Convert.ToInt32(args[2]) != 0, Convert.ToInt32(args[3]),
                    Convert.ToInt32(args[4]), args[5] as string);
            case "__error_bare_throw":
                return LangErrorBridge.PrepareVmBareThrow();
            case "__error_await_catch":
                return args[0] is Exception failure && _awaitCatchProjections.TryGetValue(failure, out var projection)
                    ? projection : args[0];
            case "__error_capture":
                return LangErrorBridge.CaptureVmException(args[0],
                    Convert.ToInt32(args[1]), Convert.ToInt32(args[2]), args[3] as string);
            case "__error_depth":
                return LangErrorBridge.GetHandlerDepth();
            case "__error_trim":
                LangErrorBridge.TrimHandlers(Convert.ToInt32(args[0]));
                return null;
            case "__error_push":
                LangErrorBridge.PushHandler(args[0], (CapturedLangError)args[1]!, Convert.ToInt32(args[2]));
                return null;
            case "__error_pop":
                LangErrorBridge.PopHandler();
                return null;
            case "__error_rethrow":
                return LangErrorBridge.PrepareVmRethrow(args[0], args[1] as CapturedLangError);
            case "__error_filter_accept":
                return CatchFilterRuntime.IsAccepted(args[0]);
            default:
                return null;
        }
    }

    private static readonly ConditionalWeakTable<LangErrorBody, Dictionary<object, object?>> ErrorDataViews = new();

    private static object? ReadVmErrorProperty(object receiver, string fieldName, SourcePosition position)
    {
        var capture = LangErrorBridge.GetErrorCapture(receiver);
        if (capture is not null && fieldName == "Data")
            return ErrorDataViews.GetValue(capture.Body, static _ => new Dictionary<object, object?>());
        return UnwrapToVmValue(LangErrorBridge.ReadMember(receiver, fieldName, position));
    }
}
