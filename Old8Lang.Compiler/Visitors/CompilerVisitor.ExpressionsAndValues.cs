using System.Collections;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// CompilerVisitor - Expression 和 Value 节点的简化实现
/// </summary>
public partial class CompilerVisitor
{
    // ===== Expression 节点实现 =====

    public object? VisitAsyncStreamExpression(AsyncStreamExpression node)
    {
        // async { ... } 等价于一个无参异步生成器：生成返回 IAsyncEnumerable<object> 的动态方法，
        // 调用点直接调用它得到可迭代的异步流。
        var dynamicMethod = new DynamicMethod(
            $"AsyncStream_{Guid.NewGuid():N}",
            typeof(IAsyncEnumerable<object>),
            Type.EmptyTypes,
            true);

        var methodIl = dynamicMethod.GetILGenerator();
        var funcLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider
        };

        funcLocal.InheritLocalVarAnnotations(local);

        foreach (var (key, value) in local.DelegateVar)
        {
            funcLocal.DelegateVar[key] = value;
        }

        foreach (var (key, value) in local.ClassVar)
        {
            funcLocal.ClassVar[key] = value;
        }

        foreach (var (key, value) in local.GlobalStaticClasses)
        {
            funcLocal.GlobalStaticClasses[key] = value;
        }

        foreach (var (key, value) in local.FuncParameters)
        {
            funcLocal.FuncParameters[key] = value;
        }

        foreach (var (key, value) in local.GenericFunctions)
        {
            funcLocal.GenericFunctions[key] = value;
        }

        var syntheticFunc = new AsyncFuncLangValue(null, null, node.Block);
        syntheticFunc.GenerateAsyncGeneratorMethodBody(methodIl, funcLocal);

        ilGenerator.Emit(OpCodes.Call, dynamicMethod);

        return null;
    }

    public object? VisitAwaitExpression(AwaitExpression node)
    {
        // 加载表达式的值
        node.Expression.Accept(this);

        // 获取表达式的输出类型
        var exprType = node.Expression.Accept(new TypeInferenceVisitor(local));

        // 检查是否在异步状态机中
        if (local.AsyncStateMachineGenerator != null && Old8Lang.Compiler.Compiler.EnableAsyncStateMachineAwait)
        {
            if (exprType != null) node.GenerateAsyncAwait(ilGenerator, local, exprType);
            return null;
        }

        // --- 同步等待逻辑 (不在异步函数中) ---

        // Task.WhenAll 的组合结果：纯取消保持任务取消状态，语言层呈现 OperationCancelledError。
        if (exprType == typeof(Task<object[]>))
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(TaskLangValue).GetMethod(nameof(TaskLangValue.AwaitWhenAllResult))!);
            return null;
        }

        // 确保表达式类型是 Task 或 Task<object>
        if (exprType == typeof(Task))
        {
            // 对于 Task 类型，简化处理：直接调用 GetAwaiter() 和 GetResult()
            // Task.GetAwaiter() 返回 TaskAwaiter（非泛型）
            // 我们需要等待任务完成，然后返回 null

            // 栈上现在是 Task 对象
            // 保存 Task 到局部变量
            var taskLocal = ilGenerator.DeclareLocal(typeof(Task));
            ilGenerator.Emit(OpCodes.Stloc, taskLocal);

            // 加载 Task，调用 GetAwaiter()
            ilGenerator.Emit(OpCodes.Ldloc, taskLocal);
            var taskGetAwaiterMethod = typeof(Task).GetMethod("GetAwaiter")!;
            ilGenerator.Emit(OpCodes.Callvirt, taskGetAwaiterMethod);

            // 获取 TaskAwaiter（非泛型）
            var taskAwaiterType = taskGetAwaiterMethod.ReturnType;
            var taskAwaiterLocal = ilGenerator.DeclareLocal(taskAwaiterType);
            ilGenerator.Emit(OpCodes.Stloc, taskAwaiterLocal);

            // 调用 GetResult() 等待完成（同步等待）
            ilGenerator.Emit(OpCodes.Ldloca, taskAwaiterLocal);
            var taskGetResultMethod = taskAwaiterType.GetMethod("GetResult")!;
            ilGenerator.Emit(OpCodes.Call, taskGetResultMethod);

            // Task.GetResult() 返回 void，我们需要返回 null（object）
            ilGenerator.Emit(OpCodes.Ldnull);

            // 直接返回，跳过后续的 Task<object> 处理
            return null;
        }

        // 动态对象（如通过 Delegate 返回的 Task）在运行期规范化为 Task<object?>
        if (exprType == typeof(object) || exprType?.GetMethod("GetAwaiter") is null)
        {
            if (exprType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, exprType);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(IlRuntimeFunctions).GetMethod(nameof(IlRuntimeFunctions.ToAwaitableTask))!);
            exprType = typeof(Task<object>);
        }

        // 现在栈上是 Task<object>，调用 GetAwaiter() 方法获取等待器
        // 注意：这里假设如果是泛型 Task，一定是 Task<object>，或者至少有 GetAwaiter
        // 如果是 Task<T>，GetAwaiter 返回 TaskAwaiter<T>
        var getAwaiterMethod = exprType.GetMethod("GetAwaiter")!;
        ilGenerator.Emit(OpCodes.Callvirt, getAwaiterMethod);

        // 获取等待器类型
        var awaiterType = getAwaiterMethod.ReturnType;

        // 将等待器保存到局部变量
        var awaiterLocal = ilGenerator.DeclareLocal(awaiterType);
        ilGenerator.Emit(OpCodes.Stloc, awaiterLocal);

        // 检查等待器是否已完成
        var isCompletedProperty = awaiterType.GetProperty("IsCompleted")!;
        var isCompletedGetMethod = isCompletedProperty.GetGetMethod()!;

        // 定义标签
        var completedLabel = ilGenerator.DefineLabel();
        var endLabel = ilGenerator.DefineLabel();

        // 加载等待器地址，调用 IsCompleted 属性
        // TaskAwaiter<T> 是结构体，需要使用 Ldloca 和 Call
        ilGenerator.Emit(OpCodes.Ldloca, awaiterLocal);
        ilGenerator.Emit(OpCodes.Call, isCompletedGetMethod);

        // 如果已完成，跳转到获取结果
        ilGenerator.Emit(OpCodes.Brtrue_S, completedLabel);

        // 未完成，这里需要异步状态机支持
        // 目前生成同步等待代码，后续将替换为异步状态机切换

        // 加载等待器地址，调用 GetResult() 方法获取结果（同步等待，直到任务完成）
        ilGenerator.MarkLabel(completedLabel);
        ilGenerator.Emit(OpCodes.Ldloca, awaiterLocal);
        var getResultMethod = awaiterType.GetMethod("GetResult")!;
        ilGenerator.Emit(OpCodes.Call, getResultMethod);

        // 结束
        ilGenerator.MarkLabel(endLabel);
    
    
        return null;
    }

    public object? VisitFunctionCallExpression(FunctionCallExpression node)
    {
        if (node.FunctionExpression is LangId builtinErrorId &&
            LangErrorTypes.IsConstructible(builtinErrorId.IdName) &&
            !LangErrorBridge.IsUserShadowed(local, builtinErrorId.IdName))
        {
            EmitErrorConstructCall(builtinErrorId.IdName, node.Arguments, node.NamedArguments,
                node.Position);
            return null;
        }

        // 1. 优先尝试直接方法调用（针对 LangId 且在 DelegateVar 中存在的情况）
        if (node.FunctionExpression is LangId functionId)
        {
            var funcName = functionId.IdName;
            var paramTypes = node.Arguments.Select(arg => arg.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)).ToArray();
            var paramTypeNames = string.Join("_", paramTypes.Select(t => t.Name));
            var delegateKey = $"{funcName}${paramTypeNames}";

            if (local.DelegateVar.TryGetValue(delegateKey, out var method))
            {
                foreach (var arg in node.Arguments)
                {
                    arg.Accept(this);
                }

                ilGenerator.Emit(OpCodes.Call, method);
                return null;
            }
        }

        // 2. 通用委托调用逻辑
        // 加载函数表达式（期望是一个委托实例）
        node.FunctionExpression.Accept(this);
        var funcType = node.FunctionExpression.Accept(new TypeInferenceVisitor(local));

        if (typeof(Delegate).IsAssignableFrom(funcType))
        {
            var invokeMethod = funcType.GetMethod("Invoke");
            if (invokeMethod != null)
            {
                // 加载参数（处理值类型装箱与 object 拆箱）
                var invokeParams = invokeMethod.GetParameters();
                for (var i = 0; i < node.Arguments.Count; i++)
                {
                    var arg = node.Arguments[i];
                    arg.Accept(this);
                    if (i < invokeParams.Length)
                    {
                        var argType = arg.Accept(new TypeInferenceVisitor(local));
                        var paramType = invokeParams[i].ParameterType;
                        if (argType is not null && argType != paramType)
                        {
                            if (argType.IsValueType && !paramType.IsValueType)
                            {
                                ilGenerator.Emit(OpCodes.Box, argType);
                            }
                            else if (!argType.IsValueType && paramType.IsValueType)
                            {
                                ilGenerator.Emit(OpCodes.Unbox_Any, paramType);
                            }
                        }
                    }
                }

                // 调用委托的 Invoke 方法
                ilGenerator.Emit(OpCodes.Callvirt, invokeMethod);
                return null;
            }
        }

        // 集合索引、字典读取或返回抽象 Delegate 的表达式在编译期无法直接调用具体 Invoke，
        // 保留接收者与实参，通过 DynamicDelegateInvoker 进行动态调用（0/1/2 参数零数组分配）。
        if ((funcType == typeof(object) || typeof(Delegate).IsAssignableFrom(funcType)) &&
            node.NamedArguments.Count == 0)
        {
            switch (node.Arguments.Count)
            {
                case 0:
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.DynamicDelegateInvoker).GetMethod(nameof(Old8Lang.Runtime.DynamicDelegateInvoker.Invoke0))!);
                    return null;
                case 1:
                {
                    var argument = node.Arguments[0];
                    var argumentType = argument.Accept(new TypeInferenceVisitor(local));
                    argument.Accept(this);
                    if (argumentType == typeof(int))
                    {
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Runtime.DynamicDelegateInvoker).GetMethod(nameof(Old8Lang.Runtime.DynamicDelegateInvoker.Invoke1Int))!);
                    }
                    else
                    {
                        if (argumentType?.IsValueType == true) ilGenerator.Emit(OpCodes.Box, argumentType);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Runtime.DynamicDelegateInvoker).GetMethod(nameof(Old8Lang.Runtime.DynamicDelegateInvoker.Invoke1))!);
                    }
                    return null;
                }
                case 2:
                {
                    for (var index = 0; index < 2; index++)
                    {
                        var argument = node.Arguments[index];
                        argument.Accept(this);
                        var argumentType = argument.Accept(new TypeInferenceVisitor(local));
                        if (argumentType?.IsValueType == true) ilGenerator.Emit(OpCodes.Box, argumentType);
                    }
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.DynamicDelegateInvoker).GetMethod(nameof(Old8Lang.Runtime.DynamicDelegateInvoker.Invoke2))!);
                    return null;
                }
                default:
                    ilGenerator.Emit(OpCodes.Ldc_I4, node.Arguments.Count);
                    ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                    for (var index = 0; index < node.Arguments.Count; index++)
                    {
                        ilGenerator.Emit(OpCodes.Dup);
                        ilGenerator.Emit(OpCodes.Ldc_I4, index);
                        var argument = node.Arguments[index];
                        argument.Accept(this);
                        var argumentType = argument.Accept(new TypeInferenceVisitor(local));
                        if (argumentType?.IsValueType == true)
                        {
                            ilGenerator.Emit(OpCodes.Box, argumentType);
                        }

                        ilGenerator.Emit(OpCodes.Stelem_Ref);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.DynamicDelegateInvoker).GetMethod(nameof(Old8Lang.Runtime.DynamicDelegateInvoker.Invoke))!);
                    return null;
            }
        }

        // 如果是复杂的表达式函数调用且无法解析为委托，抛出异常
        throw new InvalidOperationError(node, $"无法调用类型为 {funcType} 的表达式");
    
    
    }

    public object? VisitOperation(Operation node)
    {
        if (node is PatternConditionExpression patternCondition)
            return EmitPatternCondition(patternCondition);

        // 调用带有ILGenerator参数的OutputType方法，该方法会生成实际的IL指令
        OperationTypeCache.Set(local, node, EmitOperationOutputType(node));

        return null;
    
    }

    /// <summary>
    /// 访问后缀自增/自减表达式节点（编译器）
    /// </summary>
    /// <remarks>
    /// 语义：返回变量旧值，并把变量写回为新值。
    /// 写回不复刻一遍存储逻辑，而是合成 `目标 &lt;- 目标 ± 1` 的赋值语句交给
    /// <see cref="VisitSetStatement"/>，这样局部变量、形参、字段、闭包捕获槽与全局槽位
    /// 都走与语句形式 <c>i++</c> 完全相同的路径。
    /// 数值校验在运行期做：静态已知非数值时直接抛 <c>INVALID_OPERATION_ERROR</c>；
    /// <c>object</c> 槽位里的装箱值还要在运行期再判一次。
    /// </remarks>
    public object? VisitPostfixUpdateExpression(PostfixUpdateExpression node)
    {
        var targetType = node.Target.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (targetType == typeof(void))
            targetType = typeof(object);

        var isStaticallyNumeric = targetType == typeof(int) || targetType == typeof(double);
        if (!isStaticallyNumeric && targetType != typeof(object))
        {
            // 静态类型已知不是数值：读一遍（保留删除检查等副作用），然后运行期报错。
            node.Target.Accept(this);
            EmitNonNumericOperandThrow(node, targetType);
            EmitDefaultValueOf(ilGenerator, targetType);
            return null;
        }

        // 旧值：走与普通读取一致的路径（含窄化、捕获、全局槽位），装箱后暂存
        node.Target.Accept(this);
        if (targetType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, targetType);

        var oldValue = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, oldValue);

        // object 槽位里的实际值可能是 bool/string/类实例，运行期再校验一次
        if (targetType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Ldloc, oldValue);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(PostfixUpdateRuntime).GetMethod(nameof(PostfixUpdateRuntime.EnsureNumeric))!);
            ilGenerator.Emit(OpCodes.Pop);
        }

        // 写回：合成 `目标 <- 目标 ± 1`，复用语句形式 i++ 的赋值路径
        var store = new SetStatement(
            new LangId(node.Target.IdName, position: node.Target.Position),
            new Operation(
                new LangId(node.Target.IdName, position: node.Target.Position),
                node.IsIncrement ? LangTokenType.Plus : LangTokenType.Minus,
                new ScalarLiteralExpression(new LiteralSyntax(LiteralKind.Int, 1, node.Position)),
                node.Position),
            node.Position);
        store.Accept(this);

        // 结果：旧值
        ilGenerator.Emit(OpCodes.Ldloc, oldValue);
        if (targetType.IsValueType)
            ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
        else if (targetType != typeof(object))
            ilGenerator.Emit(OpCodes.Castclass, targetType);

        return null;
    }

    /// <summary>生成「操作数不是数值」的运行时抛错 IL（抛 <c>INVALID_OPERATION_ERROR</c>）。</summary>
    private void EmitNonNumericOperandThrow(PostfixUpdateExpression node, Type actualType)
    {
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, actualType.Name);
        ilGenerator.Emit(OpCodes.Call,
            typeof(PostfixUpdateRuntime).GetMethod(nameof(PostfixUpdateRuntime.ThrowNonNumeric))!);
        ilGenerator.Emit(OpCodes.Throw);
    }

    /// <summary>为「必然抛错的表达式」补一个不可达的默认值占位，保持栈平衡。</summary>
    private static void EmitDefaultValueOf(ILGenerator il, Type type)
    {
        if (!type.IsValueType || type == typeof(void))
            il.Emit(OpCodes.Ldnull);
        else if (type == typeof(double))
        {
            il.Emit(OpCodes.Ldc_R8, 0d);
        }
        else
        {
            il.Emit(OpCodes.Ldc_I4_0);
            if (type != typeof(int) && type != typeof(bool) && type != typeof(char))
            {
                // 其他值类型（如 long/枚举）用 default(T) 保证类型匹配
                var local = il.DeclareLocal(type);
                il.Emit(OpCodes.Stloc, local);
                il.Emit(OpCodes.Ldloca, local);
                il.Emit(OpCodes.Initobj, type);
                il.Emit(OpCodes.Ldloc, local);
            }
        }
    }

    public object? VisitSuperExpression(SuperExpression node)
    {
        // 迁移自 SuperExpression.LoadIlValue()
        ilGenerator.Emit(OpCodes.Ldarg_0);
        return null;
    }

    public object? VisitThisExpression(ThisExpression node)
    {

        // Lambda 的第 0 个参数是闭包数组，不是实例本身。类方法中创建的
        // lambda 会把 node 作为捕获值保存，因此应从对应槽位读取实例。
        if (local.TryGetCapturedLocal("this", out var captured))
        {
            local.EmitLoadCapturedLocal(ilGenerator, captured);
            return null;
        }

        // 加载 node 指针（ldarg.0）
        // 在实例方法中，第一个参数（索引 0）总是 node 指针
        ilGenerator.Emit(OpCodes.Ldarg_0);
    
    
        return null;
    }

    public object? VisitDslExpression(DslExpression node)
    {
        var sourceFile = node.BodyPosition.FileName ?? local.FilePath ?? "";
        ilGenerator.Emit(OpCodes.Ldstr, node.DslId);
        ilGenerator.Emit(OpCodes.Ldstr, node.Body);
        ilGenerator.Emit(OpCodes.Ldstr, sourceFile);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.BodyPosition.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.BodyPosition.Column);
        ilGenerator.Emit(
            OpCodes.Call,
            typeof(Old8Lang.Runtime.Dsl.DslRuntimeBridge).GetMethod(
                nameof(Old8Lang.Runtime.Dsl.DslRuntimeBridge.ExecuteForCurrentHost))!);
        return null;
    }

    public object? VisitTernaryExpression(TernaryExpression node)
    {

        // 条件表达式（object 静态类型统一转换成原生 bool）
        ConditionIlHelper.EmitBoolOperand(node.Condition, ilGenerator, local);

        // 创建条件分支
        var elseLabel = ilGenerator.DefineLabel();
        var endLabel = ilGenerator.DefineLabel();

        // 如果条件为假，跳转到else分支
        ilGenerator.Emit(OpCodes.Brfalse, elseLabel);

        // 汇合类型由 TypeUnifier 决定（int + double → double，int + string → object），
        // 两条分支都要先转换成该类型，否则栈上类型不一致会生成无效 IL。
        var resultType = node.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

        // 条件为真时执行的表达式
        var trueType = node.TrueExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        node.TrueExpression.Accept(this);
        IlTypeCoercion.Emit(ilGenerator, trueType, resultType);
        ilGenerator.Emit(OpCodes.Br, endLabel);

        // 条件为假时执行的表达式
        ilGenerator.MarkLabel(elseLabel);
        var falseType = node.FalseExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        node.FalseExpression.Accept(this);
        IlTypeCoercion.Emit(ilGenerator, falseType, resultType);

        // 结束标签
        ilGenerator.MarkLabel(endLabel);

        return null;
    
    }

    // ===== Value 节点实现 =====
    // Value节点在 IL 模式下通常直接加载常量或调用LoadIlValue

}
