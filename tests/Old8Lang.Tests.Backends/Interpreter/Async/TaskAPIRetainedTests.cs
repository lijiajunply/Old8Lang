using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Backends.Interpreter.Async;

/// <summary>
/// Task API测试
/// </summary>
public class TaskAPIRetainedTests
{

    [Fact]
    public void TaskAPI_TaskWithDelay_HandlesDelayedTask()
    {
        // Arrange
        var code = @"
            task <- Task.Delay(50)
            task.Wait()
            result <- ""task completed""
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("task completed", ((StringLangValue)result).Value);
    }






    [Fact]
    public void TaskAPI_WhenAny_HandlesFirstCompletedTask()
    {
        // Arrange: 使用 TaskCompletionSource 确定性控制先后完成顺序，避免受线程池调度抖动影响
        var code = @"
            fastTcs <- TaskCompletionSource()
            slowTcs <- TaskCompletionSource()
            fastTcs.SetResult(""fast"")
            firstTask <- Task.WhenAny([fastTcs.Task, slowTcs.Task])
            result <- firstTask.Result
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("fast", ((StringLangValue)result).Value);
    }


    [Fact]
    public void TaskAPI_TaskWithCancellation_HandlesTaskCancellation()
    {
        // Arrange: 任务先阻塞在显式信号上，主线程 Cancel 后再放行，避免高负载下任务先跑完的时序竞态
        var code = @"
            cts <- CancellationTokenSource()
            token <- cts.Token
            gate <- TaskCompletionSource()
            task <- Task.Run(() -> {
                gate.Task.Wait()
                if token.IsCancellationRequested {
                    throw ""Task cancelled""
                }
                return ""completed""
            }, token)
            // Cancel while the task is still blocked on the gate, then release it
            cts.Cancel()
            gate.SetResult(0)
            try {
                result <- task.Result
            } catch {
                result <- ""cancelled""
            }
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("cancelled", ((StringLangValue)result).Value);
    }

    [Fact]
    public void TaskAPI_TaskScheduler_HandlesCustomScheduler()
    {
        // Arrange
        var code = @"
            scheduler <- TaskScheduler.Default
            task <- Task.Factory.StartNew(() -> {
                return ""scheduled""
            }, scheduler)
            result <- task.Result
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<StringLangValue>(result);
        Assert.Equal("scheduled", ((StringLangValue)result).Value);
    }






    [Fact]
    public void TaskAPI_TaskWithParallelism_HandlesParallelTasks()
    {
        // Arrange
        var code = @"
            tasks <- {}
            for i in [1~5] {
                task <- Task.Run(() -> {
                    // Simulate computational work
                    sum <- 0
                    for j in [1~100]{
                        sum <- sum + j
                    }
                    return sum
                })
                tasks.Add(task)
            }
            allResults <- Task.WhenAll(tasks)
            totalSum <- 0
            for taskResult in allResults.Result {
                totalSum <- totalSum + taskResult
            }
            result <- totalSum
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(25250, ((IntLangValue)result).Value); // 5050 * 5 = 25250
    }







    [Fact]
    public void TaskAPI_TaskWithMetrics_MeasuresPerformance()
    {
        // Arrange
        var code = @"
            task <- Task.Run(() -> {
                // Simulate some work
                sum <- 0
                for i in [1~1000] {
                    sum <- sum + i
                }
                return sum
            })
            result <- task.Result
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var result = interpreter.Manager.GetValue(new LangId("result"));
        Assert.NotNull(result);
        Assert.IsType<IntLangValue>(result);
        Assert.Equal(500500, ((IntLangValue)result).Value); // 1+2+...+1000 = 500500
    }

    [Fact]
    public void TaskAPI_Completed_WaitAll_WaitAny_WorkInInterpreter()
    {
        var code = @"
            completed <- Task.Completed()
            isDone <- completed.IsCompleted

            async func fastTask() {
                await Task.Delay(10)
            }
            async func slowTask() {
                await Task.Delay(500)
            }

            allTasks <- {fastTask(), fastTask()}
            Task.WaitAll(allTasks)
            allDone <- allTasks[0].IsCompleted and allTasks[1].IsCompleted

            anyTasks <- {Task.Completed(), slowTask()}
            firstIndex <- Task.WaitAny(anyTasks)
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        var isDone = interpreter.Manager.GetValue(new LangId("isDone"));
        var allDone = interpreter.Manager.GetValue(new LangId("allDone"));
        var firstIndex = interpreter.Manager.GetValue(new LangId("firstIndex"));

        Assert.IsType<BoolLangValue>(isDone);
        Assert.True(((BoolLangValue)isDone).Value);
        Assert.IsType<BoolLangValue>(allDone);
        Assert.True(((BoolLangValue)allDone).Value);
        Assert.IsType<IntLangValue>(firstIndex);
        Assert.Equal(0, ((IntLangValue)firstIndex).Value);
    }
}