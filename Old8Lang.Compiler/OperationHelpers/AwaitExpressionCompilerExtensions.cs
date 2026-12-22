using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.AST.Expression;

/// <summary>
/// await 表达式的 IL 编译辅助实现。
/// </summary>
internal static class AwaitExpressionCompilerExtensions
{
    extension(AwaitExpression node)
    {
        /// <summary>
        /// 生成异步状态机相关的等待代码
        /// </summary>
        internal void GenerateAsyncAwait(ILGenerator il, LocalManager local, Type exprType)
        {
            var generator = local.AsyncStateMachineGenerator!;
            var stateIndex = generator.GetStateIndex(node);

            // 1. 获取 Awaiter
            // 栈上已有 Task 对象

            // 如果类型是 object 或未携带静态 GetAwaiter，则运行期规范化为 Task<object>
            if (exprType == typeof(object) || exprType.GetMethod("GetAwaiter") is null)
            {
                if (exprType.IsValueType)
                {
                    il.Emit(OpCodes.Box, exprType);
                }

                il.Emit(OpCodes.Call,
                    typeof(InstanceMethods.Core.IlRuntimeFunctions)
                        .GetMethod(nameof(InstanceMethods.Core.IlRuntimeFunctions.ToAwaitableTask))!);
                exprType = typeof(Task<object>);
            }

            var getAwaiterMethod = exprType.GetMethod("GetAwaiter")!;
            if (getAwaiterMethod == null)
                throw new InvalidOperationException($"Cannot find GetAwaiter on {exprType.FullName}");

            // 保留任务引用，取消映射需要区分 WhenAll 组合任务与普通任务。
            var taskLocal = il.DeclareLocal(exprType);
            il.Emit(OpCodes.Stloc, taskLocal);
            il.Emit(OpCodes.Ldloc, taskLocal);
            il.Emit(OpCodes.Callvirt, getAwaiterMethod);

            var awaiterType = getAwaiterMethod.ReturnType;
            var awaiterLocal = il.DeclareLocal(awaiterType);
            il.Emit(OpCodes.Stloc, awaiterLocal);

            // 2. 检查 IsCompleted
            var isCompletedProperty = awaiterType.GetProperty("IsCompleted")!;
            if (isCompletedProperty == null)
                throw new InvalidOperationException($"Cannot find IsCompleted property on {awaiterType.FullName}");

            var isCompletedGetMethod = isCompletedProperty.GetGetMethod() ?? awaiterType.GetMethod("get_IsCompleted");

            if (isCompletedGetMethod == null)
            {
                // Fallback: try to find on interface or explicit impl?
                // TaskAwaiter struct has public IsCompleted.
                throw new InvalidOperationException($"Cannot find IsCompleted getter on {awaiterType.FullName}");
            }

            il.Emit(OpCodes.Ldloca, awaiterLocal);
            il.Emit(OpCodes.Call, isCompletedGetMethod);

            var fastPathLabel = il.DefineLabel();
            il.Emit(OpCodes.Brtrue, fastPathLabel);

            // 3. 挂起 (Yield)
            generator.EmitAwaitYield(il, stateIndex, awaiterLocal);

            // 4. 恢复 (Resume) - 也是 Switch 的跳转目标
            generator.EmitAwaitResume(il, stateIndex, awaiterLocal);

            // 5. 快速路径 / 恢复后执行
            il.MarkLabel(fastPathLabel);

            // 6. 获取结果
            var getResultMethod = awaiterType.GetMethod("GetResult")!;
            if (getResultMethod == null)
                throw new InvalidOperationException($"Cannot find GetResult on {awaiterType.FullName}");

            if (exprType == typeof(Task<object[]>))
            {
                // WhenAll 组合任务保持取消状态；只在这个组合结果上把取消映射成语言错误，
                // 不改变普通 await 的取消行为。
                var resultLocal = il.DeclareLocal(typeof(object[]));
                var endLabel = il.DefineLabel();
                il.BeginExceptionBlock();
                il.Emit(OpCodes.Ldloca, awaiterLocal);
                il.Emit(OpCodes.Call, getResultMethod);
                il.Emit(OpCodes.Stloc, resultLocal);
                il.Emit(OpCodes.Leave, endLabel);
                il.BeginCatchBlock(typeof(TaskCanceledException));
                var canceledLocal = il.DeclareLocal(typeof(TaskCanceledException));
                il.Emit(OpCodes.Stloc, canceledLocal);
                il.Emit(OpCodes.Ldloc, taskLocal);
                il.Emit(OpCodes.Ldloc, canceledLocal);
                il.Emit(OpCodes.Call,
                    typeof(Value.TaskLangValue)
                        .GetMethod(nameof(Value.TaskLangValue.MapWhenAllCancellation),
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!);
                il.Emit(OpCodes.Throw);
                il.EndExceptionBlock();
                il.MarkLabel(endLabel);
                il.Emit(OpCodes.Ldloc, resultLocal);
                return;
            }

            il.Emit(OpCodes.Ldloca, awaiterLocal);
            il.Emit(OpCodes.Call, getResultMethod);

            // 如果 GetResult 返回 void (例如 Task)，我们需要压入 null 以保持表达式值的一致性
            if (getResultMethod.ReturnType == typeof(void))
            {
                il.Emit(OpCodes.Ldnull);
            }
        }
    }
}
