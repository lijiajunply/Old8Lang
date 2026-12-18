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

    public object? VisitAnyLangValue(AnyLangValue node)
    {

        // IL 代码生成（IL 模式）
        var dictType = typeof(Dictionary<string, object>);
        var constructor = dictType.GetConstructor(Type.EmptyTypes)!;

        ilGenerator.Emit(OpCodes.Newobj, constructor);

        foreach (var (fieldName, fieldValue) in node.InstanceData)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldstr, fieldName);

            fieldValue.Accept(this);

            var valueType = fieldValue.Accept(new TypeInferenceVisitor(local));
            if (valueType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, valueType);
            }

            var addMethod = dictType.GetMethod("Add", [typeof(string), typeof(object)])!;
            ilGenerator.Emit(OpCodes.Callvirt, addMethod);
        }

        return null;
    
    }

    public object? VisitArrayLangValue(ArrayLangValue node)
    {
        if (node.Values.Any(element => element is SpreadElementExpression))
            return EmitSpreadCollection(node.Values, asArray: true);

        // 创建一个长度为 len 的对象数组
        var len = node.RunResult.Length;
        ilGenerator.Emit(OpCodes.Ldc_I4, len); // 加载数组长度
        ilGenerator.Emit(OpCodes.Newarr, typeof(object)); // 创建新数组

        for (var i = 0; i < len; i++)
        {
            ilGenerator.Emit(OpCodes.Dup); // 复制数组引用
            ilGenerator.Emit(OpCodes.Ldc_I4, i); // 加载索引

            Type t;
            if (len == node.Values.Count)
            {
                // 如果Values列表有元素，使用Values[i]
                node.Values[i].Accept(new CompilerVisitor(ilGenerator, local));
                t = node.Values[i].Accept(new TypeInferenceVisitor(local))!;
            }
            else
            {
                // 否则，使用RunResult[i]，但要确保它不为null
                var item = node.RunResult[i];
                if (item is null)
                {
                    // 如果item为null，加载一个null值
                    ilGenerator.Emit(OpCodes.Ldnull);
                    t = typeof(object);
                }
                else
                {
                    item.Accept(this);
                    t = item.Accept(new TypeInferenceVisitor(local))!;
                }
            }

            ilGenerator.Emit(OpCodes.Box, t); // 将值转换为object
            ilGenerator.Emit(OpCodes.Stelem_Ref); // 将值存入数组
        }

        return null;
    
    }

    /// <summary>
    /// 含展开元素的数组/列表字面量：先构建 List&lt;object&gt;，数组再转 object[]。
    /// </summary>
    private object? EmitSpreadCollection(IReadOnlyList<LangExpression> elements, bool asArray)
    {
        var listType = typeof(List<object>);
        var listConstructor = listType.GetConstructor(Type.EmptyTypes)!;
        var addMethod = listType.GetMethod("Add", [typeof(object)])!;
        var appendSpreadMethod = typeof(SpreadRuntime).GetMethod(
            nameof(SpreadRuntime.AppendObjectList),
            [typeof(List<object>), typeof(object)])!;

        ilGenerator.Emit(OpCodes.Newobj, listConstructor);
        var listLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, listLocal);

        foreach (var element in elements)
        {
            ilGenerator.Emit(OpCodes.Ldloc, listLocal);
            if (element is SpreadElementExpression spread)
            {
                spread.Expression.Accept(this);
                EmitBoxForObject(spread.Expression);
                ilGenerator.Emit(OpCodes.Call, appendSpreadMethod);
            }
            else
            {
                element.Accept(this);
                EmitBoxForObject(element);
                ilGenerator.Emit(OpCodes.Callvirt, addMethod);
            }
        }

        ilGenerator.Emit(OpCodes.Ldloc, listLocal);
        if (asArray)
            ilGenerator.Emit(OpCodes.Callvirt, listType.GetMethod("ToArray")!);
        return null;
    }

    /// <summary>表达式结果若为值类型，装箱成 object 以匹配 List&lt;object&gt;/展开辅助的形参。</summary>
    private void EmitBoxForObject(LangExpression expression)
    {
        var inferredType = expression.Accept(new TypeInferenceVisitor(local));
        if (inferredType is { IsValueType: true })
            ilGenerator.Emit(OpCodes.Box, inferredType);
    }

    public object? VisitSpreadElementExpression(SpreadElementExpression node) =>
        throw new InvalidOperationError(node, "展开元素 '...' 只能出现在数组或列表字面量中");

    public object? VisitAsyncGeneratorLangValue(AsyncGeneratorLangValue node)
    {

        // 异步生成器在 IL 模式下返回一个可以迭代的对象
        // 我们创建一个委托，当调用时会返回一个IAsyncEnumerable<object>
        
        // 1. 确定参数类型和返回类型
        var parameterTypes = node.AsyncFunc.Ids?.Select(item =>
        {
            var resolved = item.Accept(new TypeInferenceVisitor(local));
            return resolved is null ? typeof(object) : IlReturnTypeHelper.ResolveStorage(resolved, item.AssumptionType);
        }).ToArray() ?? Array.Empty<Type>();
        var returnType = typeof(IAsyncEnumerable<object>);

        // 2. 创建 DynamicMethod
        var dynamicMethod = new DynamicMethod(
            $"AsyncGenerator_{node.AsyncFunc.Id?.IdName ?? "Anonymous"}",
            returnType,
            parameterTypes!,
            true
        );

        // 3. 生成方法体
        var methodIl = dynamicMethod.GetILGenerator();

        // 创建新的LocalManager实例，专门用于生成器函数体的IL生成
        var funcLocal = new LocalManager()
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule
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

        // 处理参数
        if (node.AsyncFunc.Ids != null)
        {
            for (var i = 0; i < node.AsyncFunc.Ids.Count; i++)
            {
                var id = node.AsyncFunc.Ids[i];
                var paramType = parameterTypes[i];
                var localVar = methodIl.DeclareLocal(paramType!);
                funcLocal.AddLocalVar(id.IdName, localVar);
                funcLocal.LocalVarTypes[id.IdName] = paramType!;

                methodIl.Emit(OpCodes.Ldarg, i);
                methodIl.Emit(OpCodes.Stloc, localVar);
            }
        }

        // 生成异步生成器的方法体
        node.GenerateGeneratorMethodBody(methodIl, funcLocal.EnsureDynamicModule());

        // 4. 创建委托并加载到栈上
        var delegateType = System.Linq.Expressions.Expression.GetDelegateType(
            parameterTypes!.Cast<Type>().Concat([returnType]).ToArray());

        ilGenerator.Emit(OpCodes.Ldnull); // target (null for static method)
        ilGenerator.Emit(OpCodes.Ldftn, dynamicMethod);
        ilGenerator.Emit(OpCodes.Newobj, delegateType.GetConstructors()[0]);

        return null;
    
    }

    public object? VisitAsyncStreamLangValue(AsyncStreamLangValue node)
    {

        // 异步流的 IL 代码生成（后续实现）
        ilGenerator.Emit(OpCodes.Ldnull);

        return null;
    
    }

    public object? VisitAsyncSequenceLangValue(AsyncSequenceLangValue node)
    {
        // 异步序列是运行时值：IL 侧由全局函数返回 NativeAsyncSequenceValue，不由 AST 直接生成
        ilGenerator.Emit(OpCodes.Ldnull);
        return null;
    }

    public object? VisitCancellationTokenLangValue(CancellationTokenLangValue node)
    {

        throw new NotImplementedError(
            node.Position,
            "IL 模式暂不支持 CancellationToken 类型"
        );

    
    }

    public object? VisitCancellationTokenSourceLangValue(CancellationTokenSourceLangValue node)
    {

        throw new NotImplementedError(
            node.Position,
            "IL 模式暂不支持 CancellationTokenSource 类型"
        );

    
    }

    public object? VisitDictionaryLangValue(DictionaryLangValue node)
    {

        var listConstructor = typeof(Dictionary<object, object>).GetConstructor(Type.EmptyTypes)!;
        ilGenerator.Emit(OpCodes.Newobj, listConstructor); // 创建 List<int> 实例

        var l = ilGenerator.DeclareLocal(typeof(Dictionary<object, object>));
        ilGenerator.Emit(OpCodes.Stloc, l);

        // 向 Dictionary<object, object> 中添加元素。
        // 用索引器赋值而不是 Add：字典字面量的重复键应「最后写入胜出」（与解释器 / VM 一致），
        // Add 会在重复键上抛 “An item with the same key has already been added”。
        var setItemMethod = typeof(Dictionary<object, object>).GetProperty("Item")!.GetSetMethod()!;
        foreach (var expr in node.Tuples)
        {
            ilGenerator.Emit(OpCodes.Ldloc, l);
            expr.Elements[0].Accept(new CompilerVisitor(ilGenerator, local));
            var keyType = expr.Elements[0].Accept(new TypeInferenceVisitor(local));
            // 只有值类型才需要装箱
            if (keyType!.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, keyType);
            }

            expr.Elements[1].Accept(new CompilerVisitor(ilGenerator, local));
            var valueType = expr.Elements[1].Accept(new TypeInferenceVisitor(local));
            // 只有值类型才需要装箱
            if (valueType!.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, valueType);
            }

            ilGenerator.Emit(OpCodes.Callvirt, setItemMethod); // 调用索引器 set_Item
        }

        ilGenerator.Emit(OpCodes.Ldloc, l);

        return null;
    
    }

    public object? VisitErrorLangValue(ErrorLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitGeneratorLangValue(GeneratorLangValue node)
    {

        // 生成器的IL代码生成（后续实现）

        return null;
    
    }




    /// <summary>按名字查找所有已注册重载的形参列表（用于命名实参的编译期校验）。</summary>
    private static List<List<LangId>> FindFunctionParameterCandidates(string name, LocalManager local)
    {
        var candidates = new List<List<LangId>>();
        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (key == name || key.StartsWith($"{name}$", StringComparison.Ordinal))
            {
                candidates.Add(parameters);
            }
        }

        return candidates;
    }

    /// <summary>
    /// 命名实参的编译期校验：与解释器（<c>FuncLangValue.ValidateNamedArguments</c> /
    /// <c>ReorderArgumentsWithNamedParameters</c>）保持相同的检查顺序与错误消息，
    /// 保证同一段源码在三种模式下报同样的 ARGUMENT_ERROR 文本。
    /// </summary>
    private static void ValidateNamedArguments(Instance node, List<LangId> parameters)
    {
        var functionName = node.Id.IdName;
        var namedArguments = node.NamedArgs!;

        // 1. 重复命名参数
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var namedArgument in namedArguments)
        {
            if (!seenNames.Add(namedArgument.Name))
            {
                throw new ArgumentError(node.Position,
                    $"命名参数 '{namedArgument.Name}' 重复指定");
            }
        }

        // 2. 命名参数指向 params 参数
        var paramsParameter = parameters.FirstOrDefault(parameter =>
            parameter.IsParams && namedArguments.Any(named => named.Name == parameter.IdName));
        if (paramsParameter is not null)
        {
            throw new ArgumentError(node.Position,
                $"不支持对 params 参数 '{paramsParameter.IdName}' 使用命名参数");
        }

        // 3. 位置参数过多
        if (node.Ids.Count > parameters.Count)
        {
            throw new ArgumentError(node.Position,
                $"函数 '{functionName}' 期望最多 {parameters.Count} 个参数，但位置参数提供了 {node.Ids.Count} 个");
        }

        // 4. 参数名不存在 / 与位置参数冲突
        foreach (var namedArgument in namedArguments)
        {
            var index = parameters.FindIndex(parameter => parameter.IdName == namedArgument.Name);
            if (index < 0)
            {
                throw new ArgumentError(node.Position,
                    $"函数 '{functionName}' 没有名为 '{namedArgument.Name}' 的参数");
            }

            if (index < node.Ids.Count)
            {
                throw new ArgumentError(node.Position,
                    $"参数 '{namedArgument.Name}' 已经通过位置参数提供，不能重复指定");
            }
        }

        // 5. 必需参数未提供（params 参数由解释器补空数组，不算必需）
        for (var index = node.Ids.Count; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            if (namedArguments.Any(named => named.Name == parameter.IdName))
            {
                continue;
            }

            if (parameter.DefaultValue is null && !parameter.IsParams)
            {
                throw new ArgumentError(node.Position,
                    $"函数 '{functionName}' 的必需参数 '{parameter.IdName}' (第{index + 1}个参数) 未提供值");
            }
        }
    }

    /// <summary>
    /// 已注册全局函数的命名实参：按参数名重排成位置参数后直接生成 IL。
    /// </summary>
    private static bool TryEmitNamedGlobalFunctionCall(
        Instance node,
        ILGenerator ilGenerator,
        LocalManager local,
        out Type? returnType)
    {
        returnType = null;
        GlobalFunctionInitializer.EnsureInitialized();
        var overloadGroup = GlobalFunctionRegistry.Instance.GetOverloadGroup(node.Id.IdName);
        if (overloadGroup is null || overloadGroup.Overloads.Count == 0)
        {
            return false;
        }

        // 多个重载时优先选择覆盖全部命名参数的重载，避免只看 Overloads[0] 漏匹配；
        // 若没有任何重载覆盖，仍交给 Overloads[0] 在重排时报参数名错误。
        var candidate = overloadGroup.Overloads.Count == 1
            ? overloadGroup.Overloads[0]
            : overloadGroup.Overloads.FirstOrDefault(overload =>
                  overload.ParameterNames is { Length: > 0 } &&
                  node.NamedArgs!.All(named =>
                      overload.ParameterNames.Contains(named.Name, StringComparer.Ordinal)))
              ?? overloadGroup.Overloads[0];
        var ordered = node.ReorderGlobalFunctionArguments(candidate, node.Ids, node.NamedArgs!, node.Position);
        var globalFunc = overloadGroup.Overloads.Count == 1
            ? candidate
            : GlobalFunctionRegistry.Instance.ResolveFunction(node.Id.IdName, ordered, local) ?? candidate;
        globalFunc.GenerateIl(ordered, ilGenerator, local, node.Position);
        returnType = globalFunc.GetReturnType(ordered, local);
        return true;
    }

    /// <summary>
    /// 把一次函数调用（位置 + 命名实参）重建为解释器 Instance 执行。
    /// </summary>
    private static void EmitInstanceCallViaInterpreter(Instance node, ILGenerator ilGenerator, LocalManager local)
    {
        ilGenerator.Emit(OpCodes.Ldstr, node.Id.IdName);

        ilGenerator.Emit(OpCodes.Ldc_I4, node.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < node.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = node.Ids[index];
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var namedArguments = node.NamedArgs ?? [];
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        for (var index = 0; index < namedArguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldstr, namedArguments[index].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, namedArguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < namedArguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = namedArguments[index].Value;
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(IlRuntimeFunctions).GetMethod(nameof(IlRuntimeFunctions.InvokeInstance))!);
    }

    /// <summary>
    /// 把 CLR 类型名转换成 Old8Lang 类型注解里使用的写法。
    /// </summary>
    private static string ToLanguageTypeName(Type type)
    {
        if (type == typeof(int)) return "int";
        if (type == typeof(double)) return "double";
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(char)) return "char";
        if (type == typeof(object)) return "object";
        return type.Name;
    }

    /// <summary>
    /// 检查函数调用的实参静态类型是否与形参不兼容；是则发射运行期 TypeError 并返回 true。
    /// </summary>
    private static bool TryEmitArgumentTypeMismatch(Instance node, System.Reflection.ParameterInfo[] parameters,
        List<LangId>? funcParams, ILGenerator ilGenerator, LocalManager local,
        Type returnType, out Type emittedReturnType)
    {
        emittedReturnType = returnType;

        for (var index = 0; index < node.Ids.Count && index < parameters.Length; index++)
        {
            var argumentType = node.Ids[index].Accept(new TypeInferenceVisitor(local));
            if (argumentType is null)
            {
                continue;
            }

            var parameterType = parameters[index].ParameterType;
            var compatible = parameterType == argumentType ||
                             parameterType == typeof(object) || argumentType == typeof(object) ||
                             parameterType.IsAssignableFrom(argumentType) ||
                             (parameterType == typeof(double) &&
                              (argumentType == typeof(int) || argumentType == typeof(char))) ||
                             // int 形参只接受 char 的无损放宽；double 实参进 int 形参是截断，
                             // 解释器/VM 都按 TYPE_ERROR 处理。
                             (parameterType == typeof(int) && argumentType == typeof(char)) ||
                             // 枚举成员在 IL 里是底层 int32
                             (parameterType.IsEnum && argumentType == typeof(int)) ||
                             (parameterType == typeof(int) && argumentType.IsEnum);
            if (compatible)
            {
                continue;
            }

            var parameterName = index < (funcParams?.Count ?? 0)
                ? funcParams![index].IdName
                : parameters[index].Name ?? $"参数{index + 1}";

            ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(parameterType));
            ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(argumentType));
            ilGenerator.Emit(OpCodes.Ldstr, parameterName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowParameterMismatch))!);

            if (returnType == typeof(void))
            {
                ilGenerator.Emit(OpCodes.Pop);
            }
            else if (returnType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
            }
            else if (returnType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, returnType);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// 为同名重载候选打分：返回负值表示实参静态类型与该候选不兼容，不能选中。
    /// 打分用于在「参数个数相同」的重载之间挑最合适的版本（精确匹配 &gt; 可赋值/装箱 &gt; 无损数值放宽）。
    /// 与解释器/VM 语义对齐：double 实参不会隐式落到 int 形参（那会截断小数点后的值），
    /// 因此这类有损收窄一律视为不兼容，让调用回落到泛型特化或运行期判定。
    /// </summary>
    internal static int ScoreOverloadCandidate(MethodInfo method, Type?[] argumentTypes)
    {
        var parameters = method.GetParameters();
        var score = 0;

        for (var index = 0; index < argumentTypes.Length && index < parameters.Length; index++)
        {
            var parameterType = parameters[index].ParameterType;
            var argumentType = argumentTypes[index];

            // 静态类型未知（object/null）：按原宽松策略处理，由运行期决定。
            if (argumentType is null || argumentType == typeof(object))
                continue;

            if (parameterType == argumentType)
            {
                score += 4;
                continue;
            }

            if (parameterType == typeof(object))
            {
                score += 1;
                continue;
            }

            if (parameterType.IsAssignableFrom(argumentType))
            {
                score += 2;
                continue;
            }

            // 无损放宽：int/char 实参可进 double 形参（三模式一致）。
            if (parameterType == typeof(double) &&
                (argumentType == typeof(int) || argumentType == typeof(char)))
            {
                score += 1;
                continue;
            }

            if (parameterType == typeof(int) && argumentType == typeof(char))
            {
                score += 1;
                continue;
            }

            // 枚举成员在 IL 里是底层 int32。
            if ((parameterType.IsEnum && argumentType == typeof(int)) ||
                (parameterType == typeof(int) && argumentType.IsEnum))
            {
                score += 1;
                continue;
            }

            // 其他值类型进 string 形参（ToString 转换）：解释器/VM 的形参类型校验会拒绝
            // 非 string 实参，这里同样视为不兼容，避免静默改变调用语义。
            if (parameterType == typeof(string) && argumentType.IsValueType)
                return -1;

            // 含 double/decimal 等浮点实参进整型形参的有损收窄：不兼容。
            return -1;
        }

        return score;
    }

    private bool TryResolveBusinessClassType(string name, out Type? classType)
    {
        if (local.ClassVar.TryGetValue(name, out var candidate) &&
            BusinessErrorRuntime.TryGetInfo(candidate, out _))
        {
            classType = candidate;
            return true;
        }

        if (local.InClassEnv is TypeBuilder building && building.Name == name &&
            BusinessErrorRuntime.TryGetInfo(building, out _))
        {
            classType = building;
            return true;
        }

        classType = null;
        return false;
    }

    private static bool IsKnownClassConstructionName(string name, LocalManager local)
    {
        if (local.ClassVar.ContainsKey(name))
            return true;
        if (local.InClassEnv is TypeBuilder building && building.Name == name)
            return true;
        return local.ClassVar.Any(pair => pair.Key == name && pair.Value is TypeBuilder);
    }

    private sealed record InitCandidate(
        MethodInfo Method,
        Type[] ParameterTypes,
        string[] ParameterNames,
        LangExpression?[]? Defaults);

    private sealed record InitCallBinding(
        MethodInfo Method,
        Type[] ParameterTypes,
        LangExpression[] Arguments);

    private sealed record InitBindFailure(
        string Message,
        SourcePosition Position);

    private static bool IsDeclaredInitializer(MethodInfo method)
    {
        var parameters = method.GetParameters();
        if (parameters.Length == 0)
            return true;
        return parameters.All(parameter => !string.IsNullOrEmpty(parameter.Name));
    }

    private static List<InitCandidate> CollectDeclaredInitCandidates(Type classType, LocalManager local)
    {
        var candidates = new List<InitCandidate>();
        Type? completedStart = null;

        if (classType is TypeBuilder typeBuilder)
        {
            for (Type? current = typeBuilder; current is TypeBuilder currentBuilder; current = currentBuilder.BaseType)
            {
                if (local.BuildingClassMethods.TryGetValue(currentBuilder, out var pendingMethods))
                {
                    foreach (var pending in pendingMethods)
                    {
                        if (pending.Name != "init" || pending.IsStatic)
                            continue;
                        local.TryGetClassMethodDefaults(currentBuilder, "init", pending.ParameterTypes.Length,
                            out var defaults);
                        candidates.Add(new InitCandidate(
                            pending.Method,
                            pending.ParameterTypes,
                            pending.ParameterNames,
                            defaults.Length == pending.ParameterTypes.Length ? defaults : null));
                    }

                    if (candidates.Count > 0)
                        return candidates;
                }

                if (currentBuilder.BaseType is { } baseType &&
                    baseType is not TypeBuilder &&
                    baseType != typeof(object) &&
                    baseType != typeof(LangObject))
                {
                    completedStart = baseType;
                }
            }
        }
        else
        {
            completedStart = classType;
        }

        if (completedStart is null)
            return candidates;

        var currentType = completedStart;
        while (currentType is not null && currentType != typeof(object) && currentType != typeof(LangObject))
        {
            var declared = currentType
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == "init" && IsDeclaredInitializer(method));
            foreach (var method in declared)
            {
                var parameters = method.GetParameters();
                local.TryGetClassMethodDefaults(currentType, "init", parameters.Length, out var defaults);
                candidates.Add(new InitCandidate(
                    method,
                    parameters.Select(parameter => parameter.ParameterType).ToArray(),
                    parameters.Select(parameter => parameter.Name ?? string.Empty).ToArray(),
                    defaults.Length == parameters.Length ? defaults : null));
            }

            if (candidates.Count > 0)
                return candidates;

            currentType = currentType.BaseType;
        }

        return candidates;
    }

    private InitCallBinding BindInitArguments(Instance node, List<InitCandidate> candidates)
    {
        var positioned = node.Ids;
        var named = node.NamedArgs ?? new List<NamedArgument>();

        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var namedArg in named)
        {
            if (!seenNames.Add(namedArg.Name))
            {
                throw new ArgumentError(namedArg.Position,
                    $"命名参数 '{namedArg.Name}' 重复指定");
            }
        }

        InitCallBinding? bestBinding = null;
        var bestScore = int.MinValue;
        foreach (var candidate in candidates)
        {
            if (!TryBindInitCandidate(node, candidate, out var binding, out _, out var score))
                continue;

            if (bestBinding is null || score > bestScore)
            {
                bestBinding = binding;
                bestScore = score;
            }
        }

        if (bestBinding is not null)
            return bestBinding;

        var diagnosticCandidate = candidates
            .FirstOrDefault(candidate => named.All(namedArg =>
                candidate.ParameterNames.Contains(namedArg.Name, StringComparer.Ordinal)))
            ?? candidates.FirstOrDefault(candidate =>
                candidate.ParameterTypes.Length == positioned.Count + named.Count)
            ?? candidates[0];

        if (!TryBindInitCandidate(node, diagnosticCandidate, out _, out var failure, out _))
        {
            throw new ArgumentError(failure!.Position, failure.Message);
        }

        throw new ArgumentError(node.Position, "参数错误：无法绑定 init 参数");
    }

    private bool TryBindInitCandidate(
        Instance node,
        InitCandidate candidate,
        out InitCallBinding? binding,
        out InitBindFailure? failure,
        out int score)
    {
        binding = null;
        failure = null;
        score = 0;

        var positioned = node.Ids;
        var named = node.NamedArgs ?? new List<NamedArgument>();
        var hasNamed = named.Count > 0;
        var parameterCount = candidate.ParameterTypes.Length;

        if (positioned.Count > parameterCount)
        {
            failure = hasNamed
                ? new InitBindFailure(
                    $"函数 'init' 期望最多 {parameterCount} 个参数，但位置参数提供了 {positioned.Count} 个",
                    node.Position)
                : new InitBindFailure(
                    $"函数 'init' 期望最多 {parameterCount} 个参数，但实际提供了 {positioned.Count} 个参数",
                    node.Position);
            return false;
        }

        var slots = new LangExpression?[parameterCount];
        for (var i = 0; i < positioned.Count; i++)
            slots[i] = positioned[i];

        foreach (var namedArg in named)
        {
            var index = Array.FindIndex(candidate.ParameterNames,
                name => string.Equals(name, namedArg.Name, StringComparison.Ordinal));
            if (index < 0)
            {
                failure = new InitBindFailure(
                    $"函数 'init' 没有名为 '{namedArg.Name}' 的参数",
                    namedArg.Position);
                return false;
            }

            if (slots[index] is not null)
            {
                failure = new InitBindFailure(
                    $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定",
                    namedArg.Position);
                return false;
            }

            slots[index] = namedArg.Value;
        }

        for (var i = 0; i < parameterCount; i++)
        {
            if (slots[i] is not null)
                continue;

            var defaultValue = candidate.Defaults is not null && i < candidate.Defaults.Length
                ? candidate.Defaults[i]
                : null;
            if (defaultValue is not null)
            {
                slots[i] = defaultValue;
                continue;
            }

            var parameterName = i < candidate.ParameterNames.Length &&
                                !string.IsNullOrEmpty(candidate.ParameterNames[i])
                ? candidate.ParameterNames[i]
                : $"参数{i}";
            failure = hasNamed
                ? new InitBindFailure(
                    $"函数 'init' 的必需参数 '{parameterName}' (第{i + 1}个参数) 未提供值",
                    node.Position)
                : new InitBindFailure(
                    $"函数 'init' 的参数 '{parameterName}' 缺少实参且没有默认值",
                    node.Position);
            return false;
        }

        if (positioned.Count + named.Count == parameterCount)
            score += 100;
        if (candidate.Defaults is not null)
            score += 10;
        score += named.Count;

        foreach (var namedArg in named)
        {
            var parameterIndex = Array.FindIndex(candidate.ParameterNames,
                name => string.Equals(name, namedArg.Name, StringComparison.Ordinal));
            if (parameterIndex >= 0)
                score += ScoreInitArgumentType(parameterIndex, namedArg.Value, candidate);
        }

        for (var i = 0; i < positioned.Count; i++)
            score += ScoreInitArgumentType(i, positioned[i], candidate);

        binding = new InitCallBinding(candidate.Method, candidate.ParameterTypes,
            slots.Select(slot => slot!).ToArray());
        return true;
    }

    private int ScoreInitArgumentType(int parameterIndex, LangExpression argument, InitCandidate candidate)
    {
        var targetType = candidate.ParameterTypes[parameterIndex];
        if (targetType == typeof(object))
            return 0;

        var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (argumentType == typeof(object))
            return 0;
        if (targetType == argumentType)
            return 2;
        if (targetType.IsAssignableFrom(argumentType))
            return 1;
        return 0;
    }

    public object? VisitInstance(Instance node)
    {
        // 内建类形式构造函数：TaskCompletionSource() / CancellationTokenSource([timeoutMs])
        if (node.Id.IdName == "TaskCompletionSource" && !local.ClassVar.ContainsKey("TaskCompletionSource"))
        {
            if (node.Ids.Count != 0)
            {
                throw new Old8Lang.Error.ArgumentError(node.Position,
                    $"TaskCompletionSource 构造函数期望 0 个参数，但提供了 {node.Ids.Count} 个");
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper)
                    .GetMethod(nameof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper.CreateTaskCompletionSource))!);
            return null;
        }

        if (node.Id.IdName == "CancellationTokenSource" && !local.ClassVar.ContainsKey("CancellationTokenSource"))
        {
            if (node.Ids.Count == 0)
            {
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper)
                        .GetMethod(nameof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper.CreateCancellationTokenSource))!);
                return null;
            }

            if (node.Ids.Count == 1)
            {
                node.Ids[0].Accept(this);
                var delayType = node.Ids[0].Accept(new TypeInferenceVisitor(local));
                if (delayType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
                }

                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper)
                        .GetMethod(nameof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper.CreateCancellationTokenSourceWithDelay))!);
                return null;
            }

            throw new Old8Lang.Error.ArgumentError(node.Position,
                $"CancellationTokenSource 构造函数期望 0 或 1 个参数，但提供了 {node.Ids.Count} 个");
        }

        // from "Module" import { F }：直接调用导入的标准库函数
        if (StandardLibraryILHelper.TryResolveFunction(node, local, out var importedFunction, out _))
        {
            StandardLibraryILHelper.EmitFunctionCall(importedFunction, node, ilGenerator, local);
            return null;
        }

        if (LangErrorTypes.IsConstructible(node.Id.IdName) &&
            !LangErrorBridge.IsUserShadowed(local, node.Id.IdName))
        {
            EmitErrorConstructCall(node.Id.IdName, node.Ids, node.NamedArgs, node.Position);
            return null;
        }

        if ((node.NamedArgs?.Count ?? 0) > 0 &&
            !local.DelegateVar.ContainsKey(node.Id.IdName) &&
            !local.LocalDelegateTypes.ContainsKey(node.Id.IdName) &&
            !local.FuncParameters.ContainsKey(node.Id.IdName) &&
            !local.HasLocalBinding(node.Id.IdName) &&
            !local.GenericFunctions.ContainsKey(node.Id.IdName) &&
            TryResolveBusinessClassType(node.Id.IdName, out var namedBusinessType))
        {
            EmitBusinessNamedConstruction(node, namedBusinessType!);
            return null;
        }

        // 调用实参展开（...args）：先按原始项求值并收集，再交给运行期绑定器完成
        // 展开、命名重排、默认值、params 与重载选择，不在 IL 侧回退到解释器函数体。
        if (node.Ids.Any(argument => argument is SpreadElementExpression))
        {
            var spreadCandidates = BuildSpreadCandidates(node.Id.IdName, local);
            if (spreadCandidates.Count > 0)
            {
                EmitSpreadFunctionCall(node, spreadCandidates, ilGenerator, local);
                return null;
            }
            if (local.GenericFunctions.TryGetValue(node.Id.IdName, out var spreadGenericFunc))
            {
                var spreadArgTypes = node.Ids
                    .Select(id => InferGenericSpreadArgumentType(id, local))
                    .ToList();
                var spreadTypeArgs = GenericMethodSpecializer.InferTypeArguments(
                    spreadGenericFunc, spreadArgTypes, local);
                if (spreadTypeArgs is not null)
                {
                    EmitGenericSpreadCall(node.Ids, node.NamedArgs, node.Position, node.Id.IdName,
                        spreadTypeArgs);
                    return null;
                }
            }
        }

        // 纯位置调用：已注册函数但实参数量少于必需参数时，编译期就报 ArgumentError
        // （解释器/VM 在运行期报；这里属于 IL 类型检查的一部分，避免生成错误调用）。
        if ((node.NamedArgs?.Count ?? 0) == 0)
        {
            var positionalCandidates = FindFunctionParameterCandidates(node.Id.IdName, local);
            if (positionalCandidates.Count > 0)
            {
                var canAccept = positionalCandidates.Any(parameters =>
                {
                    if (parameters.Any(parameter => parameter.IsParams))
                    {
                        return true;
                    }

                    var required = parameters.Count(parameter => parameter.DefaultValue is null);
                    return node.Ids.Count >= required && node.Ids.Count <= parameters.Count;
                });

                if (!canAccept)
                {
                    var minRequired = positionalCandidates.Min(parameters =>
                        parameters.Any(parameter => parameter.IsParams)
                            ? 0
                            : parameters.Count(parameter => parameter.DefaultValue is null));
                    var maxAccepted = positionalCandidates.Max(parameters =>
                        parameters.Any(parameter => parameter.IsParams)
                            ? int.MaxValue
                            : parameters.Count);
                    var message = node.Ids.Count < minRequired
                        ? $"函数 '{node.Id.IdName}' 的参数不足：期望至少 {minRequired} 个，实际 {node.Ids.Count} 个"
                        : $"函数 '{node.Id.IdName}' 的参数过多：最多接受 {maxAccepted} 个，实际 {node.Ids.Count} 个";
                    throw new Old8Lang.Error.ArgumentError(node.Position, message);
                }
            }
        }

        // 词法用户绑定优先于同名内置函数（T16）：已有用户函数/局部委托/类/泛型函数
        // 等绑定时，调用按用户绑定编译，不再回落到全局函数注册表。
        var hasUserBinding = node.HasUserBinding(local);

        // 命名实参统一交给解释器语义执行：编译后的委托按位置调用，
        // 这里由 IlRuntimeFunctions.InvokeInstance 重建 Instance，
        // 完成命名重排/默认值/重复参数等校验（与解释器一致）。
        if ((node.NamedArgs?.Count ?? 0) > 0 &&
            !IsKnownClassConstructionName(node.Id.IdName, local))
        {
            var candidates = FindFunctionParameterCandidates(node.Id.IdName, local);
            if (candidates.Count > 0)
            {
                Exception? firstError = null;
                var matched = false;
                foreach (var candidate in candidates)
                {
                    try
                    {
                        ValidateNamedArguments(node, candidate);
                        matched = true;
                        break;
                    }
                    catch (Exception error)
                    {
                        firstError ??= error;
                    }
                }

                if (!matched && firstError is not null)
                {
                    throw firstError;
                }

                // 接收者是局部函数值（lambda 赋值）时，编译期按形参名重排成位置调用。
                if (matched && (local.GetLocalVar(node.Id.IdName) is not null ||
                    local.TryGetCapturedLocal(node.Id.IdName, out _) &&
                    local.LocalDelegateTypes.ContainsKey(node.Id.IdName)))
                {
                    var declared = candidates.First(candidate =>
                    {
                        try
                        {
                            ValidateNamedArguments(node, candidate);
                            return true;
                        }
                        catch
                        {
                            return false;
                        }
                    });

                    var ordered = new List<LangExpression>();
                    for (var index = 0; index < declared.Count; index++)
                    {
                        if (index < node.Ids.Count)
                        {
                            ordered.Add(node.Ids[index]);
                            continue;
                        }

                        var named = node.NamedArgs!.FirstOrDefault(argument =>
                            argument.Name == declared[index].IdName);
                        // params 参数没有默认值：与解释器一致地补一个空数组，
                        // 否则会把 null 当成实参节点传入。
                        if (named is null && declared[index].DefaultValue is null && declared[index].IsParams)
                        {
                            ordered.Add(new ArrayLangValue(new List<LangExpression>(), elementType: null,
                                declared[index].Position));
                            continue;
                        }

                        ordered.Add(named?.Value ?? declared[index].DefaultValue!);
                    }

                    var reordered = new Instance(node.Id, ordered, [], node.Position);
                    reordered.Accept(this);
                    return typeof(object);
                }
            }

            // 已注册全局函数的命名实参：按参数名重排后直接生成原生 IL，
            // 不回退到解释器（回退会把原生集合变成解释器值副本，容量提示等状态随之丢失）。
            if (!hasUserBinding && TryEmitNamedGlobalFunctionCall(node, ilGenerator, local, out var namedGlobalReturnType))
            {
                return namedGlobalReturnType;
            }

            // 类体内裸方法名 + 命名实参（Todo 2063）：按当前正在构建的类解析同类方法，
            // 复用 this.method(命名实参) 的发射（按形参名重排后在类内直接 call/callvirt）。
            // 否则会落到解释器桥接，而桥接的执行管理器里没有类静态方法的绑定，报 NAME_ERROR。
            if (local.InClassEnv is TypeBuilder namedImplicitType &&
                local.TryResolveBuildingMethod(namedImplicitType, node.Id.IdName, node.Ids.Count,
                    node.NamedArgs!.Select(argument => argument.Name).ToArray(), null,
                    out _, out _))
            {
                return DotOperatorILHelper.GenerateInstanceMethodCall(
                    new ThisExpression(node.Position), node, ilGenerator, local, namedImplicitType,
                    new Operation(null, LangTokenType.Dot, null, node.Position));
            }

            EmitInstanceCallViaInterpreter(node, ilGenerator, local);
            return typeof(object);
        }

        // 首先尝试通过全局函数注册器生成 IL 代码
        if (!hasUserBinding && node.TryGenerateGlobalFunctionIl(ilGenerator, local))
        {
            return null;
        }

        if (node.TryEmitLocalDelegateCall(ilGenerator, local))
        {
            return null;
        }

        // 查找匹配的方法
        MethodInfo? matchingMethod = null;
        List<LangId>? funcParams = null;
        string? matchedDelegateKey = null;
        Dictionary<string, ITypeInfo>? inferredTypeArgumentInfos = null;
        // 形参个数匹配、但实参静态类型全部不兼容的候选：泛型也接不住时用它报 TYPE_ERROR。
        (MethodInfo Method, List<LangId>? FuncParams)? pendingOverloadMismatch = null;

        // 首先，尝试通过实际参数类型构建键进行精确匹配
        var actualParamTypes = node.Ids.Select(id => id.Accept(new TypeInferenceVisitor(local))).ToArray();
        var actualParamTypeNames = string.Join("_", actualParamTypes.Select(t => t?.Name ?? "object"));
        var exactDelegateKey = $"{node.Id.IdName}${actualParamTypeNames}";
        // 局部 lambda/委托是词法函数绑定：不能因同名顶层函数已登记在 DelegateVar 中而改调全局函数。
        var isLexicalFunctionBinding = local.LocalDelegateTypes.ContainsKey(node.Id.IdName);

        if (!isLexicalFunctionBinding && local.DelegateVar.TryGetValue(exactDelegateKey, out var exactResult))
        {
            matchingMethod = exactResult;
            local.FuncParameters.TryGetValue(exactDelegateKey, out funcParams);
            matchedDelegateKey = exactDelegateKey;
        }
        else if (!isLexicalFunctionBinding)
        {
            // 精确键未命中时，不再只看参数个数就取第一个候选：同名同参数个数的重载里，
            // 必须按实参静态类型挑最合适的那个。否则 double 实参会落到 int 重载并被截断
            // （解释器/VM 对 double → int 是 TYPE_ERROR，不会隐式转换）。
            // 若当前参数个数组内没有任何类型兼容的候选（例如只有 int/string 专用重载时传 double），
            // 继续尝试需要补默认参数的更多形参版本，仍找不到就交给下方的泛型特化兜底。
            MethodInfo? arityOnlyMethod = null;
            List<LangId>? arityOnlyFuncParams = null;

            for (var paramCount = node.Ids.Count; matchingMethod is null && paramCount <= node.Ids.Count + 10; paramCount++)
            {
                MethodInfo? bestMethod = null;
                string? bestKey = null;
                List<LangId>? bestFuncParams = null;
                var bestScore = -1;

                foreach (var (key, result) in local.DelegateVar)
                {
                    if (!key.StartsWith($"{node.Id.IdName}$", StringComparison.Ordinal))
                        continue;

                    var methodParams = result.GetParameters();
                    if (methodParams.Length != paramCount)
                        continue;

                    local.FuncParameters.TryGetValue(key, out var candidateFuncParams);

                    if (candidateFuncParams is not null && node.Ids.Count <= methodParams.Length)
                    {
                        // 计算必需参数的数量（没有默认值的参数）
                        var requiredParamsCount = candidateFuncParams.Count(t => t.DefaultValue is null);
                        if (node.Ids.Count < requiredParamsCount)
                            continue;
                    }
                    else if (methodParams.Length != node.Ids.Count)
                    {
                        continue;
                    }

                    var score = ScoreOverloadCandidate(result, actualParamTypes);
                    if (score < 0)
                    {
                        // 记住「形参个数匹配但类型不兼容」的候选：若泛型也兜不住，
                        // 用它发与解释器/VM 一致的 TYPE_ERROR。
                        arityOnlyMethod ??= result;
                        arityOnlyFuncParams ??= candidateFuncParams;
                        continue;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestMethod = result;
                        bestKey = key;
                        bestFuncParams = candidateFuncParams;
                    }
                }

                if (bestMethod is not null)
                {
                    matchingMethod = bestMethod;
                    funcParams = bestFuncParams;
                    matchedDelegateKey = bestKey;
                }
            }

            if (matchingMethod is null && arityOnlyMethod is not null)
            {
                // 泛型特化兜底在下方进行；只有泛型也接不住时才在这里报类型错误。
                pendingOverloadMismatch = (arityOnlyMethod, arityOnlyFuncParams);
            }
        }

        if (!isLexicalFunctionBinding && matchingMethod is null && local.GenericFunctions.TryGetValue(node.Id.IdName, out var genericFunc))
        {
            var inferred = GenericMethodSpecializer.InferTypeArgumentsDetailed(genericFunc, node.Ids, local);

            if (inferred != null)
            {
                inferredTypeArgumentInfos = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
                foreach (var (name, sourceName) in inferred.SourceNames)
                {
                    inferredTypeArgumentInfos[name] = new PrimitiveTypeInfo(sourceName);
                }

                // 创建特化版本
                matchingMethod = GenericMethodSpecializer.CreateSpecialization(
                    genericFunc, inferred.Types, local, inferred.SourceNames);
                // 使用函数定义的 Ids 作为参数信息
                funcParams = genericFunc.Ids;
                matchedDelegateKey = GenericMethodSpecializer.BuildSpecializationKey(
                    node.Id.IdName,
                    genericFunc.GenericParameters!.Select(p =>
                        inferred.SourceNames.TryGetValue(p.Name, out var sourceName)
                            ? sourceName
                            : inferred.Types[p.Name].Name));
            }
        }

        // 泛型兜底也没接住，而存在「形参个数匹配、类型不兼容」的重载：与解释器/VM 一致，
        // 发运行期 TYPE_ERROR（例如只有 int 专用重载时传 double），不再生成截断调用。
        if (matchingMethod is null && pendingOverloadMismatch is { } overloadMismatch)
        {
            if (TryEmitArgumentTypeMismatch(node, overloadMismatch.Method.GetParameters(),
                    overloadMismatch.FuncParams, ilGenerator, local, overloadMismatch.Method.ReturnType, out _))
            {
                return null;
            }
        }

        if (matchingMethod is null)
        {
            // 名字不是委托类型的局部变量、也不是已知函数：可能是静态类型为 object 的
            // 函数值（函数返回值、集合里取出的函数值）。此时按运行期实际委托调用，
            // 不能落到下面的「当类名构造实例」分支（那里找不到类会发 ldnull，
            // 结果静默变成 null）。
            if (local.GetLocalVar(node.Id.IdName) is { } functionLocal)
            {
                if (local.AsyncStateMachineGenerator is not { } sm ||
                    !sm.TryLoadVariable(ilGenerator, node.Id.IdName))
                {
                    local.EmitCheckDeletionFlag(ilGenerator, node.Id.IdName);
                    ilGenerator.Emit(OpCodes.Ldloc, functionLocal);
                }
                else
                {
                    sm.EmitCheckDeletionValid(ilGenerator, node.Id.IdName);
                }

                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 闭包捕获的函数值：lambda 里调用外层变量（如装饰器的 f）时，
            // 从当前闭包环境数组取值，再按函数值动态调用。
            if (local.TryGetCapturedLocal(node.Id.IdName, out var capturedFunction))
            {
                local.EmitLoadCapturedLocalGuarded(ilGenerator, node.Id.IdName, capturedFunction);
                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 函数参数调用（高阶函数）：命名函数的参数记录在 ArgumentIndices 里，
            // 不在 LocalVar；直接 ldarg 后按函数值动态调用。
            if (local.ArgumentIndices.TryGetValue(node.Id.IdName, out var parameterIndex))
            {
                local.EmitCheckDeletionFlag(ilGenerator, node.Id.IdName);
                ilGenerator.Emit(OpCodes.Ldarg, parameterIndex);
                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 异步状态机内部定义的局部函数值（如嵌套 async lambda）存储在状态机字段中
            if (local.AsyncStateMachineGenerator is not null &&
                local.AsyncStateMachineGenerator.TryLoadVariable(ilGenerator, node.Id.IdName))
            {
                local.AsyncStateMachineGenerator.EmitCheckDeletionValid(ilGenerator, node.Id.IdName);

                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 顶层全局槽位保存的函数值（如顶层 lambda 在具名函数内被调用）
            if (local.Globals is { } globalSlots && globalSlots.IsSlotScoped(node.Id.IdName))
            {
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                    ilGenerator, local, globalSlots.ResolveSlotName(node.Id.IdName),
                    globalSlots.GetScopedType(node.Id.IdName));
                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 类方法体内的裸实例方法调用（隐式 this，Todo 1598）：解释器/VM 在无同名
            // 全局或局部绑定时按实例方法解析；IL 此前落到下方的类构造分支，报
            // NAME_ERROR。复用 this.method() 的实例调用发射，运行期按实际类型分派。
            // 命名实参的裸调用在上方命名实参分支里已按同类方法重排（Todo 2063）。
            if (local.InClassEnv is TypeBuilder implicitThisType &&
                local.TryResolveBuildingMethod(implicitThisType, node.Id.IdName, node.Ids.Count,
                    null,
                    node.Ids.Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                        .ToArray(),
                    out _, out _))
            {
                var implicitReturnType = DotOperatorILHelper.GenerateInstanceMethodCall(
                    new ThisExpression(node.Position), node, ilGenerator, local, implicitThisType,
                    new Operation(null, LangTokenType.Dot, null, node.Position));
                // 语言层 void 是 VoidLangValue 单例：CLR 方法返回 void 时调用点要补压该单例，
                // 与显式 this.method() 的发射保持一致，避免语句丢弃 Pop 空栈。
                if (implicitReturnType == typeof(void))
                {
                    EmitVoidValueInstance(ilGenerator);
                    return typeof(VoidLangValue);
                }

                return implicitReturnType;
            }

            var classType = local.ClassVar.GetValueOrDefault(node.Id.IdName);
            if (classType is null)
            {
                // 如果找不到类类型，可能是因为类还在编译中
                // 检查是否有对应的TypeBuilder
                if (local.InClassEnv?.Name == node.Id.IdName && local.InClassEnv is TypeBuilder builder)
                {
                    classType = builder;
                }
                else
                {
                    // 在当前编译上下文中查找未完成的类型
                    foreach (var kv in local.ClassVar)
                    {
                        if (kv.Key == node.Id.IdName && kv.Value is TypeBuilder)
                        {
                            classType = kv.Value;
                            break;
                        }
                    }

                    if (classType is null)
                    {
                        // 泛型类没有带类型参数时，IL 模式不做「由构造函数实参推断」，
                        // 此前会静默发 ldnull，随后调用实例方法变成 NRE。这里明确报错。
                        if (local.GenericClasses.TryGetValue(node.Id.IdName, out var genericTypeTemplate))
                        {
                            // 由构造函数实参推断类型参数：按 init 的形参注解与实参静态类型匹配。
                            // 全部泛型参数都能推断出来时才特化；否则仍要求显式书写。
                            var initTemplate = genericTypeTemplate.Variates
                                .Select(pair => pair.Value)
                                .OfType<FuncLangValue>()
                                .FirstOrDefault(func => func.Id?.IdName == "init");

                            var argumentTypes = node.Ids
                                .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                                .ToList();

                            var inferredMapping = initTemplate?.Ids is { } initParameters
                                ? GenericMethodSpecializer.InferTypeArgumentsFromAnnotations(
                                    initParameters.Select(parameter => parameter.AssumptionType).ToList(), argumentTypes)
                                : null;

                            if (inferredMapping is not null &&
                                genericTypeTemplate.GenericParameters is { } genericParameters &&
                                genericParameters.All(parameter => inferredMapping.ContainsKey(parameter.Name)))
                            {
                                var typeArgumentNames = genericParameters
                                    .Select(parameter => ToLanguageTypeName(inferredMapping[parameter.Name]))
                                    .ToList();

                                var instantiation = new GenericInstanceExpression(
                                    node.Id, typeArgumentNames, node.Ids.ToList(), node.Position);
                                instantiation.HandleGenericClassInstantiation(ilGenerator, local, node.Id.IdName);
                                return null;
                            }

                            throw new CompilerException(
                                $"IL 模式无法从构造函数实参推断泛型类 '{node.Id.IdName}' 的类型参数；" +
                                $"请显式写成 {node.Id.IdName}<int>(...)",
                                node.Position);
                        }

                        // 编译期无法直接解析（相互递归的后定义函数、命名实参、params 变参、
                        // 或真正未定义的函数）：重建 Instance 交给解释器执行。
                        EmitInstanceCallViaInterpreter(node, ilGenerator, local);
                        return typeof(object);
                    }
                }
            }

            if (node.Ids.Any(argument => argument is SpreadElementExpression) &&
                (node.Initializers is null || node.Initializers.Count == 0) &&
                DotOperatorILHelper.TryEmitSpreadConstructorCall(classType, node, ilGenerator, local, node.Position))
            {
                return null;
            }

            // 获取默认构造函数
            ConstructorInfo? constructorInfo = null;
            if (classType is TypeBuilder)
            {
                if (local.CurrentConstructorBuilder != null && local.InClassEnv == classType)
                {
                    // 如果是在当前正在编译的类中，使用ConstructorBuilder
                    constructorInfo = local.CurrentConstructorBuilder;
                }
                else
                {
                    constructorInfo = classType.GetConstructor(Type.EmptyTypes);
                }
            }
            else
            {
                constructorInfo = classType.GetConstructor(Type.EmptyTypes);
            }

            if (constructorInfo is not null)
            {
                ilGenerator.Emit(OpCodes.Newobj, constructorInfo);
            }

            var localA = ilGenerator.DeclareLocal(classType);
            ilGenerator.Emit(OpCodes.Stloc, localA);
            var isBusinessInstance = BusinessErrorRuntime.TryGetInfo(classType, out _);
            if (isBusinessInstance)
            {
                EmitBusinessBindInstance(localA);
            }

            var initCandidates = CollectDeclaredInitCandidates(classType, local);
            MethodInfo? initFunc = null;
            InitCallBinding? initBinding = null;
            if (initCandidates.Count > 0)
            {
                initBinding = BindInitArguments(node, initCandidates);
                initFunc = initBinding.Method;
            }

            if (initFunc is not null)
            {
                var initArgLocals = new LocalBuilder[initBinding!.Arguments.Length];
                for (var i = 0; i < initBinding.Arguments.Length; i++)
                {
                    var argument = initBinding.Arguments[i];
                    var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    argument.Accept(this);
                    IlTypeCoercion.Emit(ilGenerator, argumentType, initBinding.ParameterTypes[i]);
                    initArgLocals[i] = ilGenerator.DeclareLocal(initBinding.ParameterTypes[i]);
                    ilGenerator.Emit(OpCodes.Stloc, initArgLocals[i]);
                }

                ilGenerator.Emit(OpCodes.Ldloc, localA);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                        nameof(Old8Lang.Execution.PropertyInitGuard.Begin))!);
                ilGenerator.Emit(OpCodes.Ldloc, localA);
                foreach (var argLocal in initArgLocals)
                    ilGenerator.Emit(OpCodes.Ldloc, argLocal);
                ilGenerator.Emit(OpCodes.Callvirt, initFunc);
                if (initFunc.ReturnType != typeof(void))
                    ilGenerator.Emit(OpCodes.Pop);
                ilGenerator.Emit(OpCodes.Ldloc, localA);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                        nameof(Old8Lang.Execution.PropertyInitGuard.End))!);
                if (isBusinessInstance)
                {
                    EmitBusinessEnsureInitialized(localA, node.Position);
                }
            }
            else if (isBusinessInstance)
            {
                EmitBusinessDefaultInitialization(localA, node.Ids,
                    node.NamedArgs ?? new List<NamedArgument>(), node.Position);
            }

            if (node.Initializers is { Count: > 0 })
            {
                foreach (var member in node.Initializers)
                {
                    var setter = DotOperatorILHelper.FindSyntheticPropertyAccessor(
                        classType, member.Name, isWrite: true, local, out _);
                    if (setter is not null)
                        DotOperatorILHelper.EnsureSyntheticAccessorAccessible(
                            setter, classType, local, member.Name, member.Position);
                    ilGenerator.Emit(OpCodes.Ldloc, localA);
                    ilGenerator.Emit(OpCodes.Ldstr, member.Name);
                    member.Value.Accept(this);
                    var memberValueType = member.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (memberValueType.IsValueType)
                        ilGenerator.Emit(OpCodes.Box, memberValueType);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                            nameof(Old8Lang.Execution.ObjectInitializerRuntime.SetMemberGuarded))!);
                }
            }
            ilGenerator.Emit(OpCodes.Ldloc, localA);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                    nameof(Old8Lang.Execution.ObjectInitializerRuntime.ValidateRequired))!);
            ilGenerator.Emit(OpCodes.Pop);

            // 加载对象实例作为返回值
            ilGenerator.Emit(OpCodes.Ldloc, localA);
            return null;
        }

        // 处理所有类型的方法调用，包括DynamicMethod和MethodBuilder
        var matchingParams = matchingMethod.GetParameters();

        // 静态已知的参数类型不匹配：不能直接把 int/string 等不同栈类型 call 进委托，
        // 那会生成无效 IL。改为发运行期 TypeError（与解释器/VM 的 TYPE_ERROR 一致）。
        if (TryEmitArgumentTypeMismatch(node, matchingParams, funcParams, ilGenerator, local,
                matchingMethod.ReturnType, out var mismatchReturnType))
        {
            return mismatchReturnType == typeof(void) ? null : mismatchReturnType;
        }

        // 类方法体是动态程序集模块里的 MethodBuilder，ILGenerator 无法为另一个模块的
        // DynamicMethod（例如类方法体内声明的泛型嵌套函数特化）导入 Call 令牌，会抛
        // "Unable to import a global method or field from a different module"。
        // 与闭包路径一致：先在栈底放一个该签名的委托，实参照常加载，最后 Callvirt Invoke。
        // 闭包/lambda 体本身是 DynamicMethod（IsInDynamicMethod），不需要也不应走这里；
        // 异步状态机有自己的委托注册表路径。
        LocalBuilder? moduleBridgeDelegate = null;
        MethodInfo? moduleBridgeInvoke = null;
        if (matchingMethod is DynamicMethod &&
            local.GenericSpecializations.Values.Any(method => ReferenceEquals(method, matchingMethod)) &&
            local.InClassEnv is not null &&
            !local.IsInDynamicMethod &&
            local.AsyncStateMachineGenerator is null)
        {
            var bridgeSignature = matchingParams
                .Select(parameter => parameter.ParameterType)
                .Concat([matchingMethod.ReturnType])
                .ToArray();
            if (bridgeSignature.Length <= 17 &&
                !bridgeSignature.Any(static type => type.IsByRef || type.IsPointer))
            {
                var bridgeDelegateType = System.Linq.Expressions.Expression.GetDelegateType(bridgeSignature);
                // 委托实例在编译期登记到注册表，生成代码只嵌 id：ModuleBuilder 里的 IL
                // 引用不了 DynamicMethod 的 ldftn 令牌，但可以正常引用注册表的静态方法。
                var bridgeId = CompiledDelegateRegistry.RegisterFunctionValue(matchingMethod);
                moduleBridgeDelegate = ilGenerator.DeclareLocal(bridgeDelegateType);
                ilGenerator.Emit(OpCodes.Ldc_I4, bridgeId);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.Get))!);
                ilGenerator.Emit(OpCodes.Castclass, bridgeDelegateType);
                ilGenerator.Emit(OpCodes.Stloc, moduleBridgeDelegate);
                ilGenerator.Emit(OpCodes.Ldloc, moduleBridgeDelegate);
                moduleBridgeInvoke = bridgeDelegateType.GetMethod("Invoke");
            }
        }

        // 检查是否有 params 参数
        int paramsIndex = -1;
        if (funcParams is not null)
        {
            for (int i = 0; i < funcParams.Count; i++)
            {
                if (funcParams[i].IsParams)
                {
                    paramsIndex = i;
                    break;
                }
            }
        }

        // 如果有 params 参数，需要特殊处理
        if (paramsIndex >= 0)
        {
            // 加载 params 之前的普通参数
            for (var i = 0; i < paramsIndex; i++)
            {
                if (i < node.Ids.Count)
                {
                    var id = node.Ids[i];
                    id.Accept(this);

                    // 参数类型匹配和转换
                    if (i < matchingParams.Length)
                    {
                        var paramType = matchingParams[i].ParameterType;
                        var idType = id.Accept(new TypeInferenceVisitor(local));
                        node.LoadParameterWithConversion(ilGenerator, local, id, idType, paramType);
                    }
                }
            }

            // 处理 params 参数：创建数组
            var paramsParam = matchingParams[paramsIndex];
            var arrayElementType = paramsParam.ParameterType.GetElementType()!;
            var paramsArgsCount = Math.Max(0, node.Ids.Count - paramsIndex);

            // 创建数组：ldc.i4 <count>; newarr <elementType>
            ilGenerator.Emit(OpCodes.Ldc_I4, paramsArgsCount);
            ilGenerator.Emit(OpCodes.Newarr, arrayElementType);

            // 填充数组元素
            for (var i = 0; i < paramsArgsCount; i++)
            {
                var argIndex = paramsIndex + i;
                var id = node.Ids[argIndex];

                // dup 数组引用
                ilGenerator.Emit(OpCodes.Dup);
                // 加载索引
                ilGenerator.Emit(OpCodes.Ldc_I4, i);
                // 加载参数值
                id.Accept(this);

                // 类型转换
                var idType = id.Accept(new TypeInferenceVisitor(local));
                if (idType is not null && arrayElementType != idType)
                {
                    if (arrayElementType == typeof(object) && idType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, idType);
                    }
                    else if (arrayElementType == typeof(int) && idType == typeof(double))
                    {
                        ilGenerator.Emit(OpCodes.Call, typeof(Convert).GetMethod("ToInt32", [typeof(double)])!);
                    }
                    else if (arrayElementType == typeof(double) && idType == typeof(int))
                    {
                        ilGenerator.Emit(OpCodes.Conv_R8);
                    }
                }

                // 存储到数组：stelem <elementType>
                if (arrayElementType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Stelem_Ref);
                }
                else if (arrayElementType == typeof(int))
                {
                    ilGenerator.Emit(OpCodes.Stelem_I4);
                }
                else if (arrayElementType == typeof(double))
                {
                    ilGenerator.Emit(OpCodes.Stelem_R8);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Stelem, arrayElementType);
                }
            }
            // 此时栈顶是填充好的数组，作为 params 参数传递
        }
        else
        {
            // 没有 params 参数，使用原有逻辑
            // 加载实际传递的参数（若实参为 Lambda 且形参为具体委托类型，启用反向参数类型推断）
            for (var i = 0; i < node.Ids.Count; i++)
            {
                var id = node.Ids[i];
                Type[]? expectedLambdaParams = null;
                IReadOnlyList<ITypeInfo?>? expectedLambdaParamTypeInfos = null;
                if ((id is FuncLangValue or LambdaExpression) && i < matchingParams.Length)
                {
                    var targetParamType = matchingParams[i].ParameterType;
                    if (typeof(Delegate).IsAssignableFrom(targetParamType) && targetParamType != typeof(Delegate))
                    {
                        var invokeMethod = targetParamType.GetMethod("Invoke");
                        if (invokeMethod != null)
                        {
                            expectedLambdaParams = invokeMethod.GetParameters().Select(p => p.ParameterType).ToArray();
                        }
                    }
                }

                if ((id is FuncLangValue or LambdaExpression) && i < funcParams?.Count)
                {
                    var resolvedParameterTypes = GenericTypeInference.ResolveFunctionParameterTypes(
                        funcParams[i].AssumptionType, inferredTypeArgumentInfos);
                    if (resolvedParameterTypes is not null)
                    {
                        expectedLambdaParamTypeInfos = resolvedParameterTypes
                            .Select(typeName => (ITypeInfo?)new PrimitiveTypeInfo(typeName))
                            .ToList();
                    }
                }

                if (expectedLambdaParams != null)
                {
                    local.ExpectedLambdaParamTypes.Push(expectedLambdaParams);
                }
                if (expectedLambdaParamTypeInfos != null)
                {
                    local.ExpectedLambdaParamTypeInfos.Push(expectedLambdaParamTypeInfos);
                }

                try
                {
                    id.Accept(this);
                }
                finally
                {
                    if (expectedLambdaParamTypeInfos != null)
                    {
                        local.ExpectedLambdaParamTypeInfos.Pop();
                    }
                    if (expectedLambdaParams != null)
                    {
                        local.ExpectedLambdaParamTypes.Pop();
                    }
                }

                // 确保参数类型匹配
                if (i < matchingParams.Length)
                {
                    var paramType = matchingParams[i].ParameterType;
                    var idType = id.Accept(new TypeInferenceVisitor(local));
                    node.LoadParameterWithConversion(ilGenerator, local, id, idType, paramType);
                }
            }
        }

        // 如果有默认参数需要补充
        if (funcParams is not null && node.Ids.Count < matchingParams.Length)
        {
            // 补充默认参数值
            for (var i = node.Ids.Count; i < funcParams.Count; i++)
            {
                var param = funcParams[i];
                if (param.DefaultValue is not null)
                {
                    // 加载默认参数值
                    param.DefaultValue.Accept(this);

                    // 确保类型匹配
                    var paramType = matchingParams[i].ParameterType;
                    var defaultType = param.DefaultValue.Accept(new TypeInferenceVisitor(local));

                    // 使用LocalManager的ValidateType方法验证默认参数类型
                    if (defaultType is not null)
                    {
                        local.ValidateType(paramType, defaultType, param.Position);
                    }

                    // 处理必要的类型转换
                    if (defaultType is not null && paramType != defaultType)
                    {
                        if (paramType == typeof(object) && defaultType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, defaultType);
                        }
                        else if (paramType == typeof(int) && defaultType == typeof(double))
                        {
                            ilGenerator.Emit(OpCodes.Call, typeof(Convert).GetMethod("ToInt32", [typeof(double)])!);
                        }
                        else if (paramType == typeof(double) && defaultType == typeof(int))
                        {
                            ilGenerator.Emit(OpCodes.Conv_R8);
                        }
                    }
                }
            }
        }

        // 调用方法：根据方法类型采用不同的调用方式
        if (matchingMethod is DynamicMethod dynamicMethod)
        {
            if (moduleBridgeInvoke is not null && moduleBridgeDelegate is not null)
            {
                // 类方法体（MethodBuilder，属于动态程序集模块）不能直接用 Call 引用
                // 另一个模块里的 DynamicMethod（如泛型特化）：改为经局部委托 Invoke。
                // 委托实例已在加载实参之前压入栈，这里直接按签名调用。
                ilGenerator.Emit(OpCodes.Callvirt, moduleBridgeInvoke);
                EmitVoidValueIfMethodReturnsVoid(ilGenerator, matchingMethod);
            }
            else if (local.AsyncStateMachineGenerator != null && matchedDelegateKey is not null)
            {
                var parameterTypes = matchingParams.Select(p => p.ParameterType).ToArray();
                var argLocals = new LocalBuilder[parameterTypes.Length];
                for (int i = parameterTypes.Length - 1; i >= 0; i--)
                {
                    argLocals[i] = ilGenerator.DeclareLocal(parameterTypes[i]);
                    ilGenerator.Emit(OpCodes.Stloc, argLocals[i]);
                }

                var argsArrayLocal = ilGenerator.DeclareLocal(typeof(object[]));
                ilGenerator.Emit(OpCodes.Ldc_I4, parameterTypes.Length);
                ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                ilGenerator.Emit(OpCodes.Stloc, argsArrayLocal);

                for (int i = 0; i < parameterTypes.Length; i++)
                {
                    ilGenerator.Emit(OpCodes.Ldloc, argsArrayLocal);
                    ilGenerator.Emit(OpCodes.Ldc_I4, i);
                    ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                    if (parameterTypes[i].IsValueType) ilGenerator.Emit(OpCodes.Box, parameterTypes[i]);
                    ilGenerator.Emit(OpCodes.Stelem_Ref);
                }

                if (local.CompilationSession is CompilationSession session)
                {
                    session.EmitInvokeAsyncDelegate(ilGenerator, matchedDelegateKey, dynamicMethod, argsArrayLocal);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldstr, matchedDelegateKey);
                    ilGenerator.Emit(OpCodes.Ldloc, argsArrayLocal);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.Invoke))!);
                }

                var returnType = matchingMethod.ReturnType;
                if (returnType == typeof(void))
                {
                    // 语言层 void 是 VoidLangValue 单例（与解释器/VM 一致），不是“没有值”：
                    // 调用点在栈上仍要留下一个可比较、可赋值、可被语句丢弃的值。
                    ilGenerator.Emit(OpCodes.Pop);
                    EmitVoidValueInstance(ilGenerator);
                }
                else if (returnType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
                }
                else if (returnType != typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Castclass, returnType);
                }
            }
            else
            {
                ilGenerator.Emit(OpCodes.Call, dynamicMethod);
                EmitVoidValueIfMethodReturnsVoid(ilGenerator, matchingMethod);
            }
        }
        else
        {
            // 对于普通方法，使用Call指令直接调用
            ilGenerator.Emit(OpCodes.Call, matchingMethod);
            EmitVoidValueIfMethodReturnsVoid(ilGenerator, matchingMethod);
        }
    
    
        return null;
    }


    private static Type InferGenericSpreadArgumentType(LangExpression argument, LocalManager local)
    {
        if (argument is SpreadElementExpression spread)
        {
            argument = spread.Expression;
            IReadOnlyList<LangExpression>? elements = argument switch
            {
                ArrayLiteralExpression array => array.Elements,
                ListLiteralExpression list => list.Elements,
                ArrayLangValue array => array.Values,
                ListLangValue list => list.Value,
                _ => null
            };
            if (elements is { Count: > 0 })
            {
                Type? common = null;
                foreach (var element in elements)
                {
                    var elementType = element.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (common is null)
                        common = elementType;
                    else
                    {
                        common = TypeUnifier.FindCommonType(common, elementType);
                        if (common == typeof(object))
                            break;
                    }
                }
                return common ?? typeof(object);
            }

            var collectionType = argument.Accept(new TypeInferenceVisitor(local));
            if (collectionType is { IsArray: true })
                return collectionType.GetElementType() ?? typeof(object);
            return typeof(object);
        }

        return argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
    }

    private void EmitGenericSpreadCall(IReadOnlyList<LangExpression> arguments, IReadOnlyList<NamedArgument>? namedArgs,
        SourcePosition position, string funcName, Dictionary<string, Type> typeMapping)
    {
        var genericFunc = local.GenericFunctions[funcName];
        var specializedMethod = GenericMethodSpecializer.CreateSpecialization(genericFunc, typeMapping, local);
        var parameterIds = genericFunc.Ids ?? [];
        var methodParameters = specializedMethod.GetParameters();
        if (methodParameters.Length != parameterIds.Count)
        {
            throw new InvalidOperationError(position,
                $"泛型函数 '{funcName}' 特化后的形参与声明不一致");
        }

        var parameterTypes = methodParameters.Select(parameter => parameter.ParameterType).ToArray();
        var parameterNames = parameterIds.Select(parameter => parameter.IdName).ToArray();
        var paramsIndex = parameterIds.FindIndex(parameter => parameter.IsParams);
        var hasDefault = new bool[parameterIds.Count];
        var defaults = new object?[parameterIds.Count];
        for (var i = 0; i < parameterIds.Count; i++)
        {
            if (parameterIds[i].IsParams)
                continue;
            if (parameterIds[i].DefaultValue is null)
                continue;
            if (!TryEvaluateSpreadDefault(parameterIds[i].DefaultValue!, out var value))
            {
                throw new InvalidOperationError(parameterIds[i].Position,
                    $"IL 模式实参展开暂不支持非常量默认参数 '{parameterIds[i].IdName}'");
            }
            hasDefault[i] = true;
            defaults[i] = value;
        }

        var candidate = new IlSpreadCallRuntime.Candidate(
            funcName, specializedMethod, parameterTypes, parameterNames, hasDefault, defaults, paramsIndex);

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(CallSpreadRuntime).GetMethod(nameof(CallSpreadRuntime.AddArgument))!;
        foreach (var argument in arguments)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var named = namedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, named.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);

        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, named.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < named.Count; i++)
        {
            var namedArg = named[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, namedArg.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitBoxedArgument(namedArg.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet([candidate]);
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.Invoke))!);

        var returnType = specializedMethod.ReturnType;
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            EmitVoidValueInstance(ilGenerator);
        }
        else if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
    }

    private static List<IlSpreadCallRuntime.Candidate> BuildSpreadCandidates(string name, LocalManager local)
    {
        var candidates = new List<IlSpreadCallRuntime.Candidate>();
        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (key != name && !key.StartsWith($"{name}$", StringComparison.Ordinal))
                continue;
            if (!local.DelegateVar.TryGetValue(key, out var method))
                continue;

            var methodParameters = method.GetParameters();
            if (methodParameters.Length != parameters.Count)
                continue;

            var parameterTypes = methodParameters.Select(parameter => parameter.ParameterType).ToArray();
            var parameterNames = parameters.Select(parameter => parameter.IdName).ToArray();
            var paramsIndex = parameters.FindIndex(parameter => parameter.IsParams);
            var hasDefault = new bool[parameters.Count];
            var defaults = new object?[parameters.Count];

            for (var i = 0; i < parameters.Count; i++)
            {
                if (parameters[i].IsParams)
                    continue;
                if (parameters[i].DefaultValue is null)
                    continue;
                if (!TryEvaluateSpreadDefault(parameters[i].DefaultValue!, out var value))
                {
                    throw new InvalidOperationError(parameters[i].Position,
                        $"IL 模式实参展开暂不支持非常量默认参数 '{parameters[i].IdName}'");
                }
                hasDefault[i] = true;
                defaults[i] = value;
            }

            candidates.Add(new IlSpreadCallRuntime.Candidate(
                name, method, parameterTypes, parameterNames, hasDefault, defaults, paramsIndex));
        }

        return candidates;
    }

    internal static bool TryEvaluateSpreadDefault(LangExpression expression, out object? value)
    {
        switch (expression)
        {
            case IntLangValue intValue:
                value = intValue.Value;
                return true;
            case DoubleLangValue doubleValue:
                value = doubleValue.Value;
                return true;
            case StringLangValue stringValue:
                value = stringValue.Value;
                return true;
            case BoolLangValue boolValue:
                value = boolValue.Value;
                return true;
            case NullLangValue:
                value = null;
                return true;
            case CharLangValue charValue:
                value = charValue.Value;
                return true;
            case Old8Lang.Syntax.ILiteralSyntax literal:
                value = literal.LiteralValue;
                return true;
            default:
                value = null;
                return false;
        }
    }

    private void EmitSpreadFunctionCall(Instance node, List<IlSpreadCallRuntime.Candidate> candidates,
        ILGenerator ilGenerator, LocalManager local)
    {
        var position = node.Position;

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(CallSpreadRuntime).GetMethod(nameof(CallSpreadRuntime.AddArgument))!;
        foreach (var argument in node.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var namedArgs = node.NamedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);

        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < namedArgs.Count; i++)
        {
            var named = namedArgs[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, named.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitBoxedArgument(named.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet(candidates.ToArray());
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.Invoke))!);

        var returnTypes = candidates.Select(candidate => candidate.ReturnType).Distinct().ToArray();
        var returnType = returnTypes.Length == 1 ? returnTypes[0] : typeof(object);
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            EmitVoidValueInstance(ilGenerator);
        }
        else if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
    }

    internal static void EmitVoidValueIfMethodReturnsVoid(ILGenerator ilGenerator, MethodInfo method)
    {
        if (method.ReturnType == typeof(void))
        {
            EmitVoidValueInstance(ilGenerator);
        }
    }

    internal static void EmitVoidValueInstance(ILGenerator ilGenerator)
    {
        ilGenerator.Emit(OpCodes.Ldsfld,
            typeof(VoidLangValue).GetField(nameof(VoidLangValue.Instance))!);
    }

    internal static void EmitBoxedArgument(LangExpression argument, ILGenerator ilGenerator, LocalManager local)
    {
        argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argumentType = argument.Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }
    }

    private static Type EmitInvokeFunctionValueCallTyped(
        ILGenerator ilGenerator,
        LocalManager local,
        Instance node)
    {
        EmitInvokeFunctionValueCall(ilGenerator, local, node.Ids);
        if (!new TypeInferenceVisitor(local).TryGetDeclaredFunctionReturnType(node, out var returnType) ||
            returnType == typeof(object) ||
            returnType == typeof(void) ||
            returnType == typeof(VoidLangValue))
        {
            return typeof(object);
        }

        if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }

        return returnType;
    }

    private static void EmitInvokeFunctionValueCall(ILGenerator ilGenerator, LocalManager local, List<LangExpression> args)
    {
        switch (args.Count)
        {
            case 0:
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue0))!);
                return;
            case 1:
                EmitBoxedArgument(args[0], ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue1))!);
                return;
            case 2:
                EmitBoxedArgument(args[0], ilGenerator, local);
                EmitBoxedArgument(args[1], ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue2))!);
                return;
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, args.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < args.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            EmitBoxedArgument(args[index], ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue))!);
    }

    public object? VisitLangListItem(LangListItem node)
    {
        if (node.IsSafe)
        {
            EmitSafeListItem(node);
            return null;
        }

        EmitLangListItemCore(node);
        return null;
    }

    private Type EmitLangListItemCore(LangListItem node)
    {

        var listType = node.ListId.Accept(new TypeInferenceVisitor(local));

        if (listType == typeof(string))
        {
            // 处理字符串索引访问。负索引由 IlIndexHelper 归一化（-1 表示最后一个字符）。
            node.ListId.Accept(this); // 加载字符串
            node.EmitIntIndex(ilGenerator, local); // 加载索引
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetStringChar))!);
            return typeof(char);
        }
        else if (listType!.IsGenericType && listType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            // 处理Dictionary<TKey, TValue>类型的字典索引访问
            node.ListId.Accept(this); // 加载字典
            node.Key.Accept(this); // 加载键

            // 获取字典的泛型参数
            var genericArgs = listType.GetGenericArguments();
            var dictKeyType = genericArgs[0];

            // 确保键类型匹配
            var keyType = node.Key.Accept(new TypeInferenceVisitor(local));
            if (keyType != dictKeyType)
            {
                if (dictKeyType.IsValueType && !keyType!.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, dictKeyType);
                }
                else if (!dictKeyType.IsValueType && keyType!.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, keyType);
                }
            }

            // 原生字典读取：缺失键要抛语言 KEY_ERROR（而不是 CLR KeyNotFoundException）。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDictionaryItem))!);
            var dictValueType = genericArgs[1];
            if (dictValueType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, dictValueType);
                return dictValueType;
            }

            return typeof(object);
        }
        else if (listType == typeof(Dictionary<string, object>))
        {
            // 处理Dictionary<string, object>类型的字典索引访问
            node.ListId.Accept(this); // 加载字典

            // 处理键
            if (node.Key is StringLangValue stringKey)
            {
                // 键是字符串字面量，直接加载字符串值
                ilGenerator.Emit(OpCodes.Ldstr, stringKey.Value);
            }
            else
            {
                // 键不是字符串字面量，加载并转换为字符串
                node.Key.Accept(this);
                var keyType = node.Key.Accept(new TypeInferenceVisitor(local));
                if (keyType != typeof(string))
                {
                    // 如果键不是字符串类型，转换为字符串
                    ilGenerator.Emit(OpCodes.Call, typeof(Convert).GetMethod("ToString", [typeof(object)])!);
                }
            }

            // 原生字典读取：缺失键统一抛语言 KEY_ERROR。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDictionaryItem))!);
            return typeof(object);
        }
        else if (listType.IsArray)
        {
            // 处理数组索引访问（负索引 -1 表示最后一个元素）
            node.ListId.Accept(this); // 加载数组
            node.EmitIntIndex(ilGenerator, local); // 加载索引
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetArrayItem))!);
            var arrayElementType = listType.GetElementType() ?? typeof(object);
            if (arrayElementType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, arrayElementType);
            }
            else if (arrayElementType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, arrayElementType);
            }

            return arrayElementType;
        }
        else if (listType.IsGenericType && listType.GetGenericTypeDefinition() == typeof(List<>))
        {
            // 处理List<T>索引访问。索引器经非泛型 IList 调用，负索引由 IlIndexHelper 归一化，
            // 避免 List<int> / List<object> 的泛型实例与静态类型不一致时解析错误。
            node.ListId.Accept(this); // 加载List
            node.EmitIntIndex(ilGenerator, local); // 加载索引
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetListItem))!);

            var elementType = listType.GetGenericArguments()[0];
            if (elementType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, elementType);
            }
            else if (elementType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, elementType);
            }

            return elementType;
        }
        else if (listType.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // ValueTuple 索引访问
            node.ListId.Accept(this);

            if (node.Key is ILiteralSyntax { Kind: LiteralKind.Int, LiteralValue: int intLiteral })
            {
                // 常量索引：编译期能确认下标范围。范围内优化为字段访问；
                // 越界时改为运行期发越界检查，抛可被 try/catch 捕获的 INDEX_ERROR，
                // 而不是在编译期抛宿主 InvalidOperationException。
                var tupleLength = Old8Lang.Compiler.CodeGeneration.IlIndexHelper.GetValueTupleLength(listType);
                var normalized = intLiteral < 0 ? intLiteral + tupleLength : intLiteral;
                if (normalized >= 0 && normalized < tupleLength)
                {
                    Old8Lang.AST.Expression.OperationHelpers.DotOperatorILHelper.GenerateValueTupleItemAccess(
                        ilGenerator, listType, normalized);
                    return node.GetValueTupleElementType(listType, normalized) ?? typeof(object);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Box, listType);
                    ilGenerator.Emit(OpCodes.Ldc_I4, intLiteral);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Compiler.CodeGeneration.IlIndexHelper).GetMethod(
                            nameof(Old8Lang.Compiler.CodeGeneration.IlIndexHelper.GetTupleItem))!);
                    return typeof(object);
                }
            }
            else
            {
                // 变量索引，装箱为 ITuple 并经 IlIndexHelper 归一化下标
                ilGenerator.Emit(OpCodes.Box, listType);
                node.EmitIntIndex(ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetTupleItem))!);
                return typeof(object);
            }
        }
        else if (typeof(ILangList).IsAssignableFrom(listType) && listType != typeof(DictionaryLangValue))
        {
            node.ListId.Accept(this);
            node.EmitIntIndex(ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetObjectItem))!);
            return typeof(object);
        }
        else if (listType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(listType))
        {
            node.ListId.Accept(this);
            node.Key.Accept(this);
            var keyType = node.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (keyType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, keyType);
            }

            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._getitem))!);

            var itemReturnType = TypeInferenceVisitor.ResolveOperatorReturnType(listType, "_getitem", local);
            if (itemReturnType != typeof(object))
            {
                ilGenerator.Emit(itemReturnType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, itemReturnType);
            }

            return itemReturnType;
        }
        else if (listType == typeof(object) || listType == typeof(LangValueType))
        {
            // 静态类型为 object：运行期按字典 / 列表 / 数组 / 元组 / 字符串分派。
            node.ListId.Accept(this);
            node.Key.Accept(this);
            var keyType = node.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (keyType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, keyType);
            }
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDynamicObjectItem))!);
            return typeof(object);
        }
        else if (listType == typeof(DictionaryLangValue))
        {
            // 处理 DictionaryLangValue 类型的索引访问。
            // 键必须在语言值层面传递（Get 的形参是 LangValueType），
            // 结果再还原成原生对象，才能与索引读取的静态类型 object 保持一致；
            // 之前直接把原始 string/int 当作 LangValueType 传入，会生成无效 IL。
            node.ListId.Accept(this); // 加载字典
            IlValueBridge.EmitLoadWrapped(node.Key, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(DictionaryLangValue).GetMethod(nameof(DictionaryLangValue.Get))!);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Unwrap))!);
            return typeof(object);
        }
        else
        {
            throw new InvalidOperationError(node, "不支持的集合类型: " + (listType?.Name ?? "null"));
        }

        return typeof(object);
    
    }

    public object? VisitListComprehension(ListComprehension node)
    {
        // 立即求值并收集为 List<object>（与列表字面量一致：动态列表异构、统一装箱）。
        var listType = typeof(List<object>);
        var listConstructor = listType.GetConstructor(Type.EmptyTypes)!;
        ilGenerator.Emit(OpCodes.Newobj, listConstructor);
        var resultLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, resultLocal);

        EmitComprehensionLevel(node, resultLocal);

        // 推导式整体的值就是收集到的列表
        ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        return null;
    }

    /// <summary>
    /// 列表推导式一层 for 子句的 IL：内联枚举循环 + 条件筛选 + 递归嵌套来源。
    /// 不包 try/finally：推导式可能作为调用实参在非空求值栈上展开，
    /// 而受保护区域入口要求空栈；解释器与 VM 的推导式同样不在投影异常时释放枚举器。
    /// </summary>
    private void EmitComprehensionLevel(ListComprehension level, LocalBuilder resultLocal)
    {
        var iterableType = level.Iterable.Accept(new TypeInferenceVisitor(local));
        var enumerator = ilGenerator.DeclareLocal(typeof(IEnumerator));

        level.Iterable.Accept(this);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod(nameof(IEnumerable.GetEnumerator))!);
        ilGenerator.Emit(OpCodes.Stloc, enumerator);

        var loopStart = ilGenerator.DefineLabel();
        var loopEnd = ilGenerator.DefineLabel();
        var continueLabel = ilGenerator.DefineLabel();

        ilGenerator.MarkLabel(loopStart);
        ilGenerator.Emit(OpCodes.Ldloc, enumerator);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext))!);
        ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

        ilGenerator.Emit(OpCodes.Ldloc, enumerator);
        ilGenerator.Emit(OpCodes.Callvirt,
            typeof(IEnumerator).GetProperty(nameof(IEnumerator.Current))!.GetGetMethod()!);
        EmitComprehensionElementConversion(iterableType);

        var variableName = level.Variable.IdName;
        if (variableName == "_")
        {
            ilGenerator.Emit(OpCodes.Pop);
        }
        else
        {
            EmitDestructuredStore(variableName, typeof(object));
        }

        if (level.Condition is not null)
        {
            level.Condition.Accept(this);
            ilGenerator.Emit(OpCodes.Brfalse, continueLabel);
        }

        if (level.NestedLoops is { Count: > 0 })
        {
            foreach (var nested in level.NestedLoops)
            {
                EmitComprehensionLevel(nested, resultLocal);
            }
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
            level.Expression.Accept(this);
            var expressionType = level.Expression.Accept(new TypeInferenceVisitor(local));
            if (expressionType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, expressionType);
            }

            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod(nameof(List<object>.Add))!);
        }

        ilGenerator.MarkLabel(continueLabel);
        ilGenerator.Emit(OpCodes.Br, loopStart);

        ilGenerator.MarkLabel(loopEnd);
    }

    /// <summary>
    /// 推导式来源元素适配（int 数组/泛型集合经非泛型 Current 装箱后的拆箱回装箱）。
    /// </summary>
    private void EmitComprehensionElementConversion(Type? sourceType)
    {
        if (sourceType is null) return;

        if (sourceType.IsArray && sourceType.GetElementType() == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            ilGenerator.Emit(OpCodes.Box, typeof(int));
        }
        else if (sourceType.IsGenericType && sourceType.GetGenericArguments().Length > 0 &&
                 sourceType.GetGenericArguments()[0] == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            ilGenerator.Emit(OpCodes.Box, typeof(int));
        }
        else if (sourceType == typeof(string))
        {
            // string 的非泛型枚举 Current 得到装箱 char；转成单字符 string 以对齐解释器语义
            ilGenerator.Emit(OpCodes.Callvirt, typeof(object).GetMethod(nameof(ToString))!);
        }
    }

    /// <summary>
    /// 访问惰性推导式节点（IL）：外层来源立即求值，其余回调编译为原生闭包委托。
    /// </summary>
    public object? VisitLazyComprehension(LazyComprehension node)
    {
        var loops = node.Flatten();

        // 1. 外层来源立即求值并暂存
        node.Iterable.Accept(this);
        var outerLocal = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, outerLocal);

        // 2. 每层来源提供者（第 0 层不使用）
        var providersLocal = EmitCallableArray(loops.Count);
        for (var i = 1; i < loops.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, providersLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitLazyCallback(loops[i].Iterable, loops, i);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        // 3. 每层筛选条件
        var conditionsLocal = EmitCallableArray(loops.Count);
        for (var i = 0; i < loops.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, conditionsLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            if (loops[i].Condition is not null)
            {
                EmitLazyCallback(loops[i].Condition!, loops, i + 1);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldnull);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        // 4. 调用 Runtime 工厂；投影最后入栈。
        // 工厂有两个可选参数（调用钩子与来源枚举钩子），IL 调用必须显式压入全部参数：
        // IL 后端使用默认委托调用与默认来源规则，二者都传 null。
        ilGenerator.Emit(OpCodes.Ldloc, outerLocal);
        ilGenerator.Emit(OpCodes.Ldloc, providersLocal);
        ilGenerator.Emit(OpCodes.Ldloc, conditionsLocal);
        EmitLazyCallback(node.Expression, loops, loops.Count);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Call,
            typeof(NativeLazySequenceRuntime).GetMethod(nameof(NativeLazySequenceRuntime.CreateComprehension))!);

        return null;
    }

    /// <summary>
    /// 访问 LazySequenceLangValue 节点（IL 不会把语言值序列当作编译期节点）。
    /// </summary>
    public object? VisitLazySequenceLangValue(LazySequenceLangValue node) =>
        throw new InvalidOperationError(node,
            "IL 模式不支持在编译期使用惰性序列语言值");

    private LocalBuilder EmitCallableArray(int count)
    {
        ilGenerator.Emit(OpCodes.Ldc_I4, count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        var local = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Stloc, local);
        return local;
    }

    /// <summary>
    /// 把表达式编译成带 <paramref name="parameterCount"/> 个循环形参的 lambda 闭包。
    /// 形参依次对应最外层到当前层的循环变量。
    /// </summary>
    private void EmitLazyCallback(
        LangExpression expression,
        List<LazyComprehension> loops,
        int parameterCount)
    {
        var parameters = new List<LangId>(parameterCount);
        for (var i = 0; i < parameterCount; i++)
        {
            parameters.Add(new LangId(loops[i].Variable.IdName));
        }

        var body = new BlockStatement([new ReturnStatement(expression, expression.Position)]);
        var lambda = new LambdaExpression(null, parameters, body, false, expression.Position);
        lambda.Accept(this);
    }

    public object? VisitListLangValue(ListLangValue node)
    {
        if (node.Value.Any(expr => expr is SpreadElementExpression))
            return EmitSpreadCollection(node.Value, asArray: false);

        // IL 模式下统一用 List<object> 表示列表字面量。
        // 之前会按元素推断出 List<int> / List<string>，但 `list` 参数的静态类型是 List<object>，
        // 把 List<int> 传给 List<object> 形参后，索引器/Add 等 callvirt 会按错误的泛型实例解析，
        // 运行期直接 AccessViolation。动态语言的列表本身就是异构的，统一装箱更安全。
        var itemType = typeof(object);

        var listType = typeof(List<>).MakeGenericType(itemType);
        // 创建泛型List实例
        var listConstructor = listType.GetConstructor(Type.EmptyTypes)!;
        ilGenerator.Emit(OpCodes.Newobj, listConstructor);

        // 如果没有元素需要添加，直接返回List实例
        if (node.Value.Count == 0)
        {
            return null;
        }

        // 否则，将List实例存储到局部变量
        var l = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, l);

        // 向List中添加元素
        var addMethod = listType.GetMethod("Add", [itemType])!;
        foreach (var expr in node.Value)
        {
            ilGenerator.Emit(OpCodes.Ldloc, l);
            expr.Accept(this);
            var t = expr.Accept(new TypeInferenceVisitor(local));
            if (t != itemType)
            {
                ilGenerator.Emit(OpCodes.Box, t!);
            }

            ilGenerator.Emit(OpCodes.Callvirt, addMethod); // 调用Add方法
        }

        // 将填充好的List实例加载到堆栈
        ilGenerator.Emit(OpCodes.Ldloc, l);
    
    
        return null;
    }

    public object? VisitMethodOverloadList(MethodOverloadList node)
    {
        // MethodOverloadList 是方法重载列表，不需要生成 IL 代码
        // 避免循环调用 LoadIlValue -> Accept -> VisitMethodOverloadList -> LoadIlValue
        // 方法重载列表通常在函数调用时解析，而不是直接加载
        return null;
    }

    public object? VisitNestedIndexAccess(NestedIndexAccess node)
    {
        if (node.IsSafe)
        {
            EmitSafeNestedIndex(node);
            return null;
        }

        EmitNestedIndexCore(node);
        return null;
    }

    private Type EmitNestedIndexCore(NestedIndexAccess node)
    {

        // 根据基础表达式的输出类型选择适当的索引访问方法
        var baseType = node.BaseExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

        // 特殊处理 ValueTuple 的常量索引访问
        if (baseType.FullName?.StartsWith("System.ValueTuple") == true && node.NestedIndex is ILiteralSyntax { Kind: LiteralKind.Int, LiteralValue: int indexValue })
        {
            var index = indexValue;

            // 只加载基础表达式的结果，不加载索引值
            node.BaseExpression.Accept(this);

            var tupleLength = Old8Lang.Compiler.CodeGeneration.IlIndexHelper.GetValueTupleLength(baseType);
            var normalized = index < 0 ? index + tupleLength : index;
            if (normalized >= 0 && normalized < tupleLength)
            {
                // 使用递归方法加载字段（支持超过 7 个元素）
                node.LoadValueTupleField(ilGenerator, baseType, normalized);
                return node.GetValueTupleElementType(baseType, normalized) ?? typeof(object);
            }
            else
            {
                // 常量下标越界：改为运行期抛可捕获的 INDEX_ERROR
                ilGenerator.Emit(OpCodes.Box, baseType);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Compiler.CodeGeneration.IlIndexHelper).GetMethod(
                        nameof(Old8Lang.Compiler.CodeGeneration.IlIndexHelper.GetTupleItem))!);
                return typeof(object);
            }
        }

        // 对于其他情况，先加载基础表达式的结果和索引值
        node.BaseExpression.Accept(this);
        node.NestedIndex.Accept(this);

        if (baseType == typeof(string))
        {
            // 字符串索引访问
            var getCharMethod = typeof(string).GetMethod("get_Chars", [typeof(int)])!;
            ilGenerator.Emit(OpCodes.Callvirt, getCharMethod);
            return typeof(char);
        }
        else if (baseType.IsArray)
        {
            // 数组索引访问
            var elementType = baseType.GetElementType()!;
            if (elementType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Ldelem, elementType);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldelem_Ref);
            }
            return elementType;
        }
        else if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(List<>))
        {
            // List<T> 索引访问
            var getItemMethod = baseType.GetMethod("get_Item", [typeof(int)])!;
            ilGenerator.Emit(OpCodes.Callvirt, getItemMethod);
            return baseType.GetGenericArguments()[0];
        }
        else if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            // Dictionary<TKey, TValue> 索引访问
            var keyType = baseType.GetGenericArguments()[0];
            var getItemMethod = baseType.GetMethod("get_Item", [keyType])!;
            ilGenerator.Emit(OpCodes.Callvirt, getItemMethod);
            return baseType.GetGenericArguments()[1];
        }
        else if (baseType.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // ValueTuple 索引访问（非常量索引）
            // 使用 ITuple 索引器
            var indexType = node.NestedIndex.Accept(new TypeInferenceVisitor(local));
            if (indexType == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            }

            var indexLocal = ilGenerator.DeclareLocal(typeof(int));
            ilGenerator.Emit(OpCodes.Stloc, indexLocal.LocalIndex);

            // Box Tuple
            ilGenerator.Emit(OpCodes.Box, baseType);

            // Load Index
            ilGenerator.Emit(OpCodes.Ldloc, indexLocal.LocalIndex);

            var indexer = typeof(System.Runtime.CompilerServices.ITuple).GetProperty("Item")!;
            ilGenerator.Emit(OpCodes.Callvirt, indexer.GetGetMethod()!);
            return typeof(object);
        }
        else if (baseType == typeof(object))
        {
            // 动态索引访问
            // 调用 DotOperatorILHelper.GenerateDynamicIndexAccess
            // 该方法假设栈上有 [Left] [Right]，并生成动态分发代码
            // 我们的栈上正好有 BaseIndex 和 NestedIndex 的值

            var indexType = node.NestedIndex.Accept(new TypeInferenceVisitor(local));

            if (indexType != null)
            {
                Old8Lang.AST.Expression.OperationHelpers.DotOperatorILHelper.GenerateDynamicIndexAccess(
                    ilGenerator,
                    indexType
                );
            }
            return typeof(object);
        }
        else
        {
            throw new InvalidOperationError(node, "不支持的嵌套索引访问类型: " + baseType.Name);
        }
    }

    public object? VisitNestedSliceAccess(NestedSliceAccess node)
    {

        // 首先加载基础表达式的结果
        node.BaseExpression.Accept(this);

        // 如果基础表达式不是object类型，需要装箱
        var baseType = node.BaseExpression.Accept(new TypeInferenceVisitor(local));
        if (baseType is not null && baseType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, baseType);
        }

        // 加载切片参数 - start
        node.SliceStart.Accept(this);
        var startType = node.SliceStart.Accept(new TypeInferenceVisitor(local));
        // 转换为int
        if (startType is not null && startType != typeof(int))
        {
            TypeConversion.GenerateTypeConversionIl(ilGenerator, startType, typeof(int), node.SliceStart);
        }

        // 处理结束索引（可能为null）
        if (node.SliceEnd is not null)
        {
            node.SliceEnd.Accept(this);
            var endType = node.SliceEnd.Accept(new TypeInferenceVisitor(local));
            // 转换为int
            if (endType is not null && endType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, endType, typeof(int), node.SliceEnd);
            }
        }
        else
        {
            // 省略结束索引：占位 0，由运行时按步长方向补默认值（反向切片为 -1）
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
        }

        // 处理步长（可能为null）
        if (node.SliceStep is not null)
        {
            node.SliceStep.Accept(this);
            var stepType = node.SliceStep.Accept(new TypeInferenceVisitor(local));
            // 转换为int
            if (stepType is not null && stepType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, stepType, typeof(int), node.SliceStep);
            }
        }
        else
        {
            // 如果没有指定步长，默认为1
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(node.SliceEnd is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

        // 调用CollectionHelper.Slice方法
        var sliceMethod = typeof(CollectionHelper).GetMethod(
            nameof(CollectionHelper.Slice),
            [typeof(object), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool)]);

        if (sliceMethod is null)
        {
            throw new InvalidOperationError(node, "无法找到CollectionHelper.Slice方法");
        }

        ilGenerator.Emit(OpCodes.Call, sliceMethod);

        return null;
    
    }

    public object? VisitRangeLangValue(RangeLangValue node)
    {
        var inference = new TypeInferenceVisitor(local);
        var endpointType = node.Start?.Accept(inference);
        var endType = node.End?.Accept(inference);
        if ((endpointType != typeof(int) && endpointType != typeof(char)) || endpointType != endType)
            throw new TypeError(node, "范围端点必须同为整数或同为字符");

        var stepType = node.Step?.Accept(inference) ?? typeof(object);
        if (node.Step is not null && stepType != typeof(int) && stepType != typeof(object))
            throw new TypeError(node, "范围步长必须是整数");

        node.Start!.Accept(this);
        node.End!.Accept(this);
        if (node.Step is not null)
        {
            node.Step.Accept(this);
            if (stepType == typeof(object))
                ilGenerator.Emit(OpCodes.Call, typeof(RangeLangValue).GetMethod(nameof(RangeLangValue.RequireRangeStep))!);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
        }

        ilGenerator.Emit(node.IncludeStart ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        ilGenerator.Emit(node.IncludeEnd ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

        var methodName = endpointType == typeof(char)
            ? nameof(RangeLangValue.CreateCharacterRangeArray)
            : nameof(RangeLangValue.CreateSteppedRangeArray);
        ilGenerator.Emit(OpCodes.Call, typeof(RangeLangValue).GetMethod(methodName)!);
        return null;
    }

    public object? VisitSliceLangValue(SliceLangValue node)
    {

        // 加载集合（id）
        node.Id.Accept(this);

        // 值类型集合（如 ValueTuple）传给 CollectionHelper.Slice(object, ...) 前必须装箱
        var targetType = node.Id.Accept(new TypeInferenceVisitor(local));
        if (targetType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, targetType);
        }

        // 加载起始索引
        if (node.Start is not null)
        {
            node.Start.Accept(this);
            var startType = node.Start.Accept(new TypeInferenceVisitor(local));
            if (startType is not null && startType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, startType, typeof(int), node.Start);
            }
        }
        else
        {
            // 省略起始索引：占位 0，由运行时按步长方向补默认值（反向切片为 length-1）
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
        }

        // 加载结束索引
        if (node.End is not null)
        {
            node.End.Accept(this);
            var endType = node.End.Accept(new TypeInferenceVisitor(local));
            if (endType is not null && endType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, endType, typeof(int), node.End);
            }
        }
        else
        {
            // 省略结束索引：占位 0，由运行时按步长方向补默认值（反向切片为 -1）
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
        }

        // 加载步长
        if (node.Step is not null)
        {
            node.Step.Accept(this);
            var stepType = node.Step.Accept(new TypeInferenceVisitor(local));
            if (stepType is not null && stepType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, stepType, typeof(int), node.Step);
            }
        }
        else
        {
            // 默认步长为 1
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
        }

        ilGenerator.Emit(node.Start is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        ilGenerator.Emit(node.End is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

        // 调用 CollectionHelper.Slice 方法
        var sliceMethod = typeof(CollectionHelper).GetMethod(
            nameof(CollectionHelper.Slice),
            [typeof(object), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool)]);

        if (sliceMethod is null)
        {
            throw new InvalidOperationError(node, "无法找到CollectionHelper.Slice方法");
        }

        ilGenerator.Emit(OpCodes.Call, sliceMethod);

        return null;
    
    }

    public object? VisitStringTemplateValue(StringTemplateValue node)
    {

        // 对于字符串模板，我们将所有部分转换为字符串，然后使用string.Concat方法连接
        // 我们将使用string.Concat(object[])方法，这样可以处理不同类型的参数

        // 首先创建一个数组，大小为List的长度
        ilGenerator.Emit(OpCodes.Ldc_I4, node.ExpressionList.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));

        // 遍历所有字符串片段和表达式，将它们添加到数组中
        for (int i = 0; i < node.ExpressionList.Count; i++)
        {
            var item = node.ExpressionList[i];

            // 复制数组引用到栈顶
            ilGenerator.Emit(OpCodes.Dup);

            // 加载索引i
            ilGenerator.Emit(OpCodes.Ldc_I4, i);

            // 加载当前项的值
            item.Accept(this);

            // 将值转换为object类型（如果需要）
            var itemType = item.Accept(new TypeInferenceVisitor(local));
            if (itemType is { IsValueType: true })
            {
                // 值类型需要装箱
                ilGenerator.Emit(OpCodes.Box, itemType);
            }
            // 引用类型不需要转换，直接可以作为object

            // 非字符串按语言显示规则转换：string.Concat 会把 null 变成空串，
            // 而语言口径是 "null"；同时统一 bool/list 等显示形式。
            var formatSpec = i < node.FormatSpecs.Count ? node.FormatSpecs[i] : null;
            if (formatSpec is { HasFormatting: true })
            {
                if (formatSpec.Format is not null)
                    ilGenerator.Emit(OpCodes.Ldstr, formatSpec.Format);
                else
                    ilGenerator.Emit(OpCodes.Ldnull);
                ilGenerator.Emit(OpCodes.Ldc_I4, formatSpec.Alignment ?? int.MinValue);
                ilGenerator.Emit(OpCodes.Ldc_I4, formatSpec.Position.Line);
                ilGenerator.Emit(OpCodes.Ldc_I4, formatSpec.Position.Column);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Runtime.CommonTextRuntime).GetMethod(
                        nameof(Old8Lang.Runtime.CommonTextRuntime.FormatTemplatePart))!);
            }
            else if (itemType != typeof(string))
            {
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Runtime.VMValueFormatter).GetMethod(
                        nameof(Old8Lang.Runtime.VMValueFormatter.ToDisplayString))!);
            }

            // 将值存储到数组的第i个位置
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        // 调用string.Concat(object[])方法将所有部分连接起来
        var concatMethod = typeof(string).GetMethod("Concat", [typeof(object[])])!;
        ilGenerator.Emit(OpCodes.Call, concatMethod);

        return null;
    
    }

    public object? VisitSuperProxy(SuperProxy node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    private object? EmitStaticTypeToken(Type type)
    {
        ilGenerator.Emit(OpCodes.Ldtoken, type);
        ilGenerator.Emit(OpCodes.Call, typeof(Type).GetMethod("GetTypeFromHandle")!);
        return null;
    }

    public object? VisitTaskClassLangValue(TaskClassLangValue node) => EmitStaticTypeToken(typeof(Task));

    public object? VisitTaskCompletionSourceLangValue(TaskCompletionSourceLangValue node)
    {

        throw new NotImplementedError(
            node.Position,
            "IL 模式暂不支持 TaskCompletionSource 类型"
        );

    
    }

    public object? VisitTaskFactoryClassLangValue(TaskFactoryClassLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskFactoryStaticMethodWrapper(TaskFactoryStaticMethodWrapper node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskLangValue(TaskLangValue node)
    {

        // 加载 node 指针
        ilGenerator.Emit(OpCodes.Ldarg_0);
        // 调用 GetValue() 方法获取底层 Task 对象
        ilGenerator.Emit(OpCodes.Call, GetType().GetMethod("GetValue")!);
        // 将 Task<LangValueType> 转换为 Task<object>
        ilGenerator.Emit(OpCodes.Castclass, typeof(Task<object>));

        return null;
    
    }

    public object? VisitDateTimeLangValue(DateTimeLangValue node) => null;
    public object? VisitTimeSpanLangValue(TimeSpanLangValue node) => null;
    public object? VisitDateTimeClassLangValue(DateTimeClassLangValue node) => null;
    public object? VisitTimeSpanClassLangValue(TimeSpanClassLangValue node) => null;

    public object? VisitTaskSchedulerClassLangValue(TaskSchedulerClassLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskSchedulerLangValue(TaskSchedulerLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskStaticMethodWrapper(TaskStaticMethodWrapper node) => EmitStaticTypeToken(typeof(Task));

    public object? VisitThreadClassLangValue(ThreadClassLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitThreadLangValue(ThreadLangValue node)
    {

        // 加载当前线程对象到 IL 栈
        ilGenerator.Emit(OpCodes.Ldarg_0);

        return null;
    
    }

    public object? VisitThreadStaticMethodWrapper(ThreadStaticMethodWrapper node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTupleLangValue(TupleLangValue node)
    {

        // 获取所有元素的类型
        var types = node.Elements.Select(e => e.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)).ToArray();

        // 递归生成创建代码
        node.EmitValueTupleCreation(ilGenerator, local, node.Elements, types);
        var fieldNames = node.GetFieldNames();
        if (fieldNames is not null)
        {
            var tupleType = node.GetValueTupleTypeForCompiler(types);
            ilGenerator.Emit(OpCodes.Box, tupleType);
            ilGenerator.Emit(OpCodes.Ldstr, string.Join(",", fieldNames.Select(n => n ?? string.Empty)));
            ilGenerator.Emit(OpCodes.Call, typeof(Old8Lang.Execution.NamedTupleRuntime).GetMethod(nameof(Old8Lang.Execution.NamedTupleRuntime.WithNames))!);
        }

        return null;
    
    }

    public object? VisitTypeLangValue(TypeLangValue node)
    {

        // 在 IL 模式下，创建 TypeLangValue 对象
        ilGenerator.Emit(OpCodes.Ldstr, node.Value ?? "");
        ilGenerator.Emit(OpCodes.Newobj, typeof(TypeLangValue).GetConstructor([typeof(string)])!);

        return null;
    
    }

    public object? VisitGenericInstanceExpression(GenericInstanceExpression node)
    {

        // IL 模式下的IL生成
        // 处理泛型类实例化和泛型函数调用

        // 获取基础表达式名称
        if (node.BaseExpression is not LangId identifier)
        {
            throw new InvalidOperationError(node, "IL 模式下泛型表达式必须使用简单的标识符");
        }

        var name = identifier.IdName;

        // 尝试判断是泛型类还是泛型函数
        bool isGenericClass = local.GenericClasses.ContainsKey(name);
        bool isGenericFunction = local.GenericFunctions.ContainsKey(name);

        if (isGenericClass)
        {
            // 处理泛型类实例化
            node.HandleGenericClassInstantiation(ilGenerator, local, name);
            if (node.IsFunctionCall)
            {
                var genericInstanceLocal = ilGenerator.DeclareLocal(typeof(object));
                ilGenerator.Emit(OpCodes.Stloc, genericInstanceLocal);
                if (node.Initializers is { Count: > 0 })
                {
                    foreach (var member in node.Initializers)
                    {
                        ilGenerator.Emit(OpCodes.Ldloc, genericInstanceLocal);
                        ilGenerator.Emit(OpCodes.Ldstr, member.Name);
                        member.Value.Accept(this);
                        var memberValueType = member.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                        if (memberValueType.IsValueType)
                            ilGenerator.Emit(OpCodes.Box, memberValueType);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                                nameof(Old8Lang.Execution.ObjectInitializerRuntime.SetMemberGuarded))!);
                    }
                }
                ilGenerator.Emit(OpCodes.Ldloc, genericInstanceLocal);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                        nameof(Old8Lang.Execution.ObjectInitializerRuntime.ValidateRequired))!);
                ilGenerator.Emit(OpCodes.Pop);
                ilGenerator.Emit(OpCodes.Ldloc, genericInstanceLocal);
            }
        }
        else if (isGenericFunction)
        {
            if (node.CallArguments is not null &&
                (CallSpreadRuntime.HasSpread(node.CallArguments) || node.NamedArgs is { Count: > 0 }))
            {
                var genericFunc = local.GenericFunctions[name];
                var typeMapping = node.CreateTypeMapping(genericFunc.GenericParameters, local);
                EmitGenericSpreadCall(node.CallArguments, node.NamedArgs, node.Position, name, typeMapping);
            }
            else
            {
                // 处理泛型函数调用
                node.HandleGenericFunctionCall(ilGenerator, local, name);
            }
        }
        else
        {
            throw new InvalidOperationError(node, $"找不到泛型类或泛型函数定义：{name}");
        }

        return null;
    
    }

    public object? VisitLinqExpression(LinqExpression node)
    {

        if (node.CanGenerateStreamingQuery())
        {
            node.GenerateStreamingQuery(ilGenerator, local);
            return null;
        }
        // 在 IL 模式下，LINQ 查询需要生成 IL 代码来执行查询逻辑
        // 由于 IL 模式下无法直接访问 VariateManager（生成的方法是无参数的 Action），
        // 我们需要通过 LocalManager.Interpreter.Manager 来访问

        // 检查是否有 Interpreter
        if (local.Interpreter?.Manager == null)
        {
            throw new NotSupportedException("LINQ 查询在 IL 模式下需要 Interpreter 支持");
        }

        // 将 LINQ 查询转换为手动的循环和过滤逻辑
        node.GenerateLinqMethodCalls(ilGenerator, local);
    
    
        return null;
    }

    public object? VisitAssertClassLangValue(AssertClassLangValue node) => EmitStaticTypeToken(typeof(AssertHelper));

    public object? VisitAssertStaticMethodWrapper(AssertStaticMethodWrapper node) => EmitStaticTypeToken(typeof(AssertHelper));

    public object? VisitMockLibClassLangValue(MockLibClassLangValue node) => EmitStaticTypeToken(typeof(MockLibClassLangValue));

    public object? VisitMockObjectLangValue(MockObjectLangValue node) => EmitStaticTypeToken(typeof(MockLibClassLangValue));

    public object? VisitMockLibStaticMethodWrapper(MockLibStaticMethodWrapper node) => EmitStaticTypeToken(typeof(MockLibClassLangValue));

    public object? VisitTestRunnerClassLangValue(TestRunnerClassLangValue node) => EmitStaticTypeToken(typeof(TestRunnerClassLangValue));

    public object? VisitTestRunnerStaticMethodWrapper(TestRunnerStaticMethodWrapper node) => EmitStaticTypeToken(typeof(TestRunnerClassLangValue));

    public object? VisitLockedVariableLangValue(LockedVariableLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    /// <summary>
    /// 把字符串拼接的操作数转换成语言显示文本（string 保持不变）。
    /// </summary>
    private static void EmitConcatOperand(ILGenerator ilGenerator, Type? operandType)
    {
        if (operandType == typeof(string)) return;

        if (operandType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, operandType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(Old8Lang.Runtime.VMValueFormatter).GetMethod(
                nameof(Old8Lang.Runtime.VMValueFormatter.ToDisplayString))!);
    }

    private Type EmitOperationOutputType(Operation operation)
    {
        var right = operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot
            ? CallSyntaxAdapter.Normalize(operation.Right)
            : operation.Right;

        if (operation.Opera == LangTokenType.Dot && StandardLibraryILHelper.TryResolve(operation.Left, right, local, out var library, out var libraryCall))
        {
            // 模块桥接的参数错误要指向调用处（接收者表达式），而不是被调原生方法的 0:0。
            var callPosition = operation.Left is { Position.Line: > 0 } receiverPosition
                ? receiverPosition.Position
                : operation.Position;
            if (callPosition.Line > 0)
                libraryCall = new Instance(libraryCall.Id, libraryCall.Ids, libraryCall.NamedArgs,
                    callPosition);
            return StandardLibraryILHelper.EmitCall(library, libraryCall, ilGenerator, local);
        }

        if (operation.Opera == LangTokenType.Dot &&
            StandardLibraryILHelper.TryResolveStaticMember(operation.Left, right, local, out var nativeClass, out var staticMember))
            return StandardLibraryILHelper.EmitStaticMember(nativeClass, staticMember, ilGenerator);

        // 模块链 / 模块别名链 / 选择性导入的原生类静态成员与静态方法：
        // Vector.Vector2.Zero、V.VectorN.Unit(3, 1)、VectorN.Zero(3)
        if (operation.Opera == LangTokenType.Dot &&
            StandardLibraryILHelper.TryResolveNativeClass(operation.Left, local, out var nativeType))
        {
            switch (right)
            {
                case LangId nativeMember:
                    return StandardLibraryILHelper.EmitNativeStaticMember(nativeType, nativeMember.IdName, ilGenerator);
                case Instance nativeCall:
                    return StandardLibraryILHelper.EmitNativeStaticMethod(nativeType, nativeCall, ilGenerator, local);
            }
        }

        if (TryEmitErrorStaticCall(operation, right, out var errorStaticType))
            return errorStaticType;

        var leftType = operation.Left?.Accept(new TypeInferenceVisitor(local));
        // 点成员的右侧是成员名或调用式，不是独立表达式；不要单独推断调用式，
        // 否则带命名实参的 `Take(count: 2)` 会被当成裸全局函数调用而报缺 source。
        var rightType = operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot &&
                        right is LangId or Instance
            ? null
            : right?.Accept(new TypeInferenceVisitor(local));

        // 如果leftType是TypeBuilder，需要查找对应的已完成的类型
        if (leftType is TypeBuilder typeBuilder && typeBuilder != local.InClassEnv && !typeBuilder.IsCreated())
        {
            // 尝试从local.ClassVar中查找对应的已完成类型
            var typeName = typeBuilder.Name;
            leftType = local.ClassVar.TryGetValue(typeName, out var completedType)
                ? completedType
                : typeof(object); // 如果找不到对应的类型，说明类还在编译中，返回object
        }

        // 如果rightType是TypeBuilder，需要查找对应的已完成的类型
        if (rightType is TypeBuilder rightTypeBuilder && !rightTypeBuilder.IsCreated())
        {
            // 尝试从local.ClassVar中查找对应的已完成类型
            var typeName = rightTypeBuilder.Name;
            rightType = local.ClassVar.TryGetValue(typeName, out var completedType)
                ? completedType
                : typeof(object); // 如果找不到对应的类型，说明类还在编译中，返回object
        }

        // 无正常出口操作数：求值即抛出，运算不产生正常结果。
        if (operation.Left is not null && NoNormalExitType.Is(leftType))
        {
            operation.Left.Accept(new CompilerVisitor(ilGenerator, local));
            return NoNormalExitType.Value;
        }

        if (NoNormalExitType.Is(rightType) && operation.Opera != LangTokenType.NullishCoalescing)
        {
            if (operation.Left is null)
            {
                // 单目运算：右操作数求值即抛出
                operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                return NoNormalExitType.Value;
            }

            if (operation.Opera is LangTokenType.And or LangTokenType.Or)
            {
                // 短路运算：左值决定结果时正常退出，只有求值右操作数的路径抛出。
                return EmitShortCircuitWithThrowingRight(operation);
            }

            // 其余二元运算从左到右求值：先求值并暂存左侧（保留副作用），右侧必然抛出。
            operation.Left.Accept(new CompilerVisitor(ilGenerator, local));
            if (leftType is null)
            {
                ilGenerator.Emit(OpCodes.Pop);
            }
            else
            {
                var leftLocal = ilGenerator.DeclareLocal(leftType);
                ilGenerator.Emit(OpCodes.Stloc, leftLocal);
            }

            operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
            return NoNormalExitType.Value;
        }

        if (operation.Left is null)
        {
            // 处理单目运算符
            switch (operation.Opera)
            {
                case LangTokenType.Exclamation:
                    if (rightType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(rightType))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Callvirt,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._not))!);
                        return typeof(bool);
                    }

                    if (rightType == typeof(object))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject.DynamicLogicalNot))!);
                        return typeof(bool);
                    }

                    // 其余布尔表达式取反
                    ConditionIlHelper.EmitBoolOperand(operation.Right, ilGenerator, local);
                    ilGenerator.Emit(OpCodes.Ldc_I4_1); // 加载常量 1
                    ilGenerator.Emit(OpCodes.Xor); // 进行异或运算
                    return typeof(bool);
                case LangTokenType.Minus:
                    if (rightType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(rightType))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Callvirt,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._neg))!);
                        var negReturnType = TypeInferenceVisitor.ResolveOperatorReturnType(rightType, "_neg", local);
                        if (negReturnType != typeof(object))
                        {
                            ilGenerator.Emit(negReturnType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, negReturnType);
                        }
                        return negReturnType;
                    }

                    if (rightType == typeof(object))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(IlDynamicArithmetic).GetMethod(nameof(IlDynamicArithmetic.Negate), [typeof(object)])!);
                        return typeof(object);
                    }

                    operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Neg);
                    return rightType ?? throw new InvalidOperationError(operation, "右操作数不能为空");

                case LangTokenType.NullIdentityCheck:
                    return NullIdentityCheckILHelper.GenerateNullIdentityCheck(operation.Right, ilGenerator, local, rightType);
                default:
                    throw new InvalidOperationError(operation, $"不支持的一元运算符: {operation.Opera}");
            }
        }

        switch (operation.Opera)
        {
            case LangTokenType.Plus:
                if (leftType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(leftType))
                {
                    return NumericBinaryOpHelper.GenerateAddition(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
                }

                if (leftType == typeof(string) || rightType == typeof(string))
                {
                    // 处理字符串连接：先按语言的显示规则把操作数转成字符串，再拼接。
                    // 直接 string.Concat(object, object) 会走 CLR ToString(),
                    // bool 会输出 True/False、原生集合会输出 System.Collections.Generic.List`1[...]，
                    // 与解释器的 true/false 和 [1, 2] 不一致。
                    operation.Left?.Accept(new CompilerVisitor(ilGenerator, local));
                    EmitConcatOperand(ilGenerator, leftType);

                    operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                    EmitConcatOperand(ilGenerator, rightType);

                    var concatMethod = typeof(string).GetMethod("Concat", [typeof(string), typeof(string)])!;
                    ilGenerator.Emit(OpCodes.Call, concatMethod);
                    return typeof(string);
                }

                // 数组 / 列表的 + 按顺序拼接（解释器与虚拟机同样支持）。
                if (leftType is { IsArray: true } && rightType is { IsArray: true })
                {
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.LangCollectionOperations).GetMethod(
                            nameof(Old8Lang.Runtime.LangCollectionOperations.ConcatArrays))!);
                    return typeof(object[]);
                }

                static bool IsListType(Type? type) =>
                    type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(List<>);

                if (IsListType(leftType) && IsListType(rightType))
                {
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.LangCollectionOperations).GetMethod(
                            nameof(Old8Lang.Runtime.LangCollectionOperations.ConcatLists))!);
                    return typeof(List<object>);
                }

                // 处理数值类型加法
                return NumericBinaryOpHelper.GenerateAddition(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Minus:
                return NumericBinaryOpHelper.GenerateSubtraction(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Star:
                return NumericBinaryOpHelper.GenerateMultiplication(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Slash:
                return NumericBinaryOpHelper.GenerateDivision(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Percent:
                return NumericBinaryOpHelper.GenerateModulo(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Caret:
                return NumericBinaryOpHelper.GeneratePower(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.GreaterThan:
                return ComparisonOpHelper.GenerateGreaterThan(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.LessThan:
                return ComparisonOpHelper.GenerateLessThan(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.Equals:
                return ComparisonOpHelper.GenerateEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.NotEquals:
                return ComparisonOpHelper.GenerateNotEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.And:
                return LogicalOpILHelper.GenerateAnd(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.Or:
                return LogicalOpILHelper.GenerateOr(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.Xor:
                return LogicalOpILHelper.GenerateXor(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.LessThanEquals:
                return ComparisonOpHelper.GenerateLessThanEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.GreaterThanEquals:
                return ComparisonOpHelper.GenerateGreaterThanEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.In:
                return InOperatorHelper.GenerateInOperator(operation.Left!, operation.Right!, ilGenerator, local, rightType, operation);
            case LangTokenType.As:
                return TypeCheckILHelper.GenerateAsOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType, operation);
            case LangTokenType.Is:
                return TypeCheckILHelper.GenerateIsOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType);
            case LangTokenType.IsNot:
                return TypeCheckILHelper.GenerateIsNotOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType);
            case LangTokenType.NullishCoalescing:
                return NullishCoalescingILHelper.GenerateNullishCoalescing(operation.Left!, operation.Right!, ilGenerator, local, leftType!, rightType);
            case LangTokenType.Dot:
                return DotOperatorILHelper.GenerateDotOperator(operation.Left, right, ilGenerator, local, leftType, rightType, operation);
            case LangTokenType.QuestionDot:
                return SafeMemberAccessILHelper.GenerateSafeMemberAccess(operation.Left!, right, ilGenerator, local, leftType, rightType, operation);
            default:
                throw new InvalidOperationError(operation, $"不支持的二元运算符: {operation.Opera}");
        }
    }

    /// <summary>
    /// &amp;&amp;/|| 的右操作数无正常出口：左值可决定结果时正常退出，只有求值右侧的路径抛出。
    /// </summary>
    private object? EmitPatternCondition(PatternConditionExpression node)
    {
        var valueType = node.MatchedValue.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        node.MatchedValue.Accept(this);
        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        if (valueType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, valueType);
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        var bindingsLocal = ilGenerator.DeclareLocal(typeof(object[]));
        var id = IfPatternRegistry.Register(node);
        ilGenerator.Emit(OpCodes.Ldc_I4, id);
        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        ilGenerator.Emit(OpCodes.Ldloca, bindingsLocal);
        ilGenerator.Emit(OpCodes.Call, typeof(IfPatternRegistry).GetMethod(nameof(IfPatternRegistry.TryMatch))!);

        var failLabel = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Brfalse, failLabel);

        var names = node.BindingNames;
        for (var index = 0; index < names.Count; index++)
        {
            var bindingType = PatternBindingType(node, names[index]);
            var bindingLocal = ilGenerator.DeclareLocal(bindingType);
            ilGenerator.Emit(OpCodes.Ldloc, bindingsLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            Old8Lang.Compiler.Helpers.IlTypeCoercion.Emit(ilGenerator, typeof(object), bindingType);
            ilGenerator.Emit(OpCodes.Stloc, bindingLocal);
            local.AddLocalVar(names[index], bindingLocal);
            local.LocalVarTypes[names[index]] = bindingType;
            local.NarrowedVarTypes.Remove(names[index]);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        var endLabel = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Br, endLabel);
        ilGenerator.MarkLabel(failLabel);
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        ilGenerator.MarkLabel(endLabel);
        return typeof(bool);
    }

    private static Type PatternBindingType(PatternConditionExpression node, string bindingName)
    {
        if (node.Structure is not null || node.TypeName is null)
            return typeof(object);
        return node.TypeName.ToLowerInvariant() switch
        {
            "int" => typeof(int),
            "double" => typeof(double),
            "string" => typeof(string),
            "bool" => typeof(bool),
            "char" => typeof(char),
            _ => typeof(object)
        };
    }

    private Type EmitShortCircuitWithThrowingRight(Operation operation)
    {
        var shortCircuitLabel = ilGenerator.DefineLabel();

        ConditionIlHelper.EmitBoolOperand(operation.Left, ilGenerator, local);
        ilGenerator.Emit(operation.Opera == LangTokenType.And ? OpCodes.Brfalse : OpCodes.Brtrue,
            shortCircuitLabel);

        operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));

        ilGenerator.MarkLabel(shortCircuitLabel);
        ilGenerator.Emit(operation.Opera == LangTokenType.And ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1);
        return typeof(bool);
    }
}
