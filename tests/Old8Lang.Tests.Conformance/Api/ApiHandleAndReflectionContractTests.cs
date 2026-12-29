namespace Old8Lang.Tests.Conformance.Api;

/// <summary>逐条复核豁免时补上的用例：资源句柄、阻塞式获取、反射边界与参数个数。</summary>
[Trait("Category", "Conformance")]
public class ApiHandleAndReflectionContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        // 资源句柄是互不相同的整数，可以直接参与比较和传参。
        Contract.Ok("API-GLB-009-C3", "API-GLB-009:return_value_and_type", """
            a <- AtomicIntCreate(5)
            b <- AtomicIntCreate(5)
            PrintLine(a is int)
            PrintLine(a != b)
            PrintLine(AtomicIntGet(a))
            """, """
            true
            true
            5
            """),

        Contract.Ok("API-GLB-017-C3", "API-GLB-017:return_value_and_type", """
            PrintLine(CreateCancellationTokenSource() is int and CreateCancellationTokenSource() != CreateCancellationTokenSource())
            PrintLine(ChannelCreate() is int and ChannelCreate() != ChannelCreate())
            PrintLine(ChannelCreateBounded(1) is int and ChannelCreateBounded(1) != ChannelCreateBounded(1))
            PrintLine(CountDownLatchCreate(1) is int and CountDownLatchCreate(1) != CountDownLatchCreate(1))
            PrintLine(CyclicBarrierCreate(1) is int and CyclicBarrierCreate(1) != CyclicBarrierCreate(1))
            PrintLine(MutexCreate() is int and MutexCreate() != MutexCreate())
            PrintLine(ReadWriteLockCreate() is int and ReadWriteLockCreate() != ReadWriteLockCreate())
            PrintLine(SemaphoreCreate(1, 1) is int and SemaphoreCreate(1, 1) != SemaphoreCreate(1, 1))
            """, """
            true
            true
            true
            true
            true
            true
            true
            true
            """)
            .Also("API-GLB-021:return_value_and_type", "API-GLB-022:return_value_and_type", "API-GLB-032:return_value_and_type", "API-GLB-038:return_value_and_type", "API-GLB-044:return_value_and_type", "API-GLB-049:return_value_and_type", "API-GLB-057:return_value_and_type"),

        Contract.Ok("API-GLB-010-C3", "API-GLB-010:boundary", """
            h <- AtomicIntCreate(-2147483648)
            PrintLine(AtomicIntGet(h))
            AtomicIntSet(h, 2147483647)
            PrintLine(AtomicIntGet(h))
            """, """
            -2147483648
            2147483647
            """),

        // 阻塞式获取的边界：取完最后一个许可、同时持有多个读锁、释放后再写。
        Contract.Ok("API-GLB-058-C3", "API-GLB-058:boundary", """
            h <- SemaphoreCreate(2, 2)
            SemaphoreAcquire(h)
            SemaphoreAcquire(h)
            PrintLine(SemaphoreTryAcquire(h, 0))
            """, "false"),

        Contract.Ok("API-GLB-050-C3", "API-GLB-050:boundary", """
            h <- ReadWriteLockCreate()
            ReadLockAcquire(h)
            t <- spawn(() -> {
                ReadLockAcquire(h)
                ReadLockRelease(h)
                return "shared"
            })
            t.Start()
            PrintLine(t.Join())
            ReadLockRelease(h)
            WriteLockAcquire(h)
            w <- spawn(() -> ReadLockTryAcquire(h, 0))
            w.Start()
            PrintLine(w.Join())
            WriteLockRelease(h)
            """, """
            shared
            false
            """)
            .Also("API-GLB-052:boundary"),

        Contract.Ok("API-GLB-045-C3", "API-GLB-045:boundary", """
            h <- MutexCreate()
            MutexLock(h)
            w <- spawn(() -> MutexTryLock(h, 0))
            w.Start()
            PrintLine(w.Join())
            MutexUnlock(h)
            MutexLock(h)
            PrintLine("again")
            """, """
            false
            again
            """),

        // 反射的边界：没有成员的类、值为 null 的字段、没有参数的方法、未知名称。
        Contract.Ok("API-GLB-092-C3", "API-GLB-092:boundary", """
            class Empty { }
            info <- GetClassInfo(Empty())
            PrintLine(info["methods"].Count() + info["fields"].Count())
            PrintLine(info["baseClass"])
            PrintLine(GetTypeInfo("Empty")["fields"].Count())
            PrintLine("Empty" in GetAllTypes())
            PrintLine(CreateInstance("Empty", {}) is Empty)
            """, """
            0
            null
            0
            true
            true
            """)
            .Also("API-GLB-096:boundary", "API-GLB-091:boundary", "API-GLB-098:boundary"),

        Contract.Ok("API-GLB-100-C3", "API-GLB-100:boundary", """
            class P {
                x <- null
                func g() { return null }
            }
            p <- P()
            PrintLine(GetField(p, "x"))
            SetField(p, "x", 5)
            PrintLine(p.x)
            PrintLine(InvokeMethod(p, "g", {}))
            PrintLine(GetMemberInfo(p, "g")["type"])
            try {
                GetFunctionInfo("nothing")
            } catch e {
                PrintLine("unknown")
            }
            """, """
            null
            5
            null
            method
            unknown
            """)
            .Also("API-GLB-101:boundary", "API-GLB-102:boundary", "API-GLB-094:boundary", "API-GLB-093:boundary"),

        Contract.Ok("CMD-095-COUNT", "API-GLB-094:return_value_and_type", """
            class P {
                func g() { return null }
                func h(a, b) { return a }
            }
            PrintLine(GetMemberInfo(P(), "g")["parameterCount"])
            PrintLine(GetMemberInfo(P(), "h")["parameterCount"])
            """, """
            0
            2
            """)
            .KnownDefect("CMD-095", ExecutionMode.Vm),

        // 参数个数不符一律拒绝；错误码是否为语言级错误由 ApiArgumentMatrix 另行约束。
        Contract.Ok("API-GLB-017-C4", "API-GLB-017:invalid_args_negative", """
            rejected <- 0
            try { CreateCancellationTokenSource(1) } catch e { rejected <- rejected + 1 }
            try { GetProcessorCount(1) } catch e { rejected <- rejected + 1 }
            try { Dict(1) } catch e { rejected <- rejected + 1 }
            try { Clear(1) } catch e { rejected <- rejected + 1 }
            try { GetAllTypes(1) } catch e { rejected <- rejected + 1 }
            try { JsonSerialize() } catch e { rejected <- rejected + 1 }
            try { JsonIsValid() } catch e { rejected <- rejected + 1 }
            try { JsonCompare("1") } catch e { rejected <- rejected + 1 }
            try { HasMember("a") } catch e { rejected <- rejected + 1 }
            try { IsInstanceOf(1) } catch e { rejected <- rejected + 1 }
            try { TypeOf() } catch e { rejected <- rejected + 1 }
            try { CreateInstance("E") } catch e { rejected <- rejected + 1 }
            try { InvokeMethod(1, "x") } catch e { rejected <- rejected + 1 }
            try { GetEnv() } catch e { rejected <- rejected + 1 }
            try { Lock() } catch e { rejected <- rejected + 1 }
            try { Tuple(1) } catch e { rejected <- rejected + 1 }
            try { Type() } catch e { rejected <- rejected + 1 }
            PrintLine(rejected)
            """, "17")
            .Also("API-GLB-031:invalid_args_negative", "API-GLB-062:invalid_args_negative", "API-GLB-069:invalid_args_negative", "API-GLB-091:invalid_args_negative", "API-GLB-070:invalid_args_negative", "API-GLB-074:invalid_args_negative", "API-GLB-078:invalid_args_negative", "API-GLB-097:invalid_args_negative", "API-GLB-099:invalid_args_negative", "API-GLB-103:invalid_args_negative", "API-GLB-098:invalid_args_negative", "API-GLB-102:invalid_args_negative", "API-GLB-064:invalid_args_negative", "API-GLB-089:invalid_args_negative", "API-GLB-106:invalid_args_negative", "API-GLB-113:invalid_args_negative"),

        Contract.Ok("API-STC-012-C3", "API-STC-012:error_behavior", """
            try {
                Thread.Sleep("x")
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            try {
                Thread.Sleep(-5)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            rejected
            rejected
            """)
            .KnownDefect("CMD-086", ExecutionMode.Interpreter)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
