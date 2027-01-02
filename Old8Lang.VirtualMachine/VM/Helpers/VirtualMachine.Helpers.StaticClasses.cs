using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Testing;

// ReSharper disable once CheckNamespace

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 静态类 API（Task / Thread / Assert）
/// </summary>
/// <remarks>
/// 解释器把 <c>Task</c> / <c>Thread</c> / <c>Assert</c> 注册为运行期全局对象，由各类的
/// <c>Dot(Instance, manager)</c> 完成静态方法分发；字节码虚拟机没有这套对象，改为在编译期把
/// <c>类名.方法(参数)</c> 改写成带限定名的 <c>CallNative</c>（见 <c>BytecodeVisitor</c> 的 Dot 分支），
/// 由本文件在运行期分发。可达的方法集合由 <see cref="VmStaticClassRegistry"/> 描述。
/// </remarks>
public partial class VirtualMachine
{
    /// <summary>
    /// 尝试把限定名（如 <c>Task.Delay</c>）按静态类方法分发。
    /// </summary>
    /// <param name="position">调用指令的源码位置；指令没有位置信息时为未知位置</param>
    /// <returns>该名字属于静态类方法时返回 true（结果写入 <paramref name="result"/>）</returns>
    private bool TryInvokeStaticClassMethod(string qualifiedName, object?[] args, SourcePosition position,
        out object? result)
    {
        result = null;

        int separator = qualifiedName.IndexOf('.');
        if (separator <= 0)
        {
            return false;
        }

        string className = qualifiedName[..separator];
        if (!VmStaticClassRegistry.IsStaticClass(className))
        {
            return false;
        }

        string canonicalMethod = qualifiedName[(separator + 1)..];

        if (TimeValueRuntime.IsStaticClass(className))
        {
            var timeArguments = ToStaticClassArguments(args, position);
            result = TimeValueRuntime.InvokeStaticMember(className, canonicalMethod, timeArguments, position);
            return true;
        }

        switch (qualifiedName)
        {
            case "Task.Run":
            case "Task.StartNew":
                result = InvokeTaskRun(args, position, qualifiedName);
                return true;

            case "Task.Retry":
                result = InvokeTaskRetry(args, position);
                return true;

            case "Task.Factory":
                // 属性访问：Task.Factory（返回 TaskFactory 对象，可用于 .StartNew）
                result = new TaskFactoryClassLangValue();
                return true;

            case "Task.Factory.StartNew":
                result = InvokeTaskFactoryStartNew(args, position);
                return true;

            case "TaskScheduler.Default":
                // 属性访问：TaskScheduler.Default
                result = new TaskSchedulerLangValue(TaskScheduler.Default);
                return true;

            case "TestRunner.Describe":
            case "TestRunner.It":
            case "TestRunner.Test":
            case "TestRunner.RunTest":
                // 这几个方法要执行 VM 的函数值，不能复用解释器实现
                result = InvokeTestRunnerCallback(qualifiedName, args, position);
                return true;

            case "TestRunner.Each":
                result = InvokeTestRunnerEach(args, position);
                return true;

            case "Assert.AssertThrows":
            case "Assert.AssertNotThrows":
                result = InvokeAssertThrows(qualifiedName, args, position);
                return true;

            case "Assert.AssertEqual":
            case "Assert.AssertNotEqual":
            case "Assert.AssertContainsItem":
            case "Assert.AssertNotContainsItem":
                result = InvokeAssertEquality(qualifiedName, args, position);
                return true;

            case "Assert.AssertInstanceOf":
            case "Assert.AssertNotInstanceOf":
                result = InvokeAssertInstanceOf(qualifiedName, args, position);
                return true;
        }

        result = InvokeReusableStaticClassMethod(className, canonicalMethod, args, position);
        return true;
    }


    /// <summary>
    /// 虚拟机专属的静态类「构造函数」形式。
    /// </summary>
    /// <remarks>
    /// 解释器把 <c>CancellationTokenSource</c> / <c>TaskCompletionSource</c> 注册成可调用的全局对象
    /// （不是普通函数），字节码模式没有这套对象；它们的实例方法又依赖 <c>VariateManager</c>，
    /// 因此这里单独分发：构造出对应的 LangValue，实例方法走
    /// <c>InstanceMethods/Implementations/Task/CompletionSourceVmMethods.cs</c> 的 VM 实现。
    /// </remarks>
    private bool TryInvokeVmConstructor(string funcName, object?[] args, SourcePosition position,
        [NotNullWhen(true)] out object? result)
    {
        result = null;

        switch (funcName)
        {
            case "CancellationTokenSource":
                if (args.Length == 0)
                {
                    result = new CancellationTokenSourceLangValue(position);
                    return true;
                }

                if (args.Length == 1 && args[0] is int delayMs)
                {
                    try
                    {
                        result = new CancellationTokenSourceLangValue(position, delayMs);
                        return true;
                    }
                    catch (ArgumentException exception)
                    {
                        throw Runtime.HostExceptionBridge.Translate(exception, position);
                    }
                }

                throw new ArgumentError(position,
                    $"CancellationTokenSource 构造函数期望 0 个或 1 个整数参数（超时毫秒），但提供了 {args.Length} 个");

            case "TaskCompletionSource":
                if (args.Length != 0)
                {
                    throw new ArgumentError(position,
                        $"TaskCompletionSource 构造函数期望 0 个参数，但提供了 {args.Length} 个");
                }

                result = new TaskCompletionSourceLangValue(position);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// 调用静态类在 <c>VmReusableMethods</c> 里登记的、可以直接复用的实现。
    /// </summary>
    private object InvokeReusableStaticClassMethod(string className, string canonicalMethod, object?[] args,
        SourcePosition position)
    {
        var method = FindReusableStaticClassMethod(className, canonicalMethod)
                     ?? throw new InvalidOperationError(position,
                         $"虚拟机模式下暂不支持 {className}.{canonicalMethod}");

        var langArguments = ToStaticClassArguments(args, position);

        try
        {
            return UnwrapToVmValue(method(langArguments, position))!;
        }
        catch (Exception ex) when (className == "Assert" && ex is not Old8Exception and not VmException)
        {
            // Assert 类的断言失败用普通 Exception 表示（见 AssertClassLangValue 各方法）。
            // 统一成 AssertionError：它是 Old8Exception，语言层的 try/catch 与错误报告都更清晰，
            // 也便于 Assert.Throws 区分“被断言的异常”和“断言自身失败”。
            throw new AssertionError(position, StripAssertionPrefix(ex.Message));
        }
    }

    private static Func<List<LangValueType>, SourcePosition, LangValueType>? FindReusableStaticClassMethod(
        string className, string canonicalMethod) => className switch
    {
        "Task" => TaskClassLangValue.VmReusableMethods.GetValueOrDefault(canonicalMethod),
        "Thread" => ThreadClassLangValue.VmReusableMethods.GetValueOrDefault(canonicalMethod),
        "Assert" => AssertClassLangValue.VmReusableMethods.GetValueOrDefault(canonicalMethod),
        "TestRunner" => TestRunnerClassLangValue.VmReusableMethods.GetValueOrDefault(canonicalMethod),
        "Mock" => MockLibClassLangValue.VmReusableMethods.GetValueOrDefault(canonicalMethod),
        "Bytes" => BytesLangValue.VmReusableMethods.GetValueOrDefault(canonicalMethod),
        _ => null,
    };

    /// <summary>
    /// 把求值栈上的值转换成静态类实现要求的 <see cref="LangValueType"/> 视图。
    /// </summary>
    /// <param name="position">静态类调用的源码位置；异步结果等没有调用位置的转换保持未知位置</param>
    private LangValueType ToStaticClassArgument(object? value, SourcePosition position = default)
    {
        // 逐层复制集合：循环引用会一直递归，必须在耗尽栈之前变成可捕获的错误，否则整个进程会退出。
        if (value is IDictionary or IList && !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw new InvalidOperationError(position, "集合嵌套过深或包含循环引用，无法转换");
        }

        switch (value)
        {
            case null:
                return new NullLangValue();
            case LangValueType langValue:
                return langValue;
            case List<object?> list:
                return new ListLangValue(ToStaticClassArguments(list, position));
            case object[] array:
                return new ArrayLangValue(ToStaticClassArguments(array, position));
            case Dictionary<object, object?> dict:
            {
                var dictionary = new DictionaryLangValue();
                foreach (var (key, item) in dict)
                {
                    dictionary.Value.Add((ToStaticClassArgument(key, position), ToStaticClassArgument(item, position)));
                }

                return dictionary;
            }
        }

        try
        {
            return ConvertToLangValueType(value);
        }
        catch (CastError)
        {
            // 虚拟机自有对象（BytecodeObjectInstance、ClosureValue、FunctionMetadata ...）没有等价的
            // LangValueType 表示，包成 NativeAnyLangValue，语义上对应解释器里的“原生对象”。
            return new NativeAnyLangValue(value);
        }
    }

    private List<LangValueType> ToStaticClassArguments(IReadOnlyCollection<object?> values, SourcePosition position)
    {
        var converted = new List<LangValueType>(values.Count);
        foreach (var value in values)
        {
            converted.Add(ToStaticClassArgument(value, position));
        }

        return converted;
    }

    /// <summary>
    /// 去掉消息里已有的“断言失败: ”前缀，避免 <see cref="AssertionError"/> 再加一次导致重复。
    /// </summary>
    private static string StripAssertionPrefix(string message)
    {
        const string prefix = "断言失败: ";
        return message.StartsWith(prefix, StringComparison.Ordinal) ? message[prefix.Length..] : message;
    }

    /// <summary>
    /// 取断言消息参数；没有提供时退回到默认文案。
    /// </summary>
    private string StaticClassMessage(object?[] args, int index, string defaultMessage, SourcePosition position)
    {
        if (args.Length <= index)
        {
            return StripAssertionPrefix(defaultMessage);
        }

        var message = ToStaticClassArgument(args[index], position);
        return message is StringLangValue text
            ? text.Value
            : message.ToDisplayString();
    }



    /// <summary>
    /// <c>Task.Run</c> / <c>Task.StartNew</c>：在线程池上执行一个虚拟机函数值。
    /// </summary>
    private object InvokeTaskRun(object?[] args, SourcePosition position, string qualifiedName)
    {
        if (args.Length != 1)
        {
            throw new ArgumentError(position, $"{qualifiedName} 期望 1 个参数(函数)，但提供了 {args.Length} 个");
        }

        var callable = args[0];
        if (callable is not (ClosureValue or FunctionMetadata))
        {
            throw new TypeError(position, "function", GetValueTypeName(callable));
        }

        // 启动任务前开启全局槽位并发模式，确保工作线程与主线程间无撕裂
        _globalsState.IsConcurrent = true;
        // worker 虚拟机的创建与执行都必须发生在 Task.Run 的委托内部：求值栈、调用栈与帧池都按线程存放，
        // 在调用方线程上执行 worker 会让栈语义错位（与 OpCode.CallAsync 的既有写法保持一致）。
        var task = Task.Run(() =>
        {
            using var taskScope = Error.Enhanced.LangErrorRuntime.BeginTaskScope();
            var workerVm = CreateWorkerVirtualMachine();
            try
            {
                return workerVm.ConvertResultToLangValue(workerVm.CallCallableAndGetResult(callable, []));
            }
            catch (VmException thrown) when (IsLanguageErrorValue(thrown.Value))
            {
                // 语言错误与 async 函数一样按原类型跨任务；字符串等原始值的结果尚未裁定，保持现状。
                throw workerVm.NormalizeAsyncTaskException(thrown);
            }
        });

        return new TaskLangValue(task, CancellationToken.None, position);
    }

    /// <summary>
    /// <c>Task.Retry(factory, attempts, delay, shouldRetry, token)</c>：虚拟机函数值重试。
    /// </summary>
    private object InvokeTaskRetry(object?[] args, SourcePosition position)
    {
        if (args.Length is < 2 or > 5)
            throw new ArgumentError(position,
                $"Task.Retry 期望 2-5 个参数(factory, attempts, delay, shouldRetry, token)，但提供了 {args.Length} 个");

        var factory = args[0];
        if (factory is not (ClosureValue or FunctionMetadata))
            throw new TypeError(position, "function", GetValueTypeName(factory));

        var attemptsValue = ToStaticClassArgument(args[1], position);
        if (attemptsValue is not IntLangValue attempts)
            throw new TypeError(position, "int", attemptsValue.TypeToString());
        if (attempts.Value < 1)
            throw new ArgumentError(position, "Task.Retry 的 attempts 必须至少为 1");

        var delayMs = args.Length > 2
            ? TaskAdvancedRuntime.RequireDelayMilliseconds(ToStaticClassArgument(args[2], position), position)
            : 0;

        if (args.Length <= 3)
            throw new ArgumentError(position, "Task.Retry 的 shouldRetry 谓词必填");
        var predicate = args[3];
        if (predicate is null or NullLangValue || ToStaticClassArgument(predicate, position) is NullLangValue)
            throw new ArgumentError(position, "Task.Retry 的 shouldRetry 谓词必填");
        if (predicate is not (ClosureValue or FunctionMetadata))
            throw new TypeError(position, "function", GetValueTypeName(predicate));

        var token = args.Length > 4
            ? TaskAdvancedRuntime.ResolveToken(ToStaticClassArgument(args[4], position), position)
            : CancellationToken.None;

        return TaskAdvancedRuntime.ExecuteRetry(
            attempts.Value,
            delayMs,
            token,
            position,
            ct => Task.Run(async () =>
            {
                using var taskScope = Error.Enhanced.LangErrorRuntime.BeginTaskScope();
                ct.ThrowIfCancellationRequested();
                var workerVm = CreateWorkerVirtualMachine();
                var raw = workerVm.CallCallableAndGetResult(factory, []);
                var value = workerVm.ConvertResultToLangValue(raw);
                if (value is not TaskLangValue taskValue)
                    throw new TypeError(position, "Task", value.TypeToString());
                return await taskValue.AwaitAsync(ct);
            }, CancellationToken.None),
            (error, ct) => Task.Run(() =>
            {
                using var taskScope = Error.Enhanced.LangErrorRuntime.BeginTaskScope();
                ct.ThrowIfCancellationRequested();
                var workerVm = CreateWorkerVirtualMachine();
                var raw = workerVm.CallCallableAndGetResult(predicate, [error]);
                var value = workerVm.ConvertResultToLangValue(raw);
                if (value is BoolLangValue boolean)
                    return boolean.Value;
                throw new TypeError(position, "bool", value.TypeToString());
            }, CancellationToken.None));
    }

        /// <summary>
    /// <c>Task.Factory.StartNew</c>：与 <c>Task.Run</c> 相同，额外接受一个可选的
    /// <see cref="TaskSchedulerLangValue"/>。（当前实现忽略调度器，语义与解释器一致。）
    /// </summary>
    private object InvokeTaskFactoryStartNew(object?[] args, SourcePosition position)
    {
        if (args.Length is < 1 or > 2)
        {
            throw new ArgumentError(position,
                $"Task.Factory.StartNew 期望 1-2 个参数(func, scheduler)，但提供了 {args.Length} 个");
        }

        if (args.Length == 2 && args[1] is not TaskSchedulerLangValue)
        {
            // 类型名用语言口径（Int / String …），与解释器 / IL 的报错文本一致。
            throw new TypeError(position, "TaskScheduler", DescribeValueType(args[1]));
        }

        return InvokeTaskRun([args[0]], position, "Task.Factory.StartNew");
    }



    /// <summary>
    /// <c>TestRunner.Describe</c> / <c>It</c> / <c>Test</c> / <c>RunTest</c>：
    /// 执行虚拟机里的函数值（解释器版本要求 <c>FuncLangValue</c> + <c>VariateManager</c>）。
    /// </summary>
    private object InvokeTestRunnerCallback(string qualifiedName, object?[] args, SourcePosition position)
    {
        if (args.Length != 2)
        {
            throw new ArgumentError(position,
                $"{qualifiedName[(qualifiedName.IndexOf('.') + 1)..]} 期望 2 个参数(name, action)，但提供了 {args.Length} 个");
        }

        if (args[0] is not string testName)
        {
            throw new TypeError(position, "string", GetValueTypeName(args[0]));
        }

        var callable = args[1];
        if (callable is not (ClosureValue or FunctionMetadata))
        {
            throw new TypeError(position, "function", GetValueTypeName(callable));
        }

        // 回调在 TestRunner 自己的 try/catch 里执行（失败会记成测试失败而不是中断整个运行）
        void RunTestAction() => CallbackCompletion.Wait(CallCallableSafely(callable, [], position));

        switch (qualifiedName)
        {
            case "TestRunner.Describe":
                if (callable is ClosureValue { Function.IsAsync: true } or FunctionMetadata { IsAsync: true })
                {
                    throw new ArgumentError(position, CallbackCompletion.AsyncSuiteMessage);
                }

                CallbackCompletion.DescribeSuite(testName, () => CallCallableSafely(callable, [], position), position);
                return new VoidLangValue();

            case "TestRunner.It":
                TestRunner.It(testName, RunTestAction);
                return new VoidLangValue();

            case "TestRunner.Test":
                TestRunner.Test(testName, RunTestAction);
                return new VoidLangValue();

            case "TestRunner.RunTest":
                return UnwrapToVmValue(TestRunnerClassLangValue.ConvertTestResult(
                    TestRunner.RunTest(testName, RunTestAction)))!;

            default:
                throw new InvalidOperationError(position, $"未处理的 TestRunner 方法：{qualifiedName}");
        }
    }



    /// <summary>
    /// <c>TestRunner.Each</c>：每组数据注册为一个独立用例。
    /// </summary>
    private object InvokeTestRunnerEach(object?[] args, SourcePosition position)
    {
        if (args.Length != 3)
        {
            throw new ArgumentError(position,
                $"Each 期望 3 个参数(testName, cases, testAction)，但提供了 {args.Length} 个");
        }

        if (args[0] is not string testName)
        {
            throw new TypeError(position, "string", GetValueTypeName(args[0]));
        }

        if (args[2] is not (ClosureValue or FunctionMetadata))
        {
            throw new TypeError(position, "function", GetValueTypeName(args[2]));
        }

        var callable = args[2]!;
        ParameterizedCases.Register(testName, args[1],
            data => data is BytecodeObjectInstance instance ? instance.ClassName : Runtime.VMValueFormatter.FormatValueForDisplay(data),
            values => CallbackCompletion.Wait(CallCallableSafely(callable, values, position)), position);
        return new VoidLangValue();
    }

    /// <summary>
    /// <c>Assert.Throws</c> / <c>Assert.NotThrows</c>：执行函数值并检查是否抛异常。
    /// </summary>
    private object InvokeAssertThrows(string qualifiedName, object?[] args, SourcePosition position)
    {
        bool expectThrow = qualifiedName == "Assert.AssertThrows";
        string displayName = expectThrow ? "AssertThrows" : "AssertNotThrows";

        if (args.Length is < 1 or > 2)
        {
            throw new ArgumentError(position,
                $"{displayName} 期望 1-2 个参数(action, message)，但提供了 {args.Length} 个");
        }

        var callable = args[0];
        if (callable is not (ClosureValue or FunctionMetadata))
        {
            throw new TypeError(position, "function", GetValueTypeName(callable));
        }

        Exception? thrown = null;
        try
        {
            CallbackCompletion.Wait(CallCallableSafely(callable, [], position));
        }
        catch (Exception ex)
        {
            // 断言自身失败（AssertionError）不是“被断言的异常”，必须原样抛出，
            // 否则 Assert.Throws(() -> Assert.True(false)) 会假通过。
            // 解释器按消息前缀“断言失败:”判断，会误伤；这里改按异常类型判断。
            if (ex is AssertionError)
            {
                throw;
            }

            thrown = ex;
        }

        if (expectThrow && thrown is null)
        {
            throw new AssertionError(position, StaticClassMessage(args, 1, "断言失败: 期望抛出异常但未抛出", position));
        }

        if (!expectThrow && thrown is not null)
        {
            throw new AssertionError(position, StaticClassMessage(args, 1,
                $"断言失败: 期望不抛出异常但抛出了 {thrown.GetType().Name}: {thrown.Message}", position));
        }

        return new VoidLangValue();
    }
}

