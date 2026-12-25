using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;

namespace Old8Lang.Modules.Official;

/// <summary>
/// 已绑定的 Web 回调；任务在回调完成后结束，结果为后端原始值，由响应转换统一读取
/// </summary>
internal delegate Task<object?> WebApiCallback(params object?[] arguments);

/// <summary>
/// 把三种执行后端的函数值绑定为可重复调用的 Web 回调
/// </summary>
internal static class WebApiHandlerBinder
{
    /// <summary>路由处理器或 <c>Before</c>：接收请求对象</summary>
    public static WebApiCallback BindRequest(object? callback, string role) =>
        Bind(callback, role, typeof(WebApiRequest));

    /// <summary><c>After</c>：接收请求对象与响应对象</summary>
    public static WebApiCallback BindRequestAndResponse(object? callback, string role) =>
        Bind(callback, role, typeof(WebApiRequest), typeof(WebApiResponse));

    private static WebApiCallback Bind(object? callback, string role, params Type[] parameterTypes)
    {
        // 编译后的原始委托不被回调桥识别，单独处理。
        if (IlValueBridge.TryGetDelegate(callback, out var function))
        {
            return BindDelegate(function, role, parameterTypes);
        }

        // 没有调用上下文时使用空标准库目录的临时作用域，不隐式引入任何全局模块。
        var context = NativeCallContext.Current ?? new InterpreterNativeCallContext(new VariateManager
        {
            StandardLibraries = StandardLibraryCatalog.Empty
        });
        if (!context.TryBindCallback(callback, out var bound) || bound is null)
        {
            throw Invalid(role, $"必须是 Old8Lang 函数，实际类型为 '{callback?.GetType().Name ?? "null"}'");
        }

        if (bound.IsGenericOrGenerator)
        {
            throw Invalid(role, "不支持泛型函数和生成器函数");
        }

        // 多出的参数必须都有默认值。
        if (bound.DeclaredParameterCount < parameterTypes.Length || bound.RequiredParameterCount > parameterTypes.Length)
        {
            throw Invalid(role, $"必须能以 {parameterTypes.Length} 个参数调用（{Describe(parameterTypes)}），" +
                                $"实际声明 {bound.DeclaredParameterCount} 个参数，其中 {bound.RequiredParameterCount} 个没有默认值");
        }

        return bound.InvokeAsync;
    }

    private static WebApiCallback BindDelegate(Delegate function, string role, Type[] parameterTypes)
    {
        var invoke = function.GetType().GetMethod("Invoke")!;
        var actual = invoke.GetParameters();
        if (actual.Length != parameterTypes.Length ||
            actual.Where((parameter, index) => !parameter.ParameterType.IsAssignableFrom(parameterTypes[index])).Any())
        {
            throw Invalid(role, $"必须接受 {parameterTypes.Length} 个参数（{Describe(parameterTypes)}）");
        }

        return arguments => NativeCallbackResult.CompleteAsync(() => IlValueBridge.InvokeDelegate(function, arguments));
    }

    private static string Describe(Type[] types) => string.Join("、", types.Select(type => type.Name));

    private static HostArgumentException Invalid(string role, string reason) => new($"WebApiServer 的{role}{reason}。");
}
