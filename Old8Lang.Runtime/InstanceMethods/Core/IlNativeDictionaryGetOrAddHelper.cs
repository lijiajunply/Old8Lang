using System.Collections;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.InstanceMethods.Core;

internal static class IlNativeDictionaryGetOrAddHelper
{
    public static bool TryHandle(IDictionary dict, string methodName,
        int argCount, object?[] arguments, out object? result)
    {
        result = null;
        if (argCount != 2 || !methodName.Equals("GetOrAdd", StringComparison.OrdinalIgnoreCase)) return false;
        var key = IlNativeCollectionBridge.UnwrapNativeArg(arguments[0]);
        if (key is null) throw new ArgumentException("字典键不能为 null");
        lock (dict)
        {
            if (dict.Contains(key))
            {
                result = dict[key];
                return true;
            }
        }

        if (arguments[1] is not (IlCallable or IlCallableFuncLangValue or FuncLangValue or Delegate))
            throw new ArgumentException("GetOrAdd 的 factory 参数必须是零参函数");
        var created = IlDynamicIntrinsics.InvokeCallable(arguments[1], [], [], default);
        lock (dict)
        {
            if (dict.Contains(key))
            {
                result = dict[key];
                return true;
            }

            dict[key] = created!;
        }

        result = created;
        return true;
    }
}
