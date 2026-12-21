using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Concurrency;

/// <summary>
/// 虚拟机 CyclicBarrier 并发原语测试
/// 测试 CyclicBarrier 的创建、等待和释放功能
/// </summary>
public class VMConcurrencyCyclicBarrierTests
{
    private string ExecuteVMCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiler = new BytecodeCompiler();
        var bytecodeFile = compiler.Compile(ast);

        var originalOut = TestOutput.Out;
        using var stringWriter = new StringWriter();
        TestOutput.SetOut(stringWriter);

        try
        {
            var vm = new VM(bytecodeFile);
            ExecuteWithin(vm);
            return stringWriter.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    [Fact]
    public void CyclicBarrierCreate_BasicUsage_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            barrier <- CyclicBarrierCreate(3)
            result <- barrier != null
            CyclicBarrierDispose(barrier)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(true, (bool)result);
    }

    [Fact]
    public void CyclicBarrierGetParticipantCount_BasicUsage_ReturnsCount()
    {
        // Arrange
        var code = @"
            barrier <- CyclicBarrierCreate(5)
            result <- CyclicBarrierGetParticipantCount(barrier)
            CyclicBarrierDispose(barrier)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(5, result);
    }

    private static void ExecuteWithin(VM vm, int timeoutSeconds = 20)
    {
        var execution = Task.Run(vm.Execute);
        if (!execution.Wait(TimeSpan.FromSeconds(timeoutSeconds)))
        {
            throw new TimeoutException($"VM 执行超过 {timeoutSeconds}s 未完成，可能存在未释放的 barrier 或线程。");
        }

        execution.GetAwaiter().GetResult();
    }

    [Fact]
    public void CyclicBarrierAwait_AllParticipantsArrive_Unblocks()
    {
        // Arrange
        var code = @"
            barrier <- CyclicBarrierCreate(3)

            func worker(id:int) -> void {
                PrintLine(""Worker "" + id.ToStr() + "" waiting"")
                CyclicBarrierAwait(barrier)
                PrintLine(""Worker "" + id.ToStr() + "" passed"")
            }

            t1 <- spawn(() -> worker(1))
            t2 <- spawn(() -> worker(2))
            t3 <- spawn(() -> worker(3))

            t1.Start()
            t2.Start()
            t3.Start()
            t1.Join()
            t2.Join()
            t3.Join()

            CyclicBarrierDispose(barrier)
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Contains("Worker 1 waiting", output);
        Assert.Contains("Worker 2 waiting", output);
        Assert.Contains("Worker 3 waiting", output);
        Assert.Contains("Worker 1 passed", output);
        Assert.Contains("Worker 2 passed", output);
        Assert.Contains("Worker 3 passed", output);
    }

    [Fact]
    public void CyclicBarrierAwaitTimeout_Success_ReturnsTrue()
    {
        // Arrange：先有界轮询等待 worker 真正阻塞在 barrier 内（等待数=1），
        // 再调用带超时的等待，避免固定 Sleep 在慢调度下误判超时。
        var code = @"
            barrier <- CyclicBarrierCreate(2)

            t <- spawn(() -> {
                CyclicBarrierAwait(barrier)
            })

            t.Start()

            entered <- 0
            waited <- 0
            while waited < 500 && entered == 0 {
                Sleep(10)
                if CyclicBarrierGetWaitingCount(barrier) == 1 {
                    entered <- 1
                }
                waited <- waited + 1
            }

            result <- CyclicBarrierAwaitTimeout(barrier, 5000)
            t.Join()
            CyclicBarrierDispose(barrier)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        ExecuteWithin(vm);

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(true, (bool)result);
    }

    [Fact]
    public void CyclicBarrierAwaitTimeout_Timeout_ReturnsFalse()
    {
        // Arrange
        var code = @"
            barrier <- CyclicBarrierCreate(2)
            result <- CyclicBarrierAwaitTimeout(barrier, 100)
            CyclicBarrierDispose(barrier)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(false, (bool)result);
    }

    [Fact]
    public void CyclicBarrierGetWaitingCount_BasicUsage_ReturnsCount()
    {
        // Arrange：有界轮询等待 t1 进入 barrier 后记录等待数，
        // 再补齐其余参与者并 Join，避免固定 Sleep 的计时风险。
        var code = @"
            barrier <- CyclicBarrierCreate(3)

            t1 <- spawn(() -> {
                CyclicBarrierAwait(barrier)
            })

            t1.Start()

            result <- 0
            waited <- 0
            while waited < 500 && result == 0 {
                Sleep(10)
                if CyclicBarrierGetWaitingCount(barrier) == 1 {
                    result <- 1
                }
                waited <- waited + 1
            }

            t2 <- spawn(() -> {
                CyclicBarrierAwait(barrier)
            })
            t3 <- spawn(() -> {
                CyclicBarrierAwait(barrier)
            })

            t2.Start()
            t3.Start()
            t1.Join()
            t2.Join()
            t3.Join()
            CyclicBarrierDispose(barrier)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        ExecuteWithin(vm);

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(1, result);
    }

    [Fact]
    public void CyclicBarrier_Reusable_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            barrier <- CyclicBarrierCreate(2)
            counter <- AtomicIntCreate(0)

            func worker() -> void {
                for i in [1~3] {
                    AtomicIntIncrement(counter)
                    CyclicBarrierAwait(barrier)
                }
            }

            t1 <- spawn(worker)
            t2 <- spawn(worker)
            t1.Start()
            t2.Start()
            t1.Join()
            t2.Join()

            result <- AtomicIntGet(counter)
            CyclicBarrierDispose(barrier)
            AtomicIntDispose(counter)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        ExecuteWithin(vm);

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(6, result); // 2 workers * 3 iterations = 6
    }

    [Fact]
    public void CyclicBarrier_WithUsing_DisposesAutomatically()
    {
        // Arrange
        var code = @"
            using barrier <- CyclicBarrierCreate(1) {
                CyclicBarrierAwait(barrier)
                PrintLine(""Passed"")
            }
            PrintLine(""Disposed"")
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("Passed", lines[0]);
        Assert.Equal("Disposed", lines[1]);
    }

    [Fact]
    public void CyclicBarrier_PhaseCoordination_ExecutesCorrectly()
    {
        // Arrange：每个 worker 只写自己的轨迹列表，避免共享列表并发写；
        // 原子阶段计数校验「全体到达后 barrier 才放行」。
        var code = @"
            barrier <- CyclicBarrierCreate(3)
            e1 <- {}
            e2 <- {}
            e3 <- {}
            p1 <- AtomicIntCreate(0)
            p2 <- AtomicIntCreate(0)
            violations <- AtomicIntCreate(0)

            func worker(id:int, barrierId:int, events:list, phase1:int, phase2:int, violationCount:int) -> void {
                events.Add(""Phase1-"" + id.ToStr())
                AtomicIntIncrement(phase1)
                CyclicBarrierAwait(barrierId)
                if AtomicIntGet(phase1) != 3 {
                    AtomicIntIncrement(violationCount)
                }

                events.Add(""Phase2-"" + id.ToStr())
                AtomicIntIncrement(phase2)
                CyclicBarrierAwait(barrierId)
                if AtomicIntGet(phase2) != 3 {
                    AtomicIntIncrement(violationCount)
                }

                events.Add(""Phase3-"" + id.ToStr())
            }

            t1 <- spawn(worker, 1, barrier, e1, p1, p2, violations)
            t2 <- spawn(worker, 2, barrier, e2, p1, p2, violations)
            t3 <- spawn(worker, 3, barrier, e3, p1, p2, violations)

            t1.Start()
            t2.Start()
            t3.Start()
            t1.Join()
            t2.Join()
            t3.Join()

            ok <- e1.Count() == 3 && e2.Count() == 3 && e3.Count() == 3 && e1[0] == ""Phase1-1"" && e1[1] == ""Phase2-1"" && e1[2] == ""Phase3-1"" && e2[0] == ""Phase1-2"" && e2[1] == ""Phase2-2"" && e2[2] == ""Phase3-2"" && e3[0] == ""Phase1-3"" && e3[1] == ""Phase2-3"" && e3[2] == ""Phase3-3"" && AtomicIntGet(violations) == 0
            CyclicBarrierDispose(barrier)
            AtomicIntDispose(p1)
            AtomicIntDispose(p2)
            AtomicIntDispose(violations)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        ExecuteWithin(vm);

        // Assert
        var result = vm.GetGlobalVariable("ok");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(true, (bool)result);
    }

    [Fact]
    public void CyclicBarrier_ConcurrentSharedListAdds_NoLostWrites()
    {
        // Arrange：3 个 worker 并发向同一列表各 Add 200 个元素，Join 后必须为 600。
        // 该用例锁定 VM 原生 List.Add 的并发写安全（曾丢失更新导致 9→8）。
        var code = @"
            total <- 0
            failed <- 0

            func adder(id:int, results:list) -> void {
                for i in [1~200] {
                    results.Add(id.ToStr() + ""-"" + i.ToStr())
                }
            }

            for i in [1~20] {
                results <- {}

                t1 <- spawn(adder, 1, results)
                t2 <- spawn(adder, 2, results)
                t3 <- spawn(adder, 3, results)

                t1.Start()
                t2.Start()
                t3.Start()
                t1.Join()
                t2.Join()
                t3.Join()

                if results.Count() != 600 {
                    failed <- failed + 1
                }
                total <- total + 1
            }
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        ExecuteWithin(vm);

        // Assert
        Assert.Equal(20, vm.GetGlobalVariable("total"));
        Assert.Equal(0, vm.GetGlobalVariable("failed"));
    }

    [Fact]
    public void CyclicBarrier_SingleParticipant_PassesImmediately()
    {
        // Arrange
        var code = @"
            barrier <- CyclicBarrierCreate(1)
            PrintLine(""Before await"")
            CyclicBarrierAwait(barrier)
            PrintLine(""After await"")
            CyclicBarrierDispose(barrier)
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("Before await", lines[0]);
        Assert.Equal("After await", lines[1]);
    }

    [Fact]
    public void CyclicBarrier_StressTest_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            barrier <- CyclicBarrierCreate(5)
            counter <- AtomicIntCreate(0)

            func worker() -> void {
                for i in [1~10] {
                    AtomicIntIncrement(counter)
                    CyclicBarrierAwait(barrier)
                }
            }

            t1 <- spawn(worker)
            t2 <- spawn(worker)
            t3 <- spawn(worker)
            t4 <- spawn(worker)
            t5 <- spawn(worker)
            t1.Start()
            t2.Start()
            t3.Start()
            t4.Start()
            t5.Start()
            t1.Join()
            t2.Join()
            t3.Join()
            t4.Join()
            t5.Join()

            result <- AtomicIntGet(counter)
            CyclicBarrierDispose(barrier)
            AtomicIntDispose(counter)
        ";

        // Act
        var bytecodeFile = CompileHelper.CompileToBytecode(code);
        var vm = new VM(bytecodeFile);
        ExecuteWithin(vm);

        // Assert
        var result = vm.GetGlobalVariable("result");
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.Equal(50, result); // 5 workers * 10 iterations = 50
    }
}
