using Old8Lang.Tests.Conformance.Api;

namespace Old8Lang.Tests.Conformance.Language.Collections;

/// <summary>W4：原生 Set&lt;T&gt; 与 Bytes 在三模式下的构造、运算、边界与宿主互操作契约。</summary>
[Trait("Category", "Conformance")]
public class SetAndBytesCrossModeTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("SYN-COL-011-N1", "SYN-COL-011:normal", """
            empty <- Set()
            PrintLine(empty.Count)
            s <- Set({1, 2, 2, 3})
            PrintLine(s.Count)
            PrintLine(Len(s))
            PrintLine(2 in s)
            PrintLine(9 in s)
            PrintLine(s.Contains(3))
            PrintLine(s.Add(4))
            PrintLine(s.Add(4))
            PrintLine(s.Remove(1))
            PrintLine(s.Remove(99))
            typed <- Set<int>()
            typed.Add(10)
            typed.Add(20)
            PrintLine(typed.Count)
            u <- s.Union(typed)
            PrintLine(u.Count)
            i <- s.Intersect(typed)
            PrintLine(i.Count)
            e <- s.Except(typed)
            PrintLine(e.Count)
            x <- s.SymmetricExcept(typed)
            PrintLine(x.Count)
            PrintLine(typed.IsSubsetOf(u))
            PrintLine(u.IsSupersetOf(typed))
            lst <- s.ToList()
            PrintLine(lst.Count)
            total <- 0
            for v in s { total <- total + v }
            PrintLine(total)
            PrintLine(s.AsLazy().Select((x:int) -> x * 2).ToList().Sum())
            PrintLine((Set({1, 2, 3}) == Set({3, 2, 1})).ToStr())
            PrintLine((Set({1, 2}) == Set({1, 3})).ToStr())
            nested <- Set({Set({1, 2}), Set({2, 1})})
            PrintLine(nested.Count)
            PrintLine(JsonSerialize(Set({5})).Contains("5"))
            s.Clear()
            PrintLine(s.Count)
            PrintLine(Set([1, 2, 3]).Count)
            """,
            "0\n3\n3\ntrue\nfalse\ntrue\ntrue\nfalse\ntrue\nfalse\n2\n5\n0\n3\n5\ntrue\ntrue\n3\n9\n18\ntrue\nfalse\n1\ntrue\n0\n3"),

        Contract.Ok("SYN-COL-012-N1", "SYN-COL-012:normal", """
            b <- Bytes.FromUtf8("Hello")
            PrintLine(b.Length)
            PrintLine(b.Count)
            PrintLine(b[0])
            PrintLine(b[-1])
            PrintLine(b.ToHex())
            PrintLine(b.ToBase64())
            PrintLine(b.ToUtf8String())
            PrintLine(b.ToUtf8())
            PrintLine(Len(b))
            h <- Bytes.FromHex("48656c6c6f")
            PrintLine((h == b).ToStr())
            PrintLine(Bytes.FromBase64("SGVsbG8=").ToUtf8String())
            PrintLine(Bytes.FromHex("48 65 6c 6c 6f").ToHex())
            l <- Bytes.FromList([1, 2, 3])
            PrintLine(l.Length)
            PrintLine(l[1])
            PrintLine(l[-1])
            PrintLine(l.Concat(Bytes([4, 5])).ToHex())
            PrintLine((l + Bytes([9])).ToList().Count)
            PrintLine(l[1:3].ToHex())
            PrintLine(l.Slice(1, 3).ToHex())
            PrintLine(l[3:0:-1].ToHex())
            PrintLine(l.ToList().Count)
            PrintLine(3 in l)
            PrintLine(9 in l)
            a <- Bytes.Alloc(4)
            PrintLine(a.ToHex())
            PrintLine(a[0])
            PrintLine(Bytes().Length)
            PrintLine(Bytes(5).Length)
            PrintLine(Bytes([7, 8]).ToHex())
            PrintLine(Bytes(b).ToUtf8String())
            total <- 0
            for v in b { total <- total + v }
            PrintLine(total)
            PrintLine(b.AsLazy().ToList().Count)
            PrintLine((Set({b, Bytes.FromUtf8("Hello"), l})).Count)
            PrintLine(JsonSerialize(l).Contains("2"))
            PrintLine((l[0] + l[1]).ToStr())
            """,
            "5\n5\n72\n111\n48656c6c6f\nSGVsbG8=\nHello\nHello\n5\ntrue\nHello\n48656c6c6f\n3\n2\n3\n" +
            "0102030405\n4\n0203\n0203\n0302\n3\ntrue\nfalse\n00000000\n0\n0\n5\n0708\nHello\n" +
            "500\n5\n2\ntrue\n3"),

        Contract.Ok("SYN-COL-012-N2", "SYN-COL-012:boundary", """
            try { Bytes.Alloc(-1) } catch e { print(e.GetType() + "|") }
            try { Bytes.FromList([256]) } catch e { print(e.GetType() + "|") }
            try { Bytes.FromList([-1]) } catch e { print(e.GetType() + "|") }
            try { Bytes.FromList([1.5]) } catch e { print(e.GetType() + "|") }
            try { Bytes.FromList(["a"]) } catch e { print(e.GetType() + "|") }
            try { Bytes.FromHex("zz") } catch e { print(e.GetType() + "|") }
            try { Bytes.FromBase64("@@") } catch e { print(e.GetType() + "|") }
            try { Bytes(1, 2) } catch e { print(e.GetType() + "|") }
            try { Bytes([1]).Concat(1) } catch e { print(e.GetType() + "|") }
            b <- Bytes([1, 2])
            try { x <- b[5] } catch e { print(e.GetType() + "|") }
            try { x <- b[-3] } catch e { print(e.GetType() + "|") }
            try { b[0] <- 9 } catch e { print(e.GetType() + "|") }
            try { b[0:1] <- Bytes([9]) } catch e { print(e.GetType() + "|") }
            PrintLine("")
            """,
            "ArgumentError|ArgumentError|ArgumentError|TypeError|TypeError|ArgumentError|ArgumentError|" +
            "ArgumentError|TypeError|IndexError|IndexError|InvalidOperationError|InvalidOperationError|"),

        Contract.Ok("SYN-COL-012-N3", "SYN-COL-012:interop", """
            import File
            import Crypto
            import Serialization
            b <- Bytes.FromUtf8("hello")
            p <- "o8-w4-bytes-interop.bin"
            if File.Exists(p) { File.Delete(p) }
            File.WriteAllBytes(p, b)
            r <- File.ReadAllBytes(p)
            PrintLine(Type(r).ToStr())
            PrintLine(r.Length.ToStr())
            PrintLine(Bytes(r).ToUtf8String())
            File.AppendAllBytes(p, [33])
            PrintLine(File.ReadAllBytes(p).Length.ToStr())
            File.WriteBytes(p, b)
            PrintLine(File.ReadBytes(p).Length.ToStr())
            File.AppendBytes(p, Bytes.FromUtf8("!"))
            PrintLine(Bytes(File.ReadAllBytes(p)).ToUtf8String())
            File.Delete(p)
            PrintLine(File.Exists(p))
            h <- Crypto.Sha256Bytes(b)
            PrintLine(Bytes(h).ToHex())
            PrintLine(Bytes(Crypto.Sha256Bytes([104, 101, 108, 108, 111])).ToHex())
            hk <- Crypto.HmacSha256Bytes(b, Bytes.FromUtf8("key"))
            PrintLine(Bytes(hk).ToHex())
            x <- Crypto.XorBytes(b, Bytes.FromUtf8("key"))
            PrintLine(Bytes(x).ToHex())
            PrintLine(Bytes(Crypto.XorBytes(x, Bytes.FromUtf8("key"))).ToUtf8String())
            PrintLine(Crypto.Base64EncodeBytes(b))
            PrintLine(Bytes(Crypto.Base64DecodeBytes("aGVsbG8=")).ToUtf8String())
            key <- Bytes.FromHex("000102030405060708090a0b0c0d0e0f")
            iv <- Bytes.FromHex("101112131415161718191a1b1c1d1e1f")
            ct <- Crypto.AesEncryptBytes(b, key, iv)
            PrintLine(ct.Length.ToStr())
            PrintLine(Bytes(Crypto.AesDecryptBytes(ct, key, iv)).ToUtf8String())
            bm <- Serialization.MsgPackSerialize(b)
            PrintLine(bm.Length.ToStr())
            PrintLine(Serialization.MsgPackToJson(b))
            PrintLine(Serialization.MsgPackDeserialize(bm).Length.ToStr())
            PrintLine(Serialization.DeepClone(7).ToStr())
            """,
            "Array\n5\nhello\n6\n5\nhello!\nfalse\n" +
            "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824\n" +
            "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824\n" +
            "9307b3b915efb5171ff14d8cb55fbcc798c6c0ef1456d66ded1a6aa723a58b7b\n" +
            "030015070a\nhello\naGVsbG8=\nhello\n16\nhello\n7\n\"aGVsbG8=\"\n5\n7"),

        Contract.Ok("SYN-COL-011-N2", "SYN-COL-011:boundary", """
            empty <- Set()
            PrintLine(empty.Count)
            PrintLine(empty.IsSubsetOf(Set({1})))
            PrintLine(empty.IsSupersetOf(empty))
            PrintLine(Set({1, 2}).Union(Set()).Count)
            PrintLine(Set().Intersect(Set({1})).Count)
            PrintLine(Set({1, 2}).SymmetricExcept(Set({1, 2})).Count)
            PrintLine(Set({1, 2}).IsSubsetOf(Set({1, 2})))
            PrintLine(Set({1, 2}).IsSupersetOf(Set({1, 2})))
            PrintLine(Set(["a", "a", "b"]).Count)
            PrintLine(Set(Set({1, 2})).Count)
            """,
            "0\ntrue\ntrue\n2\n0\n0\ntrue\ntrue\n2\n2"),

        Contract.Ok("SYN-COL-011-N3", "SYN-COL-011:effect_and_side_effect", """
            s <- Set({1, 2})
            u <- s.Union(Set({3}))
            PrintLine(s.Count)
            PrintLine(u.Count)
            lz <- s.AsLazy()
            s.Add(4)
            PrintLine(lz.ToList().Count)
            PrintLine(s.Count)
            PrintLine(s.Remove(4))
            PrintLine(s.Count)
            """,
            "2\n3\n3\n3\ntrue\n2"),

        Contract.Error("SYN-COL-011-E1", "SYN-COL-011:negative_syntax", """
            s <- Set(
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-COL-012-N4", "SYN-COL-012:effect_and_side_effect", """
            b <- Bytes.FromUtf8("ab")
            alias <- b
            extended <- b.Concat(Bytes([99]))
            PrintLine(b.ToUtf8String())
            PrintLine(extended.ToHex())
            PrintLine(alias.ToUtf8String())
            lst <- b.ToList()
            lst.Add(100)
            PrintLine(b.Length)
            PrintLine(b.ToBase64())
            """,
            "ab\n616263\nab\n2\nYWI="),

        Contract.Error("SYN-COL-012-E1", "SYN-COL-012:negative_syntax", """
            b <- Bytes(
            """, code: "SYNTAX_ERROR", line: 1, stage: ExecutionStage.Parse),

        Contract.Ok("SYN-COL-011-T1", "SYN-COL-011:boundary", """
            s <- Set<int>()
            try { s.Add("bad"); PrintLine("ADDED") } catch e { PrintLine(e.GetType()) }
            PrintLine(s.Count)
            try { x <- Set<int>({"bad"}); PrintLine("CREATED") } catch e { PrintLine(e.GetType()) }
            try { x <- Set<int>(1, 2); PrintLine("CREATED") } catch e { PrintLine(e.GetType()) }
            try { u <- Set<int>({1}).Union({"bad"}); PrintLine("UNION") } catch e { PrintLine(e.GetType()) }
            PrintLine(Set<int>({1}).Union({2}).Count)
            try { x <- Set<int>({1}).SymmetricExcept({"bad"}); PrintLine("SYM") } catch e { PrintLine(e.GetType()) }
            PrintLine(Set<int>({1}).SymmetricExcept({2}).Count)
            """, "TypeError\n0\nTypeError\nArgumentError\nTypeError\n2\nTypeError\n2"),

        Contract.Ok("SYN-COL-012-SLICE", "SYN-COL-012:normal", """
            b <- Bytes.FromList([1, 2, 3, 4])
            PrintLine(b.Slice(3, 0, -1).ToHex())
            PrintLine(b.Slice(0, 4, 2).ToHex())
            PrintLine(b.Slice(start: 1, end: 3).ToHex())
            PrintLine(b.Slice(start: 0, end: 4, step: 2).ToHex())
            """, "040302\n0103\n0203\n0103")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void SetAndBytes_PassAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void Bytes_HostInterop_WebSocketSendBinary_AllModes()
    {
        using var server = new HostInteropLoopbackServer();
        var code = $$"""
            import Net
            log <- {}
            func Wait(call) {
                task <- call()
                try {
                    task.Wait()
                } catch e {
                    return false
                }
                return true
            }
            c <- Net.WebSocketClient("ws://127.0.0.1:{{server.Port}}/")
            c.SetBinaryMessageReceivedHandler((data) -> { log.Add(data) })
            Wait(() -> c.ConnectAsync())
            Wait(() -> c.SendBinaryAsync(Bytes.FromHex("0300ff01")))
            for n in [1~500] {
                if log.Count() >= 1 { break }
                Thread.Sleep(10)
            }
            first <- log[0]
            PrintLine(first.Length)
            PrintLine(first[0])
            PrintLine(first[2])
            Wait(() -> c.SendBinaryAsync(Bytes.FromList([7, 8])))
            for n in [1~500] {
                if log.Count() >= 2 { break }
                Thread.Sleep(10)
            }
            PrintLine(log[1].ToStr())
            PrintLine(Wait(() -> c.SendBinaryAsync(Bytes())))
            for n in [1~500] {
                if log.Count() >= 3 { break }
                Thread.Sleep(10)
            }
            PrintLine(log.Count())
            """;
        Assert.Equal("4\n3\n255\n[7, 8]\ntrue\n3",
            MigratedConformanceBridge.VerifyAllModesAgree(code).Trim());
    }
}
