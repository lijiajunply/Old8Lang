namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

internal static partial class SyntaxSnippets
{
    private static SyntaxSnippet[] Flow =>
    [
        new("SYN-CTL-001", "", """
            v <- 1
            if true { v <- v + 1 }
            typed:int <- 5
            PrintLine(v + typed)
            """, "7"),

        new("SYN-CTL-002", "", """
            _ <- 5
            v <- 1
            del v
            v <- 2
            PrintLine(v)
            """, "2"),

        new("SYN-CTL-003", "", """
            v <- 2
            if v == 1 {
                PrintLine("one")
            } elif v == 2 {
                PrintLine("two")
            } else {
                PrintLine("other")
            }
            """, "two"),

        new("SYN-CTL-004", "", """
            sum <- 0
            for n <- 0, n < 3, n++ { sum <- sum + n }
            while sum < 5 { sum <- sum + 1 }
            PrintLine(sum)
            """, "5"),

        new("SYN-CTL-005", "", """
            for item in ["a", "b"] { PrintLine(item) }
            """, """
            a
            b
            """),

        new("SYN-CTL-006", "", """
            v <- "b"
            switch v {
                case "a" { PrintLine("A") }
                default { PrintLine("D") }
            }
            """, "D"),

        new("SYN-CTL-007", "", """
            for n in [1, 2, 3, 4] {
                if n == 2 { continue }
                if n == 4 { break }
                PrintLine(n)
            }
            """, """
            1
            3
            """),

        new("SYN-CTL-008", "", """
            n <- 0
            while n < 2
                invariant { 0 <= n and n <= 2 }
            {
                n <- n + 1
            }
            PrintLine(n)
            """, "2")
        {
            Scope = SnippetScope.SyncOnly,
            ScopeReason = "异步函数与生成器内不支持 while 循环不变量",
            ScopeAnchor = "Docs/Old8Lang_Grammar.md#96-规约算术入口快照循环不变量与-comptime"
        },

        new("SYN-PAT-001", "", """
            v <- 5
            PrintLine(switch v {
                case 1 -> "one"
                case n:int if n > 3 -> "big"
                default -> "other"
            })
            """, "big"),

        new("SYN-PAT-002", "", """
            PrintLine(switch [1, 2, 3] {
                case [] -> "empty"
                case [h, ..t] -> h.ToStr() + ":" + t.Count().ToStr()
            })
            """, "1:2"),

        new("SYN-PAT-003", "", "PrintLine([n * n for n in [1, 2, 3] if n > 1])", "[4, 9]"),

        new("SYN-PAT-004", "", """
            doubled <- (n * 2 for n in [1, 2])
            PrintLine(doubled.ToList())
            """, "[2, 4]"),

        new("SYN-PAT-005", "", "PrintLine(from n in [3, 1, 2] where n > 1 orderby n select n * 10)", "[20, 30]"),

        new("SYN-PAT-006", """
            func numbers() {
                yield 1
                yield 2
            }
            """, "for n in numbers() { PrintLine(n) }", """
            1
            2
            """),

        new("SYN-ERR-001", "", """
            try {
                throw ValueError("bad")
            } catch e:ValueError {
                PrintLine(e.Message)
            } finally {
                PrintLine("f")
            }
            """, """
            bad
            f
            """),

        new("SYN-ERR-002", """
            class Res {
                func Dispose() { PrintLine("closed") }
            }
            """, """
            using res <- Res() { PrintLine("in") }
            """, """
            in
            closed
            """),

        new("SYN-ERR-003", "", """
            defer { PrintLine("later") }
            PrintLine("now")
            """, "now")
        {
            DeferredOutput = "later",
            Scope = SnippetScope.FunctionBody,
            ScopeReason = "defer 只能出现在函数、方法或 lambda 体内",
            ScopeAnchor = "Docs/Old8Lang_Grammar.md#548-defer-语句延迟执行"
        },

        new("SYN-ERR-004", """
            async func load(n) {
                await Task.Delay(1)
                return n
            }
            """, """
            loaded <- await load(4)
            PrintLine(loaded)
            """, "4")
        {
            RejectsDeferred = true,
            ScopeReason = "defer 块内不允许 await，语法规定在解析期报 SYNTAX_ERROR",
            ScopeAnchor = "Docs/MODE_SUPPORT.md#8-异步编程"
        },

        new("SYN-ERR-005", """
            async func stream() {
                yield 1
                await Task.Delay(1)
                yield 2
            }
            """, "async for n in stream() { PrintLine(n) }", """
            1
            2
            """),

        new("SYN-ERR-006", "", """
            ch <- ChannelCreateBounded(1)
            select {
                case ch <- 7 -> { PrintLine("sent") }
                default -> { PrintLine("full") }
            }
            PrintLine(ChannelReceive(ch))
            ChannelDispose(ch)
            """, """
            sent
            7
            """),

        new("SYN-ERR-007", "func parse():Result<int, string> { return Result<int, string>.Ok(1) }", """
            parsed <-? parse()
            PrintLine(parsed)
            """, "1")
        {
            Scope = SnippetScope.ResultFunction,
            ScopeReason = "后缀传播只能用于显式返回 Result 的同步函数/方法或具名普通异步函数",
            ScopeAnchor = "Docs/Old8Lang_Grammar.md#94-result-传播"
        },

        new("SYN-ERR-008", """
            async func child() {
                await Task.Delay(1)
                PrintLine("child")
                return 1
            }
            """, """
            async scope {
                task1 <- child()
            }
            PrintLine("joined")
            """, """
            child
            joined
            """)
        {
            Scope = SnippetScope.AsyncFunction,
            ScopeReason = "async scope 只能在异步函数内使用",
            ScopeAnchor = "Docs/Old8Lang_Grammar.md#95-结构化并发与-await-using"
        },

        new("SYN-ERR-009", """
            async func closing() {
                PrintLine("closed")
                return 1
            }
            class AsyncRes {
                func DisposeAsync():any { return closing() }
            }
            """, """
            await using ares <- AsyncRes() { PrintLine("in") }
            PrintLine("out")
            """, """
            in
            closed
            out
            """)
        {
            Scope = SnippetScope.AsyncFunction,
            ScopeReason = "await using 只能在异步函数内使用",
            ScopeAnchor = "Docs/Old8Lang_Grammar.md#95-结构化并发与-await-using"
        },

        new("SYN-ERR-010", "", """
            m <- Mutex()
            m.Lock()
            m.Unlock()
            PrintLine(m.TryLock(10))
            m.Unlock()
            a <- AtomicInt(5)
            PrintLine(a.Increment())
            """, """
            true
            6
            """)
    ];
}
