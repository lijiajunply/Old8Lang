using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Testing;

/// <summary>
/// 测试与断言回调的完成规则：回调产生异步任务时，必须等任务结束才能判定结果。
/// </summary>
/// <remarks>
/// 以返回值而不是函数是否标记 <c>async</c> 为准，<c>() -> asyncCall()</c> 这类普通函数同样适用。
/// </remarks>
internal static class CallbackCompletion
{
    public const string AsyncSuiteMessage =
        "Describe 的套件函数必须是同步函数，且不能返回异步任务；请把异步代码写在 It 或 Test 中";

    /// <summary>解释器与 IL 共用：值是否为可调用的语言函数（同步或异步）。</summary>
    public static bool IsLanguageFunction(LangValueType value) => value is FuncLangValue or AsyncFuncLangValue;

    /// <summary>解释器与 IL 共用：函数自身是否标记为异步。</summary>
    public static bool IsAsyncFunction(LangValueType value) =>
        value is AsyncFuncLangValue or IlCallableFuncLangValue { Callable.IsAsync: true };

    /// <summary>解释器与 IL 共用：调用语言函数，返回原始结果（可能是任务）。</summary>
    public static object Invoke(LangValueType function, params IReadOnlyList<LangValueType> arguments) =>
        function is AsyncFuncLangValue asyncFunction
            ? asyncFunction.RunAsync(new VariateManager(), [.. arguments])
            : ((FuncLangValue)function).Run(new VariateManager(), [.. arguments]);

    /// <summary>调用语言函数，返回任务时等待其结束。</summary>
    public static void InvokeAndWait(LangValueType function, params IReadOnlyList<LangValueType> arguments) =>
        Wait(Invoke(function, arguments));

    /// <summary>结果为任务时异步等待其结束，返回任务的结果或抛出原始语言错误；其他值直接返回。</summary>
    public static async Task<object?> CompleteAsync(object? result)
    {
        if (AsTask(result) is not { } task)
        {
            return result;
        }

        await ((Task)task.Task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // 任务已经结束，这里不会阻塞；复用同步等待的错误还原规则。
        return task.Await();
    }

    /// <summary>用同步方式调用异步回调时的错误</summary>
    public static InvalidOperationException AsyncNotAwaited() => new("异步回调必须等待其完成，不能同步调用");

    /// <summary>结果为任务时等待其结束，并抛出任务内的原始语言错误；其他值直接返回。</summary>
    public static void Wait(object? result) => AsTask(result)?.Await();

    /// <summary>
    /// 注册套件。套件函数返回任务时，用例注册会发生在套件结束之后，因此撤销本次注册并报参数错误。
    /// </summary>
    public static void DescribeSuite(string suiteName, Func<object?> suiteSetup, SourcePosition position)
    {
        var firstIndex = TestRunner._testSuites.Count;
        object? result = null;
        TestRunner.Describe(suiteName, () => result = suiteSetup());
        if (AsTask(result) is null)
        {
            return;
        }

        // 套件函数可能自己调用过 Clear，注册表会比进入时更短。
        var start = Math.Min(firstIndex, TestRunner._testSuites.Count);
        TestRunner._testSuites.RemoveRange(start, TestRunner._testSuites.Count - start);
        throw new ArgumentError(position, AsyncSuiteMessage);
    }

    private static TaskLangValue? AsTask(object? result) => result switch
    {
        TaskLangValue task => task,
        Task task => IlValueBridge.ToTaskLangValue(task),
        NativeAnyLangValue native when native.GetNativeObject() is Task task => IlValueBridge.ToTaskLangValue(task),
        _ => null
    };
}
