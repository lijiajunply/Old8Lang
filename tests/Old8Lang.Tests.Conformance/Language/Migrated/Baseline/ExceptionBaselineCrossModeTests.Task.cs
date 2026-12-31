namespace Old8Lang.Tests.Conformance.Language.Migrated.Baseline;

/// <summary>
/// Task.WhenAll 新契约与直接 await/WaitAll 三模式对照：单错、多错聚合、取消、回调与状态表示。
/// </summary>
public partial class ExceptionBaselineCrossModeTests
{
    [Fact]
    public void TaskWaitAll_SingleMultiAndCanceled_AllModes()
    {
        const string code = """
            try {
                Task.WaitAll({Task.FromException("interp-wait-single")})
                PrintLine("wait-single-wrong")
            } catch e {
                PrintLine("iw1-type:" + typeof(e))
                PrintLine("iw1-str:" + e.ToStr())
                PrintLine("iw1-msg:" + e.Message)
                PrintLine("iw1-code:" + e.ErrorCode)
            }
            try {
                Task.WaitAll({Task.FromException("interp-w1"), Task.FromException("interp-w2")})
                PrintLine("wait-multi-wrong")
            } catch e {
                PrintLine("iw2-type:" + typeof(e))
                PrintLine("iw2-str:" + e.ToStr())
            }
            cz <- TaskCompletionSource()
            cz.SetCanceled()
            try {
                Task.WaitAll({cz.Task})
                PrintLine("wait-cancel-wrong")
            } catch e {
                PrintLine("iwc-type:" + typeof(e))
                PrintLine("iwc-str:" + e.ToStr())
            }
            """;

        const string expected = """
            iw1-type:TaskFaultError
            iw1-str:Task.WaitAll 等待的任务抛出异常: interp-wait-single
            iw1-msg:Task.WaitAll 等待的任务抛出异常: interp-wait-single
            iw1-code:RUNTIME_ERROR
            iw2-type:TaskFaultError
            iw2-str:Task.WaitAll 等待的任务抛出异常: interp-w1; interp-w2
            iwc-type:TaskFaultError
            iwc-str:Task.WaitAll 等待的任务抛出异常: A task was canceled.
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void TaskStatus_ModeRepresentationsDiffer()
    {
        const string code = """
            PrintLine("s-completed:" + Task.FromResult(1).Status)
            PrintLine("s-failed:" + Task.FromException("x").Status)
            cs <- TaskCompletionSource()
            PrintLine("s-pending:" + cs.Task.Status)
            cs.SetResult(9)
            PrintLine("s-after-result:" + cs.Task.Status)
            PrintLine("s-result:" + cs.Task.Result.ToStr())
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Null(il.Error);
        Assert.Null(vm.Error);
        Assert.Equal("""
            s-completed:Completed
            s-failed:Failed
            s-pending:Pending
            s-after-result:Completed
            s-result:9
            """, interpreter.Output);
        Assert.Equal("""
            s-completed:5
            s-failed:7
            s-pending:0
            s-after-result:2
            s-result:9
            """, il.Output);
        Assert.Equal("""
            s-completed:2
            s-failed:3
            s-pending:0
            s-after-result:2
            s-result:9
            """, vm.Output);
    }

    [Fact]
    public void TaskSingleFailure_DirectAwaitUnchanged_WhenAllNormalized_PerMode()
    {
        const string code = """
            try {
                await Task.FromException("from-ex")
            } catch e {
                PrintLine("from-type:" + typeof(e))
                PrintLine("from-str:" + e.ToStr())
                PrintLine("from-msg:" + e.Message)
                PrintLine("from-code:" + e.ErrorCode)
            }
            try {
                results <- await Task.WhenAll({Task.FromException("single-all")})
                PrintLine("whenall-wrong:" + results.ToStr())
            } catch e {
                PrintLine("all1-type:" + typeof(e))
                PrintLine("all1-str:" + e.ToStr())
                PrintLine("all1-msg:" + e.Message)
                PrintLine("all1-code:" + e.ErrorCode)
            }
            try {
                Task.WaitAll({Task.FromException("single-wait")})
                PrintLine("waitall-wrong")
            } catch e {
                PrintLine("wait1-type:" + typeof(e))
                PrintLine("wait1-str:" + e.ToStr())
                PrintLine("wait1-msg:" + e.Message)
                PrintLine("wait1-code:" + e.ErrorCode)
            }
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal("""
            from-type:Exception
            from-str:from-ex
            from-msg:from-ex
            from-code:RUNTIME_ERROR
            all1-type:CustomError
            all1-str:single-all
            all1-msg:single-all
            all1-code:RUNTIME_ERROR
            wait1-type:TaskFaultError
            wait1-str:Task.WaitAll 等待的任务抛出异常: single-wait
            wait1-msg:Task.WaitAll 等待的任务抛出异常: single-wait
            wait1-code:RUNTIME_ERROR
            """, interpreter.Output);

        Assert.Null(il.Error);
        Assert.Equal("""
            from-type:Exception
            from-str:from-ex
            from-msg:from-ex
            from-code:RUNTIME_ERROR
            all1-type:CustomError
            all1-str:single-all
            all1-msg:single-all
            all1-code:RUNTIME_ERROR
            wait1-type:TaskFaultError
            wait1-str:Task.WaitAll 等待的任务抛出异常: single-wait
            wait1-msg:Task.WaitAll 等待的任务抛出异常: single-wait
            wait1-code:RUNTIME_ERROR
            """, il.Output);

        Assert.Null(vm.Error);
        Assert.Equal("""
            from-type:CustomError
            from-str:from-ex
            from-msg:from-ex
            from-code:RUNTIME_ERROR
            all1-type:CustomError
            all1-str:single-all
            all1-msg:single-all
            all1-code:RUNTIME_ERROR
            wait1-type:TaskFaultError
            wait1-str:Task.WaitAll 等待的任务抛出异常: single-wait
            wait1-msg:Task.WaitAll 等待的任务抛出异常: single-wait
            wait1-code:RUNTIME_ERROR
            """, vm.Output);
    }

    [Fact]
    public void TaskCanceledSingle_PerMode()
    {
        const string code = """
            c0 <- TaskCompletionSource()
            c0.SetCanceled()
            PrintLine("single-cancel-status:" + c0.Task.Status)
            try {
                await c0.Task
                PrintLine("single-cancel-wrong")
            } catch e {
                PrintLine("single-cancel-type:" + typeof(e))
                PrintLine("single-cancel-str:" + e.ToStr())
                PrintLine("single-cancel-msg:" + e.Message)
                PrintLine("single-cancel-code:" + e.ErrorCode)
            }
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal("""
            single-cancel-status:Canceled
            single-cancel-type:OperationCancelledError
            single-cancel-str:操作 'A task was canceled.' 已被取消
            single-cancel-msg:操作 'A task was canceled.' 已被取消
            single-cancel-code:OPERATION_CANCELLED_ERROR
            """, interpreter.Output);

        Assert.Null(il.Error);
        Assert.Equal("""
            single-cancel-status:4
            single-cancel-type:OperationCancelledError
            single-cancel-str:操作 'A task was canceled.' 已被取消
            single-cancel-msg:操作 'A task was canceled.' 已被取消
            single-cancel-code:OPERATION_CANCELLED_ERROR
            """, il.Output);

        Assert.Null(vm.Error);
        Assert.Equal("""
            single-cancel-status:4
            single-cancel-type:CustomError
            single-cancel-str:A task was canceled.
            single-cancel-msg:A task was canceled.
            single-cancel-code:RUNTIME_ERROR
            """, vm.Output);
    }

    [Fact]
    public void TaskMultiFailure_InputOrderAggregate_PerMode()
    {
        const string code = """
            ba <- TaskCompletionSource()
            bb <- TaskCompletionSource()
            bb.SetException("second-input")
            ba.SetException("first-input")
            ta <- ba.Task
            tb <- bb.Task
            try {
                PrintLine("status-tcs-a:" + ta.Status)
            } catch e {
                PrintLine("status-tcs-a-err:" + typeof(e) + ":" + e.Message)
            }
            try {
                PrintLine("status-tcs-b:" + tb.Status)
            } catch e {
                PrintLine("status-tcs-b-err:" + typeof(e) + ":" + e.Message)
            }
            try {
                await Task.WhenAll({ta, tb})
                PrintLine("tcs-all-wrong")
            } catch e {
                PrintLine("tcs-all-type:" + typeof(e))
                PrintLine("tcs-all-str:" + e.ToStr())
                PrintLine("tcs-all-msg:" + e.Message)
                PrintLine("tcs-all-code:" + e.ErrorCode)
            }
            try {
                await Task.WhenAll({Task.FromException("input-1"), Task.FromException("input-2")})
                PrintLine("fromex-all-wrong")
            } catch e {
                PrintLine("fromex-all-type:" + typeof(e))
                PrintLine("fromex-all-str:" + e.ToStr())
                PrintLine("fromex-all-msg:" + e.Message)
                PrintLine("fromex-all-code:" + e.ErrorCode)
            }
            try {
                Task.WaitAll({Task.FromException("w-input-1"), Task.FromException("w-input-2")})
                PrintLine("waitall-multi-wrong")
            } catch e {
                PrintLine("wait2-type:" + typeof(e))
                PrintLine("wait2-str:" + e.ToStr())
                PrintLine("wait2-msg:" + e.Message)
                PrintLine("wait2-code:" + e.ErrorCode)
            }
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        const string whenAllFailure = """
            tcs-all-type:AggregateError
            tcs-all-str:Task.WhenAll 有 2 个任务失败
            tcs-all-msg:Task.WhenAll 有 2 个任务失败
            tcs-all-code:AGGREGATE_ERROR
            fromex-all-type:AggregateError
            fromex-all-str:Task.WhenAll 有 2 个任务失败
            fromex-all-msg:Task.WhenAll 有 2 个任务失败
            fromex-all-code:AGGREGATE_ERROR
            wait2-type:TaskFaultError
            wait2-str:Task.WaitAll 等待的任务抛出异常: w-input-1; w-input-2
            wait2-msg:Task.WaitAll 等待的任务抛出异常: w-input-1; w-input-2
            wait2-code:RUNTIME_ERROR
            """;

        Assert.Null(interpreter.Error);
        Assert.Equal("""
            status-tcs-a:Failed
            status-tcs-b:Failed
            """ + "\n" + whenAllFailure, interpreter.Output);

        Assert.Null(il.Error);
        Assert.Equal("""
            status-tcs-a:3
            status-tcs-b:3
            """ + "\n" + whenAllFailure, il.Output);

        Assert.Null(vm.Error);
        Assert.Equal("""
            status-tcs-a:3
            status-tcs-b:3
            """ + "\n" + whenAllFailure, vm.Output);
    }

    [Fact]
    public void TaskAllCanceledAndMixed_PerMode()
    {
        const string code = """
            c1 <- TaskCompletionSource()
            c2 <- TaskCompletionSource()
            c1.SetCanceled()
            c2.SetCanceled()
            PrintLine("cancel-status-1:" + c1.Task.Status)
            PrintLine("cancel-status-2:" + c2.Task.Status)
            try {
                await Task.WhenAll({c1.Task, c2.Task})
                PrintLine("cancel-all-wrong")
            } catch e {
                PrintLine("cancel-all-type:" + typeof(e))
                PrintLine("cancel-all-str:" + e.ToStr())
                PrintLine("cancel-all-msg:" + e.Message)
                PrintLine("cancel-all-code:" + e.ErrorCode)
            }
            cx <- TaskCompletionSource()
            fx <- TaskCompletionSource()
            cx.SetCanceled()
            fx.SetException("mixed-fail")
            PrintLine("mixed-status-c:" + cx.Task.Status)
            PrintLine("mixed-status-f:" + fx.Task.Status)
            try {
                await Task.WhenAll({cx.Task, fx.Task})
                PrintLine("mixed-all-wrong")
            } catch e {
                PrintLine("mixed-all-type:" + typeof(e))
                PrintLine("mixed-all-str:" + e.ToStr())
                PrintLine("mixed-all-msg:" + e.Message)
                PrintLine("mixed-all-code:" + e.ErrorCode)
            }
            try {
                await Task.WhenAll({cx.Task, Task.FromResult(5)})
                PrintLine("cs-all-wrong")
            } catch e {
                PrintLine("cs-all-type:" + typeof(e))
                PrintLine("cs-all-str:" + e.ToStr())
                PrintLine("cs-all-msg:" + e.Message)
            }
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        const string canceledTail = """
            cancel-all-type:OperationCancelledError
            cancel-all-str:操作 'Task.WhenAll' 已被取消
            cancel-all-msg:操作 'Task.WhenAll' 已被取消
            cancel-all-code:OPERATION_CANCELLED_ERROR
            mixed-status-c:{0}
            mixed-status-f:{1}
            mixed-all-type:CustomError
            mixed-all-str:mixed-fail
            mixed-all-msg:mixed-fail
            mixed-all-code:RUNTIME_ERROR
            cs-all-type:OperationCancelledError
            cs-all-str:操作 'Task.WhenAll' 已被取消
            cs-all-msg:操作 'Task.WhenAll' 已被取消
            """;

        Assert.Null(interpreter.Error);
        Assert.Equal("""
            cancel-status-1:Canceled
            cancel-status-2:Canceled
            """ + "\n" + string.Format(canceledTail, "Canceled", "Failed"), interpreter.Output);

        Assert.Null(il.Error);
        Assert.Equal("""
            cancel-status-1:4
            cancel-status-2:4
            """ + "\n" + string.Format(canceledTail, "4", "3"), il.Output);

        Assert.Null(vm.Error);
        Assert.Equal("""
            cancel-status-1:4
            cancel-status-2:4
            """ + "\n" + string.Format(canceledTail, "4", "3"), vm.Output);
    }

    [Fact]
    public void TaskSuccessAndLambdaFailure_PerMode()
    {
        const string code = """
            results <- await Task.WhenAll({Task.FromResult(10), Task.FromResult(20), Task.FromResult(30)})
            PrintLine("ok-results:" + results.ToStr())
            PrintLine("ok-count:" + results.Count().ToStr())
            fw <- Task.Run(() -> {
                throw "lambda-fail"
            })
            try {
                await fw
            } catch e {
                PrintLine("lambda-fail-type:" + typeof(e))
                PrintLine("lambda-fail-str:" + e.ToStr())
                try {
                    PrintLine("lambda-fail-msg:" + e.Message)
                } catch se {
                    PrintLine("lambda-fail-msg-err:" + typeof(se) + ":" + se.Message)
                }
                try {
                    PrintLine("lambda-fail-code:" + e.ErrorCode)
                } catch se {
                    PrintLine("lambda-fail-code-err:" + typeof(se) + ":" + se.Message)
                }
            }
            """;

        const string rawTail = """
            lambda-fail-type:String
            lambda-fail-str:lambda-fail
            lambda-fail-msg-err:AttributeError:类型 'String' 没有属性 'Message'
            lambda-fail-code-err:AttributeError:类型 'String' 没有属性 'ErrorCode'
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal("ok-results:[10, 20, 30]\nok-count:3\n" + rawTail, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal("ok-results:[10, 20, 30]\nok-count:3\n" + rawTail, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal("ok-results:[10, 20, 30]\nok-count:3\n" + rawTail, vm.Output);
    }

    [Fact]
    public void TaskWhenAll_LanguageAsyncFailures_PerMode()
    {
        const string code = """
            async func langFail():int {
                throw "lang-fail"
            }
            async func zeroFail():int {
                z <- 1 / 0
                return 0
            }
            try {
                await Task.WhenAll({langFail()})
                PrintLine("lang1-wrong")
            } catch e {
                PrintLine("lang1-type:" + typeof(e))
                PrintLine("lang1-str:" + e.ToStr())
                try {
                    PrintLine("lang1-msg:" + e.Message)
                } catch se {
                    PrintLine("lang1-msg-err:" + typeof(se) + ":" + se.Message)
                }
            }
            try {
                await Task.WhenAll({zeroFail()})
                PrintLine("zero1-wrong")
            } catch e {
                PrintLine("zero1-type:" + typeof(e))
                PrintLine("zero1-str:" + e.ToStr())
                PrintLine("zero1-msg:" + e.Message)
                PrintLine("zero1-code:" + e.ErrorCode)
            }
            try {
                await Task.WhenAll({langFail(), langFail()})
                PrintLine("lang2-wrong")
            } catch e {
                PrintLine("lang2-type:" + typeof(e))
                PrintLine("lang2-str:" + e.ToStr())
            }
            """;

        const string expected = """
            lang1-type:String
            lang1-str:lang-fail
            lang1-msg-err:AttributeError:类型 'String' 没有属性 'Message'
            zero1-type:ZeroDivisionError
            zero1-str:除零错误
            zero1-msg:除零错误
            zero1-code:ZERO_DIVISION_ERROR
            lang2-type:AggregateError
            lang2-str:Task.WhenAll 有 2 个任务失败
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void TaskWhenAll_PerSlotThrowRecords_KeepEachLine_PerMode()
    {
        const string code = """
            async func failOne():int {
                throw "one"
            }
            async func failTwo():int {
                throw "two"
            }
            try {
                await Task.WhenAll({failOne(), failTwo()})
            } catch e:AggregateError {
                for item in e.Errors {
                    PrintLine("record:" + typeof(item) + ":" + item.ToStr() + ":" + item.Line.ToStr())
                }
            }
            """;

        AssertAllModes("""
            record:RuntimeError:one:2
            record:RuntimeError:two:5
            """, code);
    }

    [Fact]
    public void TaskWhenAll_ThrowNull_KeepsNullPayloadAndSlotRecords_PerMode()
    {
        const string code = """
            async func failNullOne():int {
                throw null
            }
            async func failNullTwo():int {
                throw null
            }
            try {
                await Task.WhenAll({failNullOne()})
            } catch e {
                PrintLine("null-single:" + (e == null).ToStr() + ":" + typeof(e) + ":" + e.ToStr())
            }
            try {
                await Task.WhenAll({failNullOne(), failNullTwo()})
            } catch e:AggregateError {
                for item in e.Errors {
                    PrintLine("null-member:" + (item == null).ToStr() + ":" + typeof(item) + ":" + item.ToStr() + ":" + item.Line.ToStr())
                }
            }
            """;

        AssertAllModes("""
            null-single:true:Null:null
            null-member:false:RuntimeError:null:2
            null-member:false:RuntimeError:null:5
            """, code);
    }

    [Fact]
    public void TaskWhenAll_MultiLanguageFailure_AggregateInInputOrder_PerMode()
    {
        const string code = """
            async func failOne():int {
                throw "one"
            }
            async func failTwo():int {
                throw "two"
            }
            try {
                await Task.WhenAll({failOne(), failTwo()})
                PrintLine("multi-lang-wrong")
            } catch e:AggregateError {
                PrintLine("multi-lang-type:" + typeof(e))
                PrintLine("multi-lang-count:" + e.Count.ToStr())
                for item in e.Errors {
                    PrintLine("multi-lang-member:" + typeof(item) + ":" + item.ToStr() + ":" + item.ErrorCode)
                }
            }
            """;

        const string expected = """
            multi-lang-type:AggregateError
            multi-lang-count:2
            multi-lang-member:RuntimeError:one:RUNTIME_ERROR
            multi-lang-member:RuntimeError:two:RUNTIME_ERROR
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void TaskWhenAll_SingleManualAggregateDuplicateSlotsAndCompletionOrder_PerMode()
    {
        const string code = """
            manual <- AggregateError("manual", [ValueError("v")])
            async func failAgg():int {
                throw manual
            }
            try {
                await Task.WhenAll({failAgg()})
            } catch e {
                PrintLine("agg-single:" + typeof(e) + ":" + e.Count.ToStr())
            }
            d <- Task.FromException("dup")
            try {
                await Task.WhenAll({d, d})
            } catch e:AggregateError {
                PrintLine("dup:" + e.Count.ToStr())
            }
            m1 <- TaskCompletionSource()
            m2 <- TaskCompletionSource()
            m2.SetException("second")
            m1.SetException("first")
            try {
                await Task.WhenAll({m1.Task, m2.Task})
            } catch e:AggregateError {
                PrintLine("order:" + e.Count.ToStr() + ":" + e.Errors[0].ToStr() + ":" + e.Errors[1].ToStr())
            }
            """;

        const string expected = """
            agg-single:AggregateError:1
            dup:2
            order:2:first:second
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void TaskWhenAll_CanceledCompositionStatusAndCallbacksFireOnce_PerMode()
    {
        const string code = """
            c1 <- TaskCompletionSource()
            c2 <- TaskCompletionSource()
            c1.SetCanceled()
            c2.SetCanceled()
            ca <- Task.WhenAll({c1.Task, c2.Task})
            PrintLine("comp-status:" + ca.Status)
            try {
                await ca
            } catch e {
                PrintLine("comp-await:" + typeof(e) + ":" + e.ErrorCode)
            }

            calls <- 0
            async func boom(v):int {
                throw v
            }
            w <- Task.WhenAll({boom("a"), boom("b")})
            ct <- w.Catch((m:string) -> { calls <- calls + 1; return calls })
            r1 <- await ct
            r2 <- await ct
            PrintLine("catch-once:" + r1.ToStr() + ":" + r2.ToStr() + ":" + calls.ToStr())

            fin <- 0
            wf <- Task.WhenAll({boom("x"), boom("y")})
            try {
                await wf.Finally(() -> { fin <- fin + 1 })
                PrintLine("finally-wrong")
            } catch e:AggregateError {
                PrintLine("finally-prop:" + e.Count.ToStr() + ":" + fin.ToStr())
            }
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal("""
            comp-status:Canceled
            comp-await:OperationCancelledError:OPERATION_CANCELLED_ERROR
            catch-once:1:1:1
            finally-prop:2:1
            """, interpreter.Output);

        Assert.Null(il.Error);
        Assert.Equal("""
            comp-status:6
            comp-await:OperationCancelledError:OPERATION_CANCELLED_ERROR
            catch-once:1:1:1
            finally-prop:2:1
            """, il.Output);

        Assert.Null(vm.Error);
        Assert.Equal("""
            comp-status:4
            comp-await:OperationCancelledError:OPERATION_CANCELLED_ERROR
            catch-once:1:1:1
            finally-prop:2:1
            """, vm.Output);
    }

    [Fact]
    public void TaskWhenAll_CallbackChains_SuccessAndCanceledStates_PerMode()
    {
        const string code = """
            s <- Task.WhenAll({Task.FromResult(1), Task.FromResult(2)})
            st <- s.Then((v) -> { PrintLine("then-success-cb:" + v.ToStr()); return v.Count() })
            PrintLine("then-success:" + (await st).ToStr())
            sc <- s.ContinueWith((v) -> { PrintLine("cont-success-cb:" + v.ToStr()); return 9 })
            PrintLine("cont-success:" + (await sc).ToStr())

            c1 <- TaskCompletionSource()
            c1.SetCanceled()
            cw <- Task.WhenAll({c1.Task})
            calls <- 0
            ct <- cw.Then((v) -> { calls <- calls + 1; return 1 })
            try {
                await ct
                PrintLine("then-cancel-wrong")
            } catch e {
                PrintLine("then-cancel:" + typeof(e) + ":" + calls.ToStr())
            }
            cc <- cw.ContinueWith((v) -> { calls <- calls + 1; return 2 })
            try {
                await cc
                PrintLine("cont-cancel-wrong")
            } catch e {
                PrintLine("cont-cancel:" + typeof(e) + ":" + calls.ToStr())
            }
            kx <- cw.Catch((m) -> { PrintLine("catch-cancel-cb:" + m); return 7 })
            PrintLine("catch-cancel:" + (await kx).ToStr())
            fin <- 0
            cf <- cw.Finally(() -> { fin <- fin + 1 })
            try {
                await cf
                PrintLine("finally-cancel-wrong")
            } catch e {
                PrintLine("finally-cancel:" + typeof(e) + ":" + fin.ToStr())
            }
            PrintLine("fin-count:" + fin.ToStr())
            """;

        const string expected = """
            then-success-cb:[1, 2]
            then-success:2
            cont-success-cb:[1, 2]
            cont-success:9
            then-cancel:OperationCancelledError:0
            cont-cancel:OperationCancelledError:0
            catch-cancel-cb:Task was canceled
            catch-cancel:7
            finally-cancel:OperationCancelledError:1
            fin-count:1
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void TaskWhenAll_HostFromExceptionMulti_AggregateInAllModes()
    {
        const string code = """
            try {
                await Task.WhenAll({Task.FromException("input-1"), Task.FromException("input-2")})
                PrintLine("multi-fromex-wrong")
            } catch e {
                PrintLine("multi-fromex-type:" + typeof(e))
                PrintLine("multi-fromex-str:" + e.ToStr())
                PrintLine("multi-fromex-msg:" + e.Message)
                PrintLine("multi-fromex-code:" + e.ErrorCode)
            }
            """;

        const string expected = """
            multi-fromex-type:AggregateError
            multi-fromex-str:Task.WhenAll 有 2 个任务失败
            multi-fromex-msg:Task.WhenAll 有 2 个任务失败
            multi-fromex-code:AGGREGATE_ERROR
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal(expected, il.Output);
        Assert.Null(vm.Error);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void TaskWhenAll_UntypedAwaitKeepsCancellationMapping_AllModes()
    {
        const string code = """
            async func waitDynamic(t):int {
                await t
                return 1
            }
            c <- TaskCompletionSource()
            c.SetCanceled()
            w <- Task.WhenAll({c.Task})
            try {
                await waitDynamic(w)
                PrintLine("dyn-wrong")
            } catch e {
                PrintLine("dyn:" + typeof(e) + ":" + e.ToStr())
            }
            """;

        AssertAllModes("dyn:OperationCancelledError:操作 'Task.WhenAll' 已被取消", code);
    }

    [Fact]
    public void TaskCatch_SuccessAndFault_UnwrapNativeResult_AllModes()
    {
        const string code = """
            calls <- 0
            r <- await Task.FromResult(7).Catch((m) -> { calls <- calls + 1; return 42 })
            PrintLine("catch-ok:" + typeof(r).Name + ":" + r.ToStr() + ":" + (r + 1).ToStr() + ":" + calls.ToStr())
            fm <- ""
            f <- await Task.FromException("boom").Catch((m) -> { fm <- m; return 9 })
            PrintLine("catch-fault:" + typeof(f).Name + ":" + f.ToStr() + ":" + (f + 1).ToStr() + ":" + fm)
            """;

        AssertAllModes("""
            catch-ok:Int:7:8:0
            catch-fault:Int:9:10:boom
            """, code);
    }

    [Fact]
    public void TaskThen_NormalCanceledTask_StaysCanceledWithoutCallback_PerMode()
    {
        const string code = """
            c <- TaskCompletionSource()
            c.SetCanceled()
            calls <- 0
            t <- c.Task.Then((v) -> { calls <- calls + 1; return 1 })
            try {
                Task.WaitAll({t})
                PrintLine("then-wait-wrong")
            } catch e {
                PrintLine("then-wait:" + typeof(e) + ":" + e.Message)
            }
            PrintLine("then-status:" + t.Status + ":" + calls.ToStr())
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        const string waitLine = "then-wait:TaskFaultError:Task.WaitAll 等待的任务抛出异常: A task was canceled.";

        Assert.Null(interpreter.Error);
        Assert.Equal(waitLine + "\nthen-status:Canceled:0", interpreter.Output);

        Assert.Null(il.Error);
        Assert.Equal(waitLine + "\nthen-status:6:0", il.Output);

        Assert.Null(vm.Error);
        Assert.Equal(waitLine + "\nthen-status:4:0", vm.Output);
    }

    [Fact]
    public void TaskWhenAll_EmptyInput_CompletesWithEmptyResult_PerMode()
    {
        const string code = """
            emptyArray <- []
            w <- Task.WhenAll(emptyArray)
            PrintLine("array-status:" + w.Status)
            er <- await w
            PrintLine("array:" + typeof(er).Name + ":" + er.Count().ToStr())
            wList <- Task.WhenAll({})
            PrintLine("list-status:" + wList.Status)
            el <- await wList
            PrintLine("list:" + typeof(el).Name + ":" + el.Count().ToStr())
            """;

        var (interpreter, il, vm) = RunAllModes(code);
        Assert.Null(interpreter.Error);
        Assert.Equal("array-status:Completed\narray:List:0\nlist-status:Completed\nlist:List:0", interpreter.Output);
        Assert.Null(il.Error);
        Assert.Equal("array-status:5\narray:Array:0\nlist-status:5\nlist:Array:0", il.Output);
        Assert.Null(vm.Error);
        Assert.Equal("array-status:2\narray:List:0\nlist-status:2\nlist:List:0", vm.Output);
    }

    [Fact]
    public async Task PlainArrayTaskCancellation_IsNotMappedToLanguageCancellation()
    {
        var canceled = new TaskCompletionSource<object[]>();
        canceled.SetCanceled();

        var awaitable = InstanceMethods.Core.IlRuntimeFunctions.ToAwaitableTask(canceled.Task);
        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await awaitable);
        Assert.IsNotType<Error.OperationCancelledError>(exception);

        var syncException = Assert.ThrowsAny<OperationCanceledException>(() =>
            AST.Expression.Value.TaskLangValue.AwaitWhenAllResult(canceled.Task));
        Assert.IsNotType<Error.OperationCancelledError>(syncException);
    }
}
