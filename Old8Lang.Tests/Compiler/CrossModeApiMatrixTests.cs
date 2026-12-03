using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// API 全量跨模式一致性矩阵回归测试（对照 Docs/API_REFERENCE.md）。
/// 覆盖全局函数、内建类型实例方法与标准库模块在 -f / -il / -vm 三模式下的一致性。
/// </summary>
[Collection("Sequential")]
public class CrossModeApiMatrixTests
{
    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "cross_mode_api", ilInterp);
        ilAction();

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new VM(bytecode).Execute();
    }

    [Fact]
    public void Api01_GlobalTypeConversionAndJson_ConsistentAcrossAllModes()
    {
        var tempJsonFile = Path.Combine(Path.GetTempPath(), $"old8_json_matrix_{Guid.NewGuid():N}.json");
        var escapedJsonPath = tempJsonFile.Replace("\\", "\\\\");

        try
        {
            // 三端一致的全量类型转换、Dict()/Len、Char 与扩展 JSON 函数
            var threeModeCode = $$"""
                Assert.Equal("Int", Type(42))
                Assert.Equal("Double", Type(3.14))
                Assert.Equal("String", Type("hi"))
                Assert.Equal("Bool", Type(true))
                Assert.Equal("List", Type({1, 2}))
                Assert.Equal("Dictionary", Type({"a": 1}))
                Assert.Equal("Null", Type(null))

                Assert.Equal(5, Len("hello"))
                Assert.Equal(3, Len({1, 2, 3}))
                Assert.Equal(2, Len({"a": 1, "b": 2}))

                emptyDict <- Dict()
                Assert.Equal(0, Len(emptyDict))
                Assert.Equal(0, emptyDict.Count())
                emptyDict.Add("k", 123)
                Assert.Equal(1, Len(emptyDict))
                Assert.Equal(1, emptyDict.Count())
                Assert.Equal(123, emptyDict["k"])

                Assert.Equal(42, Int("42"))
                Assert.Equal(3.5, Double("3.5"))
                Assert.True(Bool(1))
                Assert.Equal('A', Char(65))
                Assert.Equal('Z', Char("Z"))

                raw <- JsonSerialize({"name": "old8", "ver": 1})
                Assert.Contains(raw, "old8")
                Assert.True(JsonIsValid(raw))
                Assert.False(JsonIsValid("{invalid"))

                pretty <- JsonPrettify(raw)
                mini <- JsonMinify(pretty)
                Assert.True(JsonCompare(raw, mini))
                Assert.False(JsonCompare("{\"a\":1}", "{\"a\":2}"))
                Assert.Contains(JsonGetValue(raw, "name"), "old8")

                merged <- JsonMerge("{\"a\":1}", "{\"b\":2}")
                Assert.Equal("1", JsonGetValue(merged, "a").ToStr())
                Assert.Equal("2", JsonGetValue(merged, "b").ToStr())

                obj <- JsonDeserialize(raw)
                Assert.NotNull(obj)

                jsonPath <- "{{escapedJsonPath}}"
                JsonSerializeToFile({"ok": true, "n": 7}, jsonPath)
                loaded <- JsonDeserializeFromFile(jsonPath)
                Assert.NotNull(loaded)
                """;

            RunAllThreeModes(threeModeCode);
        }
        finally
        {
            if (File.Exists(tempJsonFile))
                File.Delete(tempJsonFile);
        }
    }

    [Fact]
    public void Api02_ReflectionAndTypeValueMethods_ConsistentAcrossAllModes()
    {
        const string code = """
            class Item {
                private secret:int <- 7
                public name:string

                func init(n:string) -> void {
                    this.name <- n
                }

                public func tag() -> string {
                    return "item:" + this.name
                }
            }

            it <- Item("book")
            Assert.Equal(7, GetField(it, "secret"))
            SetField(it, "secret", 99)
            Assert.Equal(99, GetField(it, "secret"))
            Assert.Equal("item:book", InvokeMethod(it, "tag", {}))

            it2 <- CreateInstance("Item", {"pen"})
            Assert.Equal("item:pen", it2.tag())

            // IsInstanceOf / HasMember / GetType / TypeOf 全三端一致校验
            Assert.True(IsInstanceOf(it, "Item"))
            Assert.False(IsInstanceOf(it, "OtherClass"))
            Assert.True(HasMember(it, "name"))
            Assert.True(HasMember(it, "secret"))
            Assert.True(HasMember(it, "tag"))
            Assert.False(HasMember(it, "missing"))

            tItem <- TypeOf(it)
            Assert.NotNull(tItem)
            Assert.True(tItem.IsClass())
            Assert.False(tItem.IsInterface())
            Assert.False(tItem.IsPrimitive())
            Assert.Contains(tItem.GetMethodNames().ToStr(), "tag")
            Assert.Contains(tItem.GetFieldNames().ToStr(), "name")

            tByName <- GetType("Item")
            Assert.NotNull(tByName)
            Assert.True(tByName.IsClass())
            Assert.False(tByName.IsInterface())
            Assert.False(tByName.IsPrimitive())

            tInt <- GetType("int")
            Assert.True(tInt.IsPrimitive())
            Assert.False(tInt.IsClass())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Api03_ConcurrencyPrimitivesAndUsing_ConsistentAcrossAllModes()
    {
        const string code = """
            // Mutex + using（非重入锁：锁定后再 TryLock 返回 false，解锁后返回 true）
            using mtx <- MutexCreate() {
                MutexLock(mtx)
                Assert.False(MutexTryLock(mtx, 10))
                MutexUnlock(mtx)
                Assert.True(MutexTryLock(mtx, 50))
                MutexUnlock(mtx)
            }

            // Semaphore + using
            using sem <- SemaphoreCreate(1, 2) {
                Assert.True(SemaphoreTryAcquire(sem, 50))
                SemaphoreRelease(sem)
            }

            // AtomicInt + using
            using ai <- AtomicIntCreate(10) {
                Assert.Equal(10, AtomicIntGet(ai))
                Assert.Equal(11, AtomicIntIncrement(ai))
                Assert.Equal(10, AtomicIntDecrement(ai))
                Assert.Equal(15, AtomicIntAdd(ai, 5))
                Assert.True(AtomicIntCompareAndSet(ai, 15, 20))
                Assert.False(AtomicIntCompareAndSet(ai, 15, 30))
                AtomicIntSet(ai, 7)
                Assert.Equal(7, AtomicIntGet(ai))
            }

            // Channel + using
            using ch <- ChannelCreateBounded(2) {
                Assert.True(ChannelTrySend(ch, 100, 50))
                ChannelSend(ch, 200)
                Assert.Equal(100, ChannelReceive(ch))
                Assert.Equal(200, ChannelReceive(ch))
                ChannelClose(ch)
            }

            // ReadWriteLock + using
            using rw <- ReadWriteLockCreate() {
                Assert.True(ReadLockTryAcquire(rw, 50))
                ReadLockRelease(rw)
                Assert.True(WriteLockTryAcquire(rw, 50))
                WriteLockRelease(rw)
            }

            // CountDownLatch + using
            using latch <- CountDownLatchCreate(1) {
                Assert.Equal(1, CountDownLatchGetCount(latch))
                CountDownLatchCountDown(latch)
                Assert.Equal(0, CountDownLatchGetCount(latch))
                Assert.True(CountDownLatchWaitTimeout(latch, 50))
            }

            // Process / Thread info
            Assert.Greater(GetProcessorCount(), 0)
            Assert.Greater(GetCurrentThreadId(), 0)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Api04_StringAndCharInstanceMethods_ConsistentAcrossAllModes()
    {
        const string code = """
            s <- "  Hello, Old8Lang!  "
            Assert.Equal("Hello, Old8Lang!", s.Trim())
            Assert.Equal("  Hello, Old8Lang!", s.TrimEnd())
            Assert.Equal("Hello, Old8Lang!  ", s.TrimStart())

            t <- "Hello World"
            Assert.Equal(11, t.Length())
            Assert.Equal("HELLO WORLD", t.ToUpper())
            Assert.Equal("hello world", t.ToLower())
            Assert.True(t.StartsWith("Hello"))
            Assert.True(t.EndsWith("World"))
            Assert.True(t.Contains("lo Wo"))
            Assert.Equal(6, t.IndexOf("World"))
            Assert.Equal("World", t.Substring(6, 5))
            Assert.Equal("Hello Old8", t.Replace("World", "Old8"))
            Assert.Equal("dlroW olleH", t.Reverse())

            parts <- "a,b,c".Split(",")
            Assert.Equal(3, parts.Count())
            Assert.Equal("b", parts[1])

            Assert.Equal("    7", "7".PadLeft(5))
            Assert.Equal("7    ", "7".PadRight(5))
            Assert.Equal("00007", "7".PadLeft(5, "0"))
            Assert.Equal("70000", "7".PadRight(5, "0"))
            Assert.Equal("00007", "7".PadLeft(5, '0'))
            Assert.Equal("70000", "7".PadRight(5, '0'))
            Assert.Equal("ababab", "ab".Repeat(3))

            b64 <- "Old8".ToBase64()
            Assert.Equal("Old8", b64.FromBase64())

            // Char 实例方法
            Assert.True('5'.IsDigit())
            Assert.True('A'.IsLetter())
            Assert.True('A'.IsUpper())
            Assert.True('a'.IsLower())
            Assert.True(' '.IsWhiteSpace())
            Assert.True('!'.IsPunctuation())
            Assert.Equal('a', 'A'.ToLower())
            Assert.Equal('A', 'a'.ToUpper())
            Assert.Equal(65, 'A'.ToInt())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Api05_ListArrayDictTupleInstanceMethods_ConsistentAcrossAllModes()
    {
        const string code = """
            // List + Generic 高阶方法
            lst <- {3, 1, 4, 1, 5}
            Assert.Equal(5, lst.Count())
            Assert.False(lst.IsEmpty())
            Assert.Equal(3, lst.First())
            Assert.Equal(5, lst.Last())
            Assert.Equal(14, lst.Sum())
            Assert.Equal(1, lst.Min())
            Assert.Equal(5, lst.Max())
            Assert.True(lst.Any((x:int) -> x == 4))
            Assert.True(lst.All((x:int) -> x > 0))

            doubled <- lst.Map((x:int) -> x * 2)
            Assert.Equal(6, doubled[0])
            evens <- {1, 2, 3, 4, 5, 6}.Filter((x:int) -> x % 2 == 0)
            Assert.Equal(3, evens.Count())
            Assert.Equal(12, evens.Reduce((a:int, b:int) -> a + b, 0))

            sorted <- lst.Sort()
            Assert.Equal(1, sorted[0])
            Assert.Equal(5, sorted[4])
            Assert.Equal(4, lst.Distinct().Count())
            Assert.Equal("1-2-3", {1, 2, 3}.Join("-"))
            Assert.Equal(2, {1, 2, 3, 4}.Take(2).Count())
            Assert.Equal(2, {1, 2, 3, 4}.Skip(2).Count())

            // Dictionary 实例方法
            d <- {"a": 1, "b": 2}
            d.Add("c", 3)
            Assert.Equal(3, d.Count())
            Assert.True(d.ContainsKey("b"))
            Assert.True(d.ContainsValue(3))
            Assert.Equal(2, d.GetValue("b"))
            Assert.Equal(99, d.GetOrElse("z", 99))
            d2 <- d.Merge({"d": 4})
            Assert.Equal(4, d2.Count())
            Assert.Equal(3, d.Count())
            d.Remove("a")
            Assert.False(d.ContainsKey("a"))

            // Array & Tuple 实例方法
            arr <- [10, 20, 30]
            Assert.Equal(3, arr.Length)
            Assert.Equal(20, arr.Get(1))
            arr.Set(1, 25)
            Assert.Equal(25, arr[1])
            Assert.Equal(3, arr.ToList().Count())

            tup <- (10, "hi", true)
            Assert.Equal(3, tup.Count())
            Assert.Equal("hi", tup.Get(1))
            Assert.Equal(3, tup.ToList().Count())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Api06_StandardLibraryModules_ConsistentAcrossAllModes()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"old8_api_matrix_{Guid.NewGuid():N}.txt");
        var escapedPath = tempFile.Replace("\\", "\\\\");

        try
        {
            var code = $$"""
                import "Math"
                import "File"
                import "Time"
                import "Csv"
                import "Crypto"
                import "Regex"
                import "OS"

                // Math
                Assert.Equal(4.0, Math.Sqrt(16.0))
                Assert.Equal(8.0, Math.Pow(2.0, 3.0))
                Assert.Equal(5.0, Math.Abs(-5.0))
                Assert.Equal(4.0, Math.Ceil(3.2))
                Assert.Equal(3.0, Math.Floor(3.9))
                Assert.Equal(120, Math.Factorial(5))
                Assert.Equal(5.0, Math.VectorMagnitude([3.0, 4.0]))
                Assert.Equal(11.0, Math.VectorDotProduct([1.0, 2.0], [3.0, 4.0]))

                // File
                path <- "{{escapedPath}}"
                File.FileWrite(path, "hello old8")
                Assert.True(File.FileExists(path))
                Assert.Equal("hello old8", File.FileRead(path))
                File.FileAppend(path, "!")
                Assert.Equal("hello old8!", File.FileRead(path))
                File.DeleteFile(path)
                Assert.False(File.FileExists(path))

                // Time
                ts <- Time.GetUnixTimeSeconds()
                Assert.Greater(ts, 1700000000)
                Assert.Greater(Time.GetLocalTime("yyyy-MM-dd").Length(), 0)
                Assert.Greater(Time.GetUtcTime("yyyy-MM-dd").Length(), 0)

                // Csv
                csvRow <- Csv.ParseCsvLine("alpha,beta,gamma", 44, 34)
                Assert.Equal(3, csvRow.Length)
                Assert.Equal("beta", csvRow[1])

                // Crypto
                h256 <- Crypto.Sha256Hash("old8lang")
                Assert.Equal(64, h256.Length())
                enc <- Crypto.Base64Encode("secret")
                Assert.Equal("secret", Crypto.Base64Decode(enc))
                xEnc <- Crypto.XorEncrypt("hello", "k")
                Assert.Equal("hello", Crypto.XorDecrypt(xEnc, "k"))

                // Regex
                Assert.True(Regex.RegexIsMatch("abc123", "^[a-z]+[0-9]+$", false))
                Assert.Equal("123", Regex.RegexMatch("abc123def", "[0-9]+", false))
                matches <- Regex.RegexMatches("a1b22c333", "[0-9]+", false)
                Assert.Equal(3, matches.Length)
                Assert.Equal("a#b#c", Regex.RegexReplace("a1b2c", "[0-9]", "#", false))

                // OS
                Assert.Greater(OS.OsInfo().Length(), 0)
                """;

            RunAllThreeModes(code);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
}
