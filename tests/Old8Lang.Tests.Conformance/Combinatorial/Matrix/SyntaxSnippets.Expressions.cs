namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

internal static partial class SyntaxSnippets
{
    private static SyntaxSnippet[] Expressions =>
    [
        new("SYN-LEX-001", "", "", "")
        {
            Scope = SnippetScope.FileHeader,
            ScopeReason = "文件头指令只能位于文件开头",
            ScopeAnchor = "Docs/Old8Lang_Grammar.md#21-文件头指令"
        },

        new("SYN-LEX-002", "", """
            // 注释
            PrintLine("a") // 行尾注释
            """, "a"),

        new("SYN-LEX-003", "", """
            _name1 <- 1
            变量 <- 2
            PrintLine(_name1 + 变量)
            """, "3"),

        new("SYN-LEX-004", "", """
            PrintLine(2147483647)
            PrintLine(1.5e3)
            """, """
            2147483647
            1500
            """),

        new("SYN-LEX-005", "", """
            PrintLine("a\tb" + "é")
            PrintLine('c')
            """, """
            a	bé
            c
            """),

        new("SYN-LEX-006", "", """
            PrintLine(null == null)
            PrintLine(true)
            """, """
            true
            true
            """),

        new("SYN-LEX-007", "", """
            name <- "x"
            PrintLine($"{name}:{1 + 1}")
            """, "x:2"),

        new("SYN-LEX-008", "#define FLAG", """
            #if FLAG
            PrintLine("on")
            #else
            PrintLine("off")
            #endif
            """, "on"),

        new("SYN-LEX-009", "", """
            get <- 1
            value <- 2
            PrintLine(get + value)
            """, "3"),

        new("SYN-LEX-010", "", """"
            text <- """
                a "b"
                """
            PrintLine(text)
            """", """
            a "b"
            """),

        new("SYN-OP-001", "", """
            PrintLine(2 + 3 * 4 - 7 % 4)
            PrintLine(2 ^ 3)
            """, """
            11
            8
            """),

        new("SYN-OP-002", "", """
            PrintLine(1 < 2)
            PrintLine(2 in [1, 2])
            PrintLine("a" is string)
            """, """
            true
            true
            true
            """),

        new("SYN-OP-003", "", """
            PrintLine(true and not false)
            PrintLine(true xor true)
            """, """
            true
            false
            """),

        new("SYN-OP-004", "", """
            n <- 1
            n++
            m <- n--
            PrintLine(m)
            PrintLine(n)
            """, """
            2
            1
            """),

        new("SYN-OP-005", "", """
            PrintLine(1 > 2 ? "y" : "n")
            """, "n"),

        new("SYN-OP-006", "", """
            nothing <- null
            PrintLine(nothing ?? 7)
            """, "7"),

        new("SYN-OP-007", """
            class Node {
                v <- 5
            }
            """, """
            node <- Node()
            empty <- null
            PrintLine(node.v)
            PrintLine(empty?.v)
            """, """
            5
            null
            """),

        new("SYN-OP-008", "", """
            items <- [1, 2, 3]
            items[1] <- 9
            PrintLine(items[1] + items[-1])
            """, "12"),

        new("SYN-OP-009", "", """
            total <- 1
            total +<- 2
            total *<- 5
            missing <- null
            missing ??<- 4
            PrintLine(total + missing)
            """, "19"),

        new("SYN-OP-010", "", """
            PrintLine(1 < 2 <= 2)
            PrintLine(3 > 2 > 2)
            """, """
            true
            false
            """),

        new("SYN-OP-011", """
            func size(x:string?):int {
                if x == null { return 0 }
                return x.Length()
            }
            """, """
            PrintLine(size("abc") + size(null))
            """, "3"),

        new("SYN-OP-012", "", "PrintLine(comptime 2 + 3)", "5"),

        new("SYN-OP-013", "", """
            count <- 1
            PrintLine(nameof(count))
            """, "count"),

        new("SYN-COL-001", "", """
            xs <- {1, 2}
            d <- {"k": 3}
            t <- (4, "z")
            PrintLine(xs)
            PrintLine(d["k"])
            PrintLine(t)
            """, """
            [1, 2]
            3
            (4, "z")
            """),

        new("SYN-COL-002", "", """
            xs <- [1, 2]
            PrintLine([0, ...xs, 3])
            """, "[0, 1, 2, 3]"),

        new("SYN-COL-003", "", """
            sum <- 0
            for n in [1~3] { sum <- sum + n }
            PrintLine(sum)
            """, "6"),

        new("SYN-COL-004", "", """
            xs <- [1, 2, 3, 4]
            PrintLine(xs[1:3])
            """, "[2, 3]"),

        new("SYN-COL-005", "", """
            (p, q) <- (1, 2)
            PrintLine(p + q)
            """, "3"),

        new("SYN-COL-006", """
            class Pt {
                a <- 1
                b <- 2
            }
            """, """
            {a: p, b: q} <- Pt()
            PrintLine(p + q)
            """, "3"),

        new("SYN-COL-007", "", """
            [head, ..tail] <- [1, 2, 3]
            PrintLine(head)
            PrintLine(tail)
            """, """
            1
            [2, 3]
            """),

        new("SYN-COL-008", "", """
            t <- (a: 1, b: 2)
            PrintLine(t.a + t.b)
            """, "3"),

        new("SYN-COL-009", "", """
            d <- {k: k * 2 for k in [1, 2]}
            PrintLine(d[2])
            """, "4"),

        new("SYN-COL-010", "", """
            base <- {"x": 1}
            d <- {...base, "y": 2}
            PrintLine(d["x"] + d["y"])
            """, "3"),

        new("SYN-COL-011", "", """
            s <- Set({1, 2, 2, 3})
            s.Add(4)
            PrintLine(s.Count)
            PrintLine(2 in s)
            for v in s { Print(v) }
            PrintLine("")
            """, """
            4
            true
            1234
            """),

        new("SYN-COL-012", "", """
            b <- Bytes.FromUtf8("hi")
            PrintLine(b.Length)
            PrintLine(b.ToHex())
            PrintLine((b + Bytes([33])).ToUtf8String())
            PrintLine(b[0])
            """, """
            2
            6869
            hi!
            104
            """),

        new("SYN-PAT-007", "", """
            PrintLine(switch 2 {
                case 1 | 2 | 3 -> "small"
                default -> "other"
            })
            if 5 is 1 | 5 { PrintLine("hit") }
            """, """
            small
            hit
            """)
    ];
}
