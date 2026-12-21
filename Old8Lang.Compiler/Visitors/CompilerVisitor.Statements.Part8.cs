using System.Reflection.Emit;
using Old8Lang.Syntax;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Concurrency;
using Old8Lang.Execution;
using Old8Lang.ExternProviders;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Collections;
using System.Reflection;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// 动作是零参闭包，因此循环内每轮各注册一次、执行时读到变量当时的值；
    /// 执行在独立调用帧里发生，不会提前触发 using 的 finally，也不会因某个动作抛异常
    /// 而跳过其余动作（异常由 <see cref="DeferredStack.RunAll"/> 捕获并打印）。
    /// </remarks>
    public object? VisitDeferStatement(DeferStatement node)
    {
        var asyncStateMachine = local.AsyncStateMachineGenerator as AsyncStateMachineGenerator;

        // IL 模式下的defer实现
        // 1. 惰性分配并初始化延迟动作栈；异步状态机把栈提升为字段以跨 await 保存
        if (asyncStateMachine is not null)
            asyncStateMachine.EmitEnsureDeferredStack(ilGenerator);
        else
            local.EmitEnsureDeferredStack(ilGenerator);

        // 2. 把 defer 体包装成零参 lambda 并捕获当前可见变量
        var deferBody = new BlockStatement([node.Statement], node.Position);
        var deferFunc = new FuncLangValue(
            null, [], deferBody, position: node.Position, isLambda: true);

        if (asyncStateMachine is null)
            ilGenerator.Emit(OpCodes.Ldloc, local.DeferredStackLocal!);
        deferFunc.EmitLambdaClosure(ilGenerator, local, $"<defer_{_ilDeferClosureIndex++}>");

        // 3. 注册到延迟动作栈（栈顶为最后注册，执行时先运行）
        ilGenerator.Emit(OpCodes.Callvirt,
            typeof(DeferredStack).GetMethod(nameof(DeferredStack.Push))!);

        return null;
    }

    /// <summary>
    /// 访问 SelectStatement 节点（编译器）
    /// </summary>
    public object? VisitSelectStatement(SelectStatement node)
    {

        // 实现 select 语句的轮询策略：
        // 1. 无限循环检查所有 case
        // 2. 如果任意 case 就绪，执行对应块并退出
        // 3. 如果有 default 且所有 case 未就绪，执行 default 并退出
        // 4. 否则短暂休眠后继续循环

        var loopStart = ilGenerator.DefineLabel(); // 轮询循环开始
        var loopEnd = ilGenerator.DefineLabel(); // 轮询循环结束
        var defaultLabel = ilGenerator.DefineLabel(); // default 分支
        var sleepLabel = ilGenerator.DefineLabel(); // 休眠逻辑

        // 循环开始
        ilGenerator.MarkLabel(loopStart);

        // 遍历所有 case，尝试非阻塞操作
        foreach (var selectCase in node.Cases)
        {
            var caseBlockEnd = ilGenerator.DefineLabel();

            if (selectCase.IsReceive)
            {
                // 接收 case: 尝试非阻塞接收
                // var receiveResult = ResourceManager.TryReceiveChannel(channelId, 0);
                // if (receiveResult.Success) { 执行块; return; }

                // 加载 channelId
                selectCase.ChannelExpression.Accept(this);

                // 加载超时时间 0（非阻塞）
                ilGenerator.Emit(OpCodes.Ldc_I4_0);

                // 调用 ResourceManager.TryReceiveChannel(int, int)
                var tryReceiveMethod = typeof(ResourceManager).GetMethod(
                    nameof(ResourceManager.TryReceiveChannel),
                    [typeof(int), typeof(int)]);
                if (tryReceiveMethod != null) ilGenerator.Emit(OpCodes.Call, tryReceiveMethod);

                // 结果存储到临时局部变量
                var receiveResultLocal = ilGenerator.DeclareLocal(typeof(ChannelReceiveResult));
                ilGenerator.Emit(OpCodes.Stloc, receiveResultLocal);

                // 检查 receiveResult.Success
                ilGenerator.Emit(OpCodes.Ldloca, receiveResultLocal);
                var successProperty = typeof(ChannelReceiveResult).GetProperty(nameof(ChannelReceiveResult.Success));
                if (successProperty?.GetMethod != null)
                {
                    ilGenerator.Emit(OpCodes.Call, successProperty.GetMethod);

                    // 如果 Success == false，跳过此 case
                    ilGenerator.Emit(OpCodes.Brfalse, caseBlockEnd);

                    // Success == true: 设置变量（如果有）并执行块；`_` 是弃元，不建立绑定
                    if (selectCase.VariableName is not null && selectCase.VariableName != "_")
                    {
                        // 获取 receiveResult.Value（通道里承载的原始运行期值，静态类型为 object）
                        ilGenerator.Emit(OpCodes.Ldloca, receiveResultLocal);
                        var valueProperty =
                            typeof(ChannelReceiveResult).GetProperty(nameof(ChannelReceiveResult.Value));
                        if (valueProperty?.GetMethod != null)
                        {
                            ilGenerator.Emit(OpCodes.Call, valueProperty.GetMethod);

                            // 与普通赋值共用存储路径：按目标变量槽的实际 CLR 类型收敛后写回。
                            // 不能沿用「新建 LangValueType 槽再 stloc」的写法：目标变量已存在时槽位类型
                            // 由已有绑定决定（如 int），把对象引用直接写进值类型槽会读到垃圾值/0；
                            // 目标变量被闭包捕获或提升为状态机字段时新建局部槽也不会被读取端看到。
                            EmitDestructuredStore(selectCase.VariableName, typeof(object));
                        }
                    }
                }

                // 执行 case 块
                selectCase.BlockStatement.Accept(this);

                // 跳转到循环结束（退出 select）
                ilGenerator.Emit(OpCodes.Br, loopEnd);
            }
            else
            {
                // 发送 case: 尝试非阻塞发送
                // if (ResourceManager.TrySendChannel(channelId, value, 0)) { 执行块; return; }

                // 加载 channelId
                selectCase.ChannelExpression.Accept(this);

                // 加载要发送的值
                selectCase.SendValueExpression!.Accept(new CompilerVisitor(ilGenerator, local));
                var sendValueType = selectCase.SendValueExpression.Accept(new TypeInferenceVisitor(local));
                if (sendValueType is { IsValueType: true })
                {
                    ilGenerator.Emit(OpCodes.Box, sendValueType);
                }

                // 加载超时时间 0（非阻塞）
                ilGenerator.Emit(OpCodes.Ldc_I4_0);

                // 调用 ResourceManager.TrySendChannel(int, object, int)
                var trySendMethod = typeof(ResourceManager).GetMethod(
                    nameof(ResourceManager.TrySendChannel),
                    [typeof(int), typeof(object), typeof(int)]);
                if (trySendMethod != null) ilGenerator.Emit(OpCodes.Call, trySendMethod);

                // 如果返回 false，跳过此 case
                ilGenerator.Emit(OpCodes.Brfalse, caseBlockEnd);

                // 返回 true: 执行 case 块
                selectCase.BlockStatement.Accept(this);

                // 跳转到循环结束（退出 select）
                ilGenerator.Emit(OpCodes.Br, loopEnd);
            }

            // case 块结束标签
            ilGenerator.MarkLabel(caseBlockEnd);
        }

        // 所有 case 都未就绪
        if (node.DefaultCase is not null)
        {
            // 有 default 分支：执行 default 并退出
            ilGenerator.MarkLabel(defaultLabel);
            node.DefaultCase.Accept(this);
            ilGenerator.Emit(OpCodes.Br, loopEnd);
        }
        else
        {
            // 无 default 分支：休眠 1ms 后继续轮询
            ilGenerator.MarkLabel(sleepLabel);

            // Thread.Sleep(1)
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            var sleepMethod = typeof(Thread).GetMethod(
                nameof(Thread.Sleep),
                [typeof(int)]);
            if (sleepMethod != null) ilGenerator.Emit(OpCodes.Call, sleepMethod);

            // 继续循环
            ilGenerator.Emit(OpCodes.Br, loopStart);
        }

        // 循环结束标签
        ilGenerator.MarkLabel(loopEnd);
    
    
        return null;
    }

}
