using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Spawn 函数 - 创建新线程执行函数
/// </summary>
public sealed class SpawnFunction : BaseGlobalFunction
{
    /// <summary>三种模式共用的「期望 spawn 目标」类型描述，保证 TYPE_ERROR 文案一致。</summary>
    private const string ExpectedTargetType = "FuncValue or AsyncFuncValue";

    public override string[] Names => ["Spawn", "spawn"];
    public override string[] ParameterNames => ["func"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => -1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager,
        SourcePosition position)
    {
        // 确保参数数量至少为1
        if (parameters.Count == 0)
        {
            throw new ArgumentError(position, "spawn 函数需要至少一个参数");
        }

        // 获取第一个参数，应该是一个函数
        var funcExpr = parameters[0];

        // 检查是否是成员方法访问（obj.method）
        AnyLangValue? instanceContext = null;
        if (funcExpr is Operation { Opera: LangTokenType.Dot } dotOp)
        {
            // 获取实例（左操作数）
            var instanceValue = dotOp.Left?.Accept(RuntimeVisitors.CreateInterpreter(manager));
            if (instanceValue is AnyLangValue anyInstance)
            {
                instanceContext = anyInstance;
            }
        }

        var funcValue = funcExpr.Accept(RuntimeVisitors.CreateInterpreter(manager));

        // 检查函数类型
        FuncLangValue? spawnFunc = null;
        AsyncFuncLangValue? asyncSpawnFunc = null;

        if (funcValue is FuncLangValue func)
        {
            spawnFunc = func;
        }
        else if (funcValue is AsyncFuncLangValue asyncFunc)
        {
            asyncSpawnFunc = asyncFunc;
        }
        else
        {
            throw new TypeError(parameters[0], ExpectedTargetType, funcValue.TypeToString());
        }

        // 创建线程参数列表（跳过第一个函数参数）
        var threadArgs = parameters.Skip(1).ToList();

        // 创建新的变量管理器，复制当前管理器的状态
        var threadManager = manager.Clone();

        // 如果有实例上下文，需要在线程管理器中设置this
        if (instanceContext is not null)
        {
            threadManager.Set(new LangId("this"), instanceContext);
        }

        // 使用临时变量来存储线程对象，避免闭包引用问题
        ThreadLangValue? tempThread = null;

        // 创建取消令牌源
        var cts = new CancellationTokenSource();

        // 统一创建 ThreadLangValue，内部根据函数类型调用不同的执行方法
        // 无参数情况
        tempThread = threadArgs.Count == 0
            ? new ThreadLangValue(ThreadCallback, parameters[0].Position, cts.Token)
            : new ThreadLangValue(_ => ThreadCallback(), null, parameters[0].Position, cts.Token); // 带参数情况

        // 赋值给最终的线程变量
        var thread = tempThread;

        // 设置外部管理器
        thread.ExternalManager = manager;

        var result = thread;
        return result;

        void ThreadCallback()
        {
            try
            {
                LangValueType funcResult;

                if (asyncSpawnFunc is not null)
                {
                    // 异步函数：调用 RunAsync 并等待完成
                    var taskValue = asyncSpawnFunc.RunAsync(threadManager, threadArgs, cts.Token);
                    // 等待任务完成并获取结果
                    funcResult = taskValue.Await();
                }
                else if (spawnFunc is not null)
                {
                    // 普通函数：直接调用
                    funcResult = spawnFunc.Run(threadManager, threadArgs, instanceContext);
                }
                else
                {
                    throw new InvalidOperationException("未知的函数类型");
                }

                // 设置线程结果
                // 直接保存 funcResult 对象，不进行转换
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                tempThread?.SetResult(funcResult);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 设置线程异常
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                tempThread?.SetException(ex);
            }
        }
    }

    /// <summary>
    /// IL / 虚拟机共用的 spawn 目标校验：非法实参与解释器抛同一语言错误（TYPE_ERROR），
    /// 不再静默创建线程（虚拟机）或落到 CLR 层抛不可捕获的异常。
    /// </summary>
    /// <remarks>
    /// 虚拟机把函数值以 <see cref="Bytecode.Metadata.FunctionMetadata"/> 或
    /// <see cref="Bytecode.Closures.ClosureValue"/> 形式入栈，IL 以函数值（或委托）传入，
    /// 因此这些表示都视为合法目标；其余（如 <c>42</c>）统一报类型错误。
    /// </remarks>
    public static void ValidateRuntimeTarget(object? funcObj)
    {
        var isFunctionTarget = funcObj switch
        {
            FuncLangValue => true,
            AsyncFuncLangValue => true,
            Bytecode.Metadata.FunctionMetadata => true,
            Bytecode.Closures.ClosureValue => true,
            Delegate => true,
            Old8Lang.Runtime.IlSupport.IlCallable => true,
            _ => false
        };

        if (isFunctionTarget)
        {
            return;
        }

        throw new TypeError(new SourcePosition(0, 0), ExpectedTargetType,
            Runtime.VMReflectionHelper.DescribeValueType(funcObj));
    }

    /// <summary>
    /// 把「绑定方法」入口 <c>obj.method</c> 合成为等价的匿名函数
    /// <c>(args...) -> { return obj.method(args...) }</c>，供 IL / VM 后端在编译 spawn 参数时使用。
    /// 非成员方法入口（普通函数引用、lambda）返回 <c>null</c>，保持原路径不变。
    /// </summary>
    /// <param name="target">spawn 的第一个实参表达式。</param>
    /// <param name="explicitArguments">spawn 除第一个实参外的其余实参。</param>
    /// <param name="position">合成节点的源码位置。</param>
    /// <param name="parameterTypeAnnotations">
    /// 可选：合成 lambda 形参的类型注解（与 <paramref name="explicitArguments"/> 一一对应）。
    /// IL 后端按实参静态类型传入，避免 object 形参直接喂给强类型方法形参；
    /// 虚拟机不需要类型标注，传 null 时按 object 处理。
    /// </param>
    public static LambdaExpression? TryCreateBoundMethodLambda(
        LangExpression target,
        IReadOnlyList<LangExpression> explicitArguments,
        SourcePosition position,
        IReadOnlyList<string>? parameterTypeAnnotations = null)
    {
        if (target is not Operation { Opera: LangTokenType.Dot, Left: not null } dot)
        {
            return null;
        }

        // 解析器把无参成员访问存成 LangId（`obj.method`），带括号的调用存成 Instance。
        LangId? methodId;
        List<LangExpression> existingArguments;
        switch (dot.Right)
        {
            case Instance { NamedArgs.Count: 0 } instance:
                methodId = instance.Id;
                existingArguments = instance.Ids;
                break;
            case LangId method:
                methodId = method;
                existingArguments = [];
                break;
            default:
                return null;
        }

        // 显式传给 spawn 的额外参数按顺序成为合成 lambda 的形参，线程启动时喂给方法调用。
        var lambdaParameters = new List<LangId>();
        var callArguments = new List<LangExpression>(existingArguments);
        for (var i = 0; i < explicitArguments.Count; i++)
        {
            var typeAnnotation = parameterTypeAnnotations is not null && i < parameterTypeAnnotations.Count
                ? parameterTypeAnnotations[i]
                : "object";
            var parameter = new LangId($"<>spawn_arg{i}", typeAnnotation, null, false, position);
            lambdaParameters.Add(parameter);
            callArguments.Add(parameter);
        }

        var call = new Operation(
            dot.Left,
            LangTokenType.Dot,
            new Instance(methodId, callArguments, methodId.Position),
            dot.Position);
        var body = new BlockStatement([new ReturnStatement(call, position)]);
        return new LambdaExpression(null, lambdaParameters, body, isAsync: false, position);
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator,
        LocalManager local, SourcePosition position)
    {
        // spawn(f, args...)：把函数编译成委托、额外参数打包成 Old8Lang 值数组，交给运行期 helper 创建线程。
        // 绑定方法 spawn(obj.method, args...) 先合成为等价 lambda（额外实参成为 lambda 形参，
        // 线程启动时作为实参传给方法），与解释器 / 虚拟机的绑定方法语义保持一致。
        var extraParameters = parameters.Skip(1).ToList();
        var parameterTypeAnnotations = extraParameters
            .Select(argument => ClrTypeLowering.FromClrType(
                argument.Accept(new TypeInferenceVisitor(local))).Name)
            .ToList();
        var spawnTarget = TryCreateBoundMethodLambda(
            parameters[0], extraParameters, position, parameterTypeAnnotations) ?? parameters[0];

        // 统一走「加载 → 装箱 → Wrap/WrapFunction」：非函数实参（如字面量 42）也能生成合法 IL，
        // 由运行期 SpawnHelper 抛与解释器一致的 TYPE_ERROR，而不是在这里生成无效 IL。
        InstanceMethods.Core.IlValueBridge.EmitLoadWrapped(spawnTarget, ilGenerator, local);

        var extraArgumentCount = parameters.Count - 1;
        ilGenerator.Emit(OpCodes.Ldc_I4, extraArgumentCount);
        ilGenerator.Emit(OpCodes.Newarr, typeof(LangValueType));

        for (var i = 1; i < parameters.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, i - 1);
            parameters[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = parameters[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (argumentType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }
            ilGenerator.Emit(OpCodes.Call,
                typeof(InstanceMethods.Core.IlValueBridge).GetMethod(
                    nameof(InstanceMethods.Core.IlValueBridge.Wrap))!);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var helperMethod = typeof(SpawnFunction).GetMethod(nameof(SpawnHelper),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    /// <summary>
    /// IL 模式下的 spawn 实现：把函数值包装成一个真实线程（与解释器一致，不自动启动）。
    /// </summary>
    public static ThreadLangValue SpawnHelper(LangValueType func, LangValueType[] arguments)
    {
        ValidateRuntimeTarget(func);
        if (func is not FuncLangValue spawnFunc)
        {
            // 异步函数值在 IL 侧目前没有可包装的委托表示，与解释器统一报类型错误而不是 CLR 异常。
            throw new TypeError(new SourcePosition(0, 0), ExpectedTargetType, func.TypeToString());
        }

        var globalContext = RuntimeGlobals.CaptureContext();
        var writerContext = RuntimeGlobalWriter.CaptureContext();
        ThreadLangValue? thread = null;
        thread = new ThreadLangValue(() =>
        {
            var previousContext = RuntimeGlobals.InstallContext(globalContext);
            var previousWriterContext = RuntimeGlobalWriter.InstallContext(writerContext);
            try
            {
                LangValueType result;
                try
                {
                    result = spawnFunc.Run(new VariateManager(), [.. arguments]);
                }
                catch (Old8Lang.Error.ZeroDivisionError)
                {
                    // 与 Legacy IL 一致：线程函数中的除零以宿主 DivideByZeroException 逃出线程，
                    // Join 端包装为 INVALID_OPERATION_ERROR。
                    throw new DivideByZeroException();
                }
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                thread?.SetResult(result);
                try
                {
                    RuntimeGlobals.WriteBackAll();
                }
                catch (InvalidOperationException)
                {
                    // 若兄弟线程正并发修改共享可变集合，回写将在后续线程退出或主线程结束时完成，不应覆盖当前线程的成功结果。
                }
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // ReSharper disable once AccessToModifiedClosure // 闭包按调用时状态读取/写入共享捕获变量（测试/线程结果回填语义）
                thread?.SetException(ex);
            }
            finally
            {
                RuntimeGlobalWriter.InstallContext(previousWriterContext);
                RuntimeGlobals.InstallContext(previousContext);
            }
        });

        return thread;
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(ThreadLangValue);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        // VM 模式下支持 Spawn
        // args[0] 是函数对象（ClosureValue 或 FunctionMetadata），args[1..] 是函数参数

        if (arguments.Length == 0)
        {
            throw new ArgumentException("spawn 函数需要至少一个参数（函数引用）");
        }

        var funcObj = arguments[0];
        var funcArgs = arguments.Skip(1).ToArray();

        // 先按解释器口径校验目标类型，非法实参抛可捕获的 TYPE_ERROR，不再静默创建线程。
        ValidateRuntimeTarget(funcObj);

        // 获取虚拟机实例（通过 VMContext）
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null)
        {
            throw new InvalidOperationException("无法获取当前虚拟机实例");
        }

        // 启动工作线程前开启全局槽位并发无撕裂保护
        vm.EnableConcurrentGlobals();

        // 创建托管线程包装器（不向 ResourceManager 全局静态字典登记，随 VMThreadLangValue 由 GC 自动回收）
        var threadId = Old8Lang.Concurrency.ResourceManager.AllocateThreadId();
        var wrapper = new Old8Lang.Concurrency.VMThreadWrapper(() =>
            vm.ExecuteFunctionObjectInWorker(funcObj, funcArgs));

        // 返回 VMThreadLangValue（附带重试负载供 Retry 使用）
        return new VMThreadLangValue(threadId, wrapper, (funcObj, funcArgs));
    }
}
