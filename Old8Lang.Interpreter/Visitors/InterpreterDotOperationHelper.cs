using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// 解释器点访问与安全访问运算（. / ?.）执行辅助类。
/// </summary>
internal static class InterpreterDotOperationHelper
{
    public static LangValueType EvaluateDot(InterpreterVisitor visitor, VariateManager manager, Operation node)
    {
        {
            var dotRight = CallSyntaxAdapter.Normalize(node.Right);
            var dotLeftResult = node.Left!.Accept(visitor);
            if (node.Opera == LangTokenType.QuestionDot && dotLeftResult is null or NullLangValue)
            {
                return new NullLangValue(node.Position);
            }

            if (dotRight is Instance spreadCall && CallSpreadRuntime.HasSpread(spreadCall.Ids))
            {
                var expandedSpread = visitor.ExpandSpreadArguments(spreadCall.Ids);
                dotRight = new Instance(spreadCall.Id, expandedSpread, spreadCall.NamedArgs, spreadCall.Position)
                {
                    Initializers = spreadCall.Initializers
                };
            }

            if (dotLeftResult is LazySequenceLangValue lazySequence &&
                dotRight is GenericInstanceExpression
                {
                    BaseExpression: LangId { IdName: "OfType" },
                    IsFunctionCall: true
                } ofType)
            {
                if (ofType.TypeArguments.Count != 1 || ofType.CallArguments is not { Count: 0 })
                {
                    throw new ArgumentError(node, "OfType<T>() 必须且只能提供一个类型参数且不接受调用实参");
                }

                return LazySequenceLanguageRuntime.OfType(lazySequence, ofType.TypeArguments[0], manager,
                    node.Position);
            }

            if (dotLeftResult is AnyLangValue any)
            {
                if (dotRight is Instance r1)
                {
                    return any.Dot(r1, manager);
                }

                if (dotRight is not null)
                {
                    return any.Dot(dotRight, manager);
                }
            }
            else if (dotLeftResult is UnifiedModule module)
            {
                if (dotRight is GenericInstanceExpression moduleGeneric &&
                    moduleGeneric.BaseExpression is LangId moduleGenericBase)
                {
                    var moduleSymbol = module.GetSymbol(moduleGenericBase.IdName);
                    if (moduleSymbol is null)
                    {
                        throw new AttributeError(dotLeftResult,
                            moduleGenericBase.IdName + "<" +
                            string.Join(", ", moduleGeneric.TypeArguments) + ">",
                            module.ModuleName);
                    }

                    return visitor.EvaluateGenericInstance(moduleGeneric, moduleSymbol);
                }

                // 模块桥接的调用点位置取接收者表达式位置（OS.Process() → OS 处），
                // 原生函数值自身没有位置，不能把参数错误报成 0:0。
                if (dotRight is Instance moduleCall)
                {
                    var callPosition = node.Left is { Position.Line: > 0 } leftPosition
                        ? leftPosition.Position
                        : node.Position;
                    dotRight = new Instance(moduleCall.Id, moduleCall.Ids, moduleCall.NamedArgs, callPosition);
                }

                return module.Dot(dotRight!, manager);
            }
            else if (dotLeftResult is ListLangValue list)
            {
                if (dotRight is Instance instance)
                {
                    return list.Dot(instance, manager);
                }

                if (dotRight is not null)
                {
                    // 先尝试将 Right 作为属性或方法调用传递给 Dot 方法
                    // 这样可以处理像 .Count 这样的属性访问
                    try
                    {
                        return list.Dot(dotRight, manager);
                    }
                    catch (InvalidOperationError)
                    {
                        // 如果 Dot 方法无法处理，则尝试作为索引访问
                        var listIndexResult = dotRight.Accept(visitor);
                        if (listIndexResult is IntLangValue intValue)
                        {
                            return list.Get(intValue);
                        }
                        throw;
                    }
                }
            }
            else if (dotLeftResult is NativeStaticAny native)
            {
                if (dotRight is not Instance r1) throw new InvalidOperationError(node, "原生静态类型操作需要实例");
                var newInstance = new Instance(r1.Id, r1.Ids, r1.NamedArgs);
                return native.Dot(newInstance, manager);
            }
            // 处理静态成员访问：ClassName.staticMember
            else if (dotLeftResult is TypeTemplate typeTemplate)
            {
                if (dotRight is Instance r1)
                {
                    // 处理静态方法调用
                    var newInstance = new Instance(r1.Id, r1.Ids, r1.NamedArgs, r1.Position);
                    return typeTemplate.Dot(newInstance, manager);
                }

                if (dotRight is not null)
                {
                    // 处理静态成员访问
                    return typeTemplate.Dot(dotRight, manager);
                }
            }
            // 处理枚举成员访问：EnumName.MemberName
            else if (dotLeftResult is EnumTemplate enumTemplate)
            {
                if (dotRight is LangId memberId)
                {
                    // 访问枚举成员
                    return enumTemplate.GetMemberValue(memberId.IdName, memberId.Position);
                }

                throw new InvalidOperationError(node, $"枚举 '{enumTemplate.EnumName}' 只支持成员访问");
            }
            else if (dotLeftResult is ArrayLangValue array)
            {
                // 处理数组方法调用
                if (dotRight is Instance instance)
                {
                    return array.Dot(instance, manager);
                }

                // 属性访问（array.Length）或变量索引：LangId 交给 Dot 处理，
                // 直接按表达式运行会把 Length 当成未定义名称。
                if (dotRight is LangId)
                {
                    return array.Dot(dotRight, manager);
                }

                // 处理数组索引访问，需要先运行Right表达式
                if (dotRight is not null)
                {
                    var arrayIndexResult = dotRight.Accept(visitor);
                    if (arrayIndexResult is IntLangValue intValue)
                    {
                        return array.Get(intValue);
                    }

                    // 如果不是整数索引，则作为方法调用处理
                    return array.Dot(dotRight, manager);
                }
            }
            else if (dotLeftResult is DictionaryLangValue dict)
            {
                // 处理字典方法调用
                if (dotRight is Instance instance)
                {
                    return dict.Dot(instance, manager);
                }

                // 处理字典属性访问和方法调用
                if (dotRight is not null)
                {
                    return dict.Dot(dotRight, manager);
                }
            }
            else if (dotLeftResult is TaskClassLangValue taskClassValue)
            {
                if (dotRight is Instance instance)
                {
                    // 设置外部管理器，确保能访问最新的外部变量
                    taskClassValue.ExternalManager = manager;
                    return taskClassValue.Dot(instance, manager);
                }

                if (dotRight is not null)
                {
                    // 设置外部管理器，确保能访问最新的外部变量
                    taskClassValue.ExternalManager = manager;
                    return taskClassValue.Dot(dotRight, manager);
                }
            }
            else if (dotLeftResult is TaskLangValue taskValue)
            {
                // 设置外部管理器，确保 Then 等方法能访问有效的 Interpreter
                taskValue.ExternalManager = manager;

                if (dotRight is Instance instance)
                {
                    // Retry 方法需要特殊处理，因为需要重新执行原始函数调用
                    if (instance.Id.IdName == "Retry")
                    {
                        var retry = ParseRetryArguments(node.Left, instance, manager,
                            "Retry 只能用于异步函数调用（如 func().Retry(...)）");

                        // 使用 TaskRetryHelper 创建重试任务，实现代码抽离
                        return TaskRetryHelper.CreateRetryTask(retry.FuncCall, manager, retry.RetryCount, retry.DelayMs,
                            instance.Position);
                    }

                    // 其他方法调用（如 Then），使用扩展方法或 Dot 处理
                    return taskValue.Dot(instance, manager);
                }

                if (dotRight is not null)
                {
                    return taskValue.Dot(dotRight, manager);
                }
            }
            else if (dotLeftResult is ThreadLangValue threadValue)
            {
                // 设置外部管理器，确保 Then 等方法能访问有效的 Interpreter
                threadValue.ExternalManager = manager;

                if (dotRight is Instance instance)
                {
                    // Retry 方法需要特殊处理，因为需要重新执行原始函数调用
                    if (instance.Id.IdName == "Retry")
                    {
                        var retry = ParseRetryArguments(node.Left, instance, manager,
                            "Retry 只能用于函数调用（如 func().Retry(...)）");

                        // 使用 ThreadRetryHelper 创建重试线程，实现代码抽离
                        return ThreadRetryHelper.CreateRetryThread(retry.FuncCall, manager, retry.RetryCount,
                            retry.DelayMs, instance.Position);
                    }

                    // 其他方法调用（如 Then），使用扩展方法或 Dot 处理
                    return threadValue.Dot(instance, manager);
                }

                if (dotRight is not null)
                {
                    return threadValue.Dot(dotRight, manager);
                }

                throw new InvalidOperationError(node, "连接运算符左右操作数均不能为空");
            }
            else if (dotLeftResult is not null && dotRight is not null)
            {
                return dotLeftResult.Dot(dotRight, manager);
            }
            else
            {
                throw new InvalidOperationError(node, "连接运算符左右操作数均不能为空");
            }
        }

        throw new InvalidOperationError(node, $"不支持的操作类型: {node.OperaToString()}");
    }

    /// <summary>
    /// 解析 Retry 调用实参：重试次数、可选延迟与需要重新执行的函数调用。
    /// </summary>
    private static (int RetryCount, int DelayMs, Instance FuncCall) ParseRetryArguments(
        LangExpression receiver, Instance retryInstance, VariateManager manager, string invalidTargetMessage)
    {
        if (retryInstance.Ids.Count is < 1 or > 2)
        {
            throw new ArgumentError(retryInstance.Position,
                $"Retry 方法需要 1-2 个参数，实际提供了 {retryInstance.Ids.Count} 个");
        }

        var retryCountValue = retryInstance.Ids[0].Accept(new InterpreterVisitor(manager));
        if (retryCountValue is not IntLangValue retryCount)
        {
            throw new TypeError(retryInstance, "Retry 的第一个参数必须是整数");
        }

        var delayMs = 0;
        if (retryInstance.Ids.Count == 2)
        {
            var delayValue = retryInstance.Ids[1].Accept(new InterpreterVisitor(manager));
            if (delayValue is IntLangValue delayInt)
            {
                delayMs = delayInt.Value;
            }
            else
            {
                throw new TypeError(retryInstance, "Retry 的第二个参数必须是整数");
            }
        }

        // Retry 需要重新执行原始函数，而不是重试同一个 Task/Thread 对象
        var funcCall = receiver is CallExpression receiverCall ? receiverCall.ToInstance() : receiver as Instance;
        if (funcCall is null)
        {
            throw new InvalidOperationError(retryInstance, invalidTargetMessage);
        }

        return (retryCount.Value, delayMs, funcCall);
    }

}
