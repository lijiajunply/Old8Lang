using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Semantics;

/// <summary>第二阶段 B1–B7 边界回归：三端一致、状态清理与字节码往返。</summary>
public class SemanticsTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunIl(string code)
    {
        var output = Capture(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "stage2_semantics", interpreter)();
        });

        const string compileBanner = "[编译信息] 编译成功";
        var bannerIndex = output.IndexOf(compileBanner, StringComparison.Ordinal);
        return bannerIndex < 0
            ? output
            : output[(bannerIndex + compileBanner.Length)..].TrimStart('\n', '\r', ' ');
    }

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static void AssertAllModes(string code, string expected)
    {
        expected = expected.Replace("\r\n", "\n");
        if (!expected.EndsWith('\n'))
            expected += "\n";
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void B1_Properties_CompoundGetterOnce_InitWriteAndComputedWriteRejected()
    {
        const string code = """
            class Counter {
                private _v:int <- 0
                private hits:int <- 0
                public id:int { get; init; }
                public v:int {
                    get {
                        this.hits <- this.hits + 1
                        return this._v
                    }
                    set { this._v <- value }
                }
                public computed:int => this._v * 2
                public func Hits():int -> this.hits
            }
            c <- Counter() { id <- 7 }
            c.v <- 5
            c.v +<- 3
            PrintLine(c.id.ToStr() + "/" + c.v.ToStr() + "/" + c.Hits().ToStr())
            try { c.id <- 9; PrintLine("bad-init") } catch (e) { PrintLine("init=" + e.Type) }
            try { c.computed <- 1; PrintLine("bad-computed") } catch (e) { PrintLine("computed=" + e.Type) }
            """;
        const string expected = """
            7/8/2
            init=InvalidOperationError
            computed=FieldNotDeclaredError
            """;

        AssertAllModes(code, expected);
    }

    [Fact]
    public void B1_ConstructorFailure_DoesNotLeaveInitGuardOpenForEscapedObject()
    {
        const string code = """
            class Escaper {
                public required x:int { get; init; }
                public func init() {
                    escaped <- this
                    throw ValueError("boom")
                }
            }
            escaped <- null
            try { Escaper(); PrintLine("bad-ctor") } catch (e) { PrintLine("ctor=" + e.Type) }
            try { escaped.x <- 3; PrintLine("write-ok") } catch (e) { PrintLine("write=" + e.Type) }
            """;
        const string expected = """
            ctor=ValueError
            write=InvalidOperationError
            """;

        AssertAllModes(code, expected);
    }

    [Fact]
    public void B2_MissingRequired_ConstructorSatisfiesRequired_AndSetterFailureStopsLaterInitializers()
    {
        const string missingCode = """
            class Conf {
                public required host:string { get; init; }
                public port:int { get; init; } <- 80
            }
            try { c <- Conf() { port <- 1 }; PrintLine("bad") } catch (e) { PrintLine("req=" + e.Type) }
            """;
        AssertAllModes(missingCode, "req=InvalidOperationError\n");

        const string ctorCode = """
            class C {
                public required host:string { get; init; }
                public func init(h:string) { this.host <- h }
            }
            c <- C("h")
            PrintLine(c.host)
            """;
        AssertAllModes(ctorCode, "h\n");

        const string orderCode = """
            holder <- [0, 0]
            class T {
                public a:int {
                    get { return 0 }
                    set {
                        holder[0] <- holder[0] + 1
                        throw ValueError("a")
                    }
                }
                public b:int {
                    get { return 0 }
                    set { holder[1] <- holder[1] + 1 }
                }
            }
            try { t <- T() { a <- 1, b <- 2 }; PrintLine("bad") } catch (e) { PrintLine(e.Type) }
            PrintLine(holder[0].ToStr() + "/" + holder[1].ToStr())
            """;
        AssertAllModes(orderCode, "ValueError\n1/0\n");
    }

    [Fact]
    public void B3_RecordIdentity_With_DictionaryKey_JsonAndDestructuring()
    {
        const string code = """
            record User(id:int, name:string) {
                public func Label():string -> this.name + "#" + this.id.ToStr()
            }
            record Other(id:int, name:string) {}
            record Box<T>(value:T) {}
            a <- User(1, "a")
            b <- User(1, "a")
            o <- Other(1, "a")
            PrintLine((a == b).ToStr() + "/" + (a == o).ToStr())
            c <- a with { name <- "b" }
            PrintLine(a.name + "/" + c.name + "/" + c.Label())
            m <- Dict()
            m[a] <- "va"
            m[o] <- "vo"
            PrintLine(m[b] + "/" + m[Other(1, "a")])
            (id, name) <- c
            PrintLine(id.ToStr() + ":" + name)
            g1 <- Box<int>(1)
            g2 <- Box<string>("1")
            PrintLine((g1 == Box<int>(1)).ToStr() + "/" + (g1 == g2).ToStr())
            json <- JsonSerialize(a)
            back <- JsonDeserializeRecord(json, User(0, ""))
            PrintLine((back == a).ToStr())
            try { JsonDeserializeRecord("{\"id\":1,\"name\":\"a\",\"extra\":2}", User(0, "")); PrintLine("bad-extra") }
            catch (e) { PrintLine("extra=" + e.Type) }
            try { JsonDeserializeRecord("{\"id\":1}", User(0, "")); PrintLine("bad-missing") }
            catch (e) { PrintLine("missing=" + e.Type) }
            try { JsonDeserializeRecord("{\"id\":null,\"name\":\"a\"}", User(0, "")); PrintLine("bad-null") }
            catch (e) { PrintLine("null=" + e.Type) }
            """;
        const string expected = """
            true/false
            a/b/b#1
            va/vo
            1:b
            true/false
            true
            extra=InvalidOperationError
            missing=InvalidOperationError
            null=InvalidOperationError
            """;

        AssertAllModes(code, expected);
    }

    [Fact]
    public void B4_NamedTuple_SpreadEvaluationOnce_DefaultsNamedAfterSpread_AndParams()
    {
        const string code = """
            count <- 0
            func makeArgs() -> array<int> {
                count <- count + 1
                return [2, 3]
            }
            func add(a:int, b:int, c:int, d:int):int -> a + b + c + d
            func addDefault(a:int, b:int, c: 100, d: 200):int -> a + b + c + d
            xs <- makeArgs()
            PrintLine(add(1, ...xs, d: 4).ToStr() + "/" + count.ToStr())
            PrintLine(addDefault(...[1, 2], d: 4).ToStr())
            func sumMany(first:int, params rest:array<int>) -> int {
                total <- first
                for item in rest { total <- total + item }
                return total
            }
            PrintLine(sumMany(...[1, 2, 3]).ToStr())
            func info(prefix:string) -> tuple { return (prefix: prefix + "!", age: 18) }
            u <- info("hi")
            func pick(t:tuple):string -> t.prefix + "/" + t.age.ToStr()
            (p, age) <- u
            PrintLine(pick(u) + "/" + p + "/" + age.ToStr())
            """;
        const string expected = """
            10/1
            107
            6
            hi!/18/hi!/18
            """;

        AssertAllModes(code, expected);
    }

    [Fact]
    public void B5_LazySequence_StableKeys_TakeZero_EmptySource_AndControlledRandomSource()
    {
        const string code = """
            keys <- 0
            func k1(x) { keys <- keys + 1; return x % 2 }
            func k2(x) { keys <- keys + 1; return x }
            data <- [3, 1, 2, 4, 1]
            ordered <- data.AsLazy().OrderBy(k1).ThenBy(k2)
            PrintLine(ordered.ToList().ToStr())
            PrintLine(keys.ToStr())
            count <- 0
            func tick(x) { count <- count + 1; return x }
            src <- [1, 2, 3].AsLazy().Select(tick)
            PrintLine(src.OrderBy((x) -> x).Take(0).ToList().ToStr() + "/" + count.ToStr())
            PrintLine(src.ToList().ToStr() + "/" + count.ToStr())
            empty <- [].AsLazy()
            PrintLine(empty.DistinctBy((x) -> x).ToList().ToStr())
            PrintLine(empty.CountBy((x) -> x).ToStr())
            PrintLine(empty.ToLookup((x) -> x, (x) -> x).ToStr())
            vals <- [null, false, 0, ""]
            PrintLine(vals.AsLazy().WhereNotNull().ToList().ToStr())
            """;
        const string expected = """
            [2, 4, 1, 1, 3]
            10
            []/0
            [1, 2, 3]/3
            []
            {}
            {}
            [false, 0, ""]
            """;

        AssertAllModes(code, expected);

        const string randomCode = """
            PrintLine([1, 2, 3].AsLazy().Random().ToStr())
            PrintLine([1, 2, 3].AsLazy().Shuffle().ToStr())
            """;
        const string randomExpected = "2\n[1, 3, 2]\n";
        using (LazySequenceRandom.UseControlledSource(_ => 1))
            Assert.Equal(randomExpected, RunInterpreter(randomCode));
        using (LazySequenceRandom.UseControlledSource(_ => 1))
            Assert.Equal(randomExpected, RunIl(randomCode));
        using (LazySequenceRandom.UseControlledSource(_ => 1))
            Assert.Equal(randomExpected, RunVm(randomCode));

        using (LazySequenceRandom.UseControlledSource(_ => 0))
            Assert.Equal("1\n[2, 3, 1]\n", RunInterpreter(randomCode));

        using (LazySequenceRandom.UseControlledSource(_ => 99))
            Assert.ThrowsAny<Exception>(() => RunInterpreter("[1, 2].AsLazy().Random()"));
    }

    [Fact]
    public void B5b_LazyToDictionaryAndToLookup_TwoSelectorsDuplicateAndGrouping_AllModes()
    {
        const string code = """
            data <- ["ant", "bee", "cat"]
            d <- data.AsLazy().ToDictionary((x) -> x[0].ToStr(), (x) -> x)
            PrintLine("dict:" + d["a"] + "/" + d["c"])
            groups <- ["ant", "ape", "bee"].AsLazy().ToLookup((x) -> x[0].ToStr(), (x) -> x)
            PrintLine("lookup:" + groups["a"].ToStr() + "/" + groups["b"].ToStr())
            try {
                dupData <- ["ant", "ape"]
                dupData.AsLazy().ToDictionary((x) -> x[0].ToStr(), (x) -> x)
                PrintLine("dup-WRONG")
            } catch (e) {
                PrintLine("dup:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            """;
        const string expected = """
            dict:ant/cat
            lookup:["ant", "ape"]/["bee"]
            dup:InvalidOperationError:INVALID_OPERATION_ERROR:ToDictionary 遇到重复键
            """;

        AssertAllModes(code, expected);

        // 单参调用不是承诺的签名：三模式均拒绝（各自沿用既有未找到方法诊断）。
        const string singleDictionary = "PrintLine([1, 2].AsLazy().ToDictionary((x) -> x).ToStr())";
        var interpreterError = Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => RunInterpreter(singleDictionary));
        Assert.Equal("ATTRIBUTE_ERROR", interpreterError.ErrorCode);
        var ilError = Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => RunIl(singleDictionary));
        Assert.Equal("INVALID_OPERATION_ERROR", ilError.ErrorCode);
        var vmError = Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => RunVm(singleDictionary));
        Assert.Equal("METHOD_NOT_FOUND_ERROR", vmError.ErrorCode);

        const string singleLookup = "PrintLine([1, 2].AsLazy().ToLookup((x) -> x).ToStr())";
        Assert.Equal("ATTRIBUTE_ERROR",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => RunInterpreter(singleLookup)).ErrorCode);
        Assert.Equal("INVALID_OPERATION_ERROR",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => RunIl(singleLookup)).ErrorCode);
        Assert.Equal("METHOD_NOT_FOUND_ERROR",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => RunVm(singleLookup)).ErrorCode);
    }

    [Fact]
    public void T34_Exec_DynamicCodeStringRunsOnlyInInterpreter_AllModes()
    {
        const string code = """
            Exec("PrintLine(\"exec-ran\")")
            exec("PrintLine(\"exec-lower\")")
            PrintLine("after-exec")
            """;

        Assert.Equal("exec-ran\nexec-lower\nafter-exec\n", RunInterpreter(code));
        Assert.Equal("after-exec\n", RunIl(code));
        Assert.Equal("after-exec\n", RunVm(code));

        const string nonString = "Exec(123)";
        Assert.Equal("TYPE_ERROR",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() => RunInterpreter(nonString)).ErrorCode);
        Assert.Equal("after\n", RunIl("Exec(123)\nPrintLine(\"after\")"));
        Assert.Equal("after\n", RunVm("Exec(123)\nPrintLine(\"after\")"));
    }

    [Fact]
    public void B6_TimeValues_FixedClockAndClear_NormalizationAndOldTimeAdapter()
    {
        const string code = """
            import Time
            DateTime.SetClock("2024-06-15T12:00:00+08:00")
            PrintLine(DateTime.Now().ToStr())
            PrintLine(DateTime.Today().ToStr())
            DateTime.ClearClock()
            PrintLine((DateTime.Now().Year > 2000).ToStr())
            t <- DateTime.Parse("2024-01-31T23:30:00-05:00", "offset")
            PrintLine(t.AddMonths(1).ToStr())
            PrintLine(t.ToUtc().ToStr())
            PrintLine(TimeSpan.FromSeconds(-90).Duration().TotalSeconds.ToStr())
            try { DateTime.Parse("2024-01-31T08:00:00", "offset"); PrintLine("bad-offset") }
            catch (e) { PrintLine("offset=" + e.Type) }
            PrintLine(Time.FormatOffset(DateTime.Parse("2024-01-01T08:00:00+08:00"), "yyyy-MM-dd HH:mm zzz"))
            PrintLine(Time.FromUnixTimeSeconds(0, "yyyy-MM-dd"))
            """;
        const string expected = """
            2024-06-15T12:00:00+08:00
            2024-06-15T00:00:00+08:00
            true
            2024-02-29T23:30:00-05:00
            2024-02-01T04:30:00+00:00
            90
            offset=ArgumentError
            2024-01-01 08:00 +08:00
            1970-01-01
            """;

        try
        {
            AssertAllModes(code, expected);
        }
        finally
        {
            RunInterpreter("DateTime.ClearClock()");
        }

        var after = RunInterpreter("PrintLine((DateTime.Now().Year > 2000).ToStr())");
        Assert.Equal("true\n", after);
    }

    [Fact]
    public void B7_TaskTimeoutAndRetry_OutcomesAreDistinct_AndOldThreadRetryStillWorks()
    {
        const string code = """
            count <- 0
            async func flaky() -> int {
                count <- count + 1
                if count < 3 { throw ValueError("boom") }
                return count
            }
            func alwaysRetry(e):bool -> true
            func neverRetry(e):bool -> false
            r1 <- await Task.Retry(flaky, attempts: 4, delay: 0, shouldRetry: alwaysRetry)
            PrintLine(r1.ToStr() + "/" + count.ToStr())
            count <- 0
            async func alwaysFail() -> int {
                count <- count + 1
                throw ValueError("bad")
            }
            try { await Task.Retry(alwaysFail, attempts: 3, delay: 0, shouldRetry: alwaysRetry) }
            catch (e) { PrintLine("exhaust=" + e.Type + "/" + count.ToStr()) }
            count <- 0
            try { await Task.Retry(alwaysFail, attempts: 5, delay: 0, shouldRetry: neverRetry) }
            catch (e) { PrintLine("deny=" + e.Type + "/" + count.ToStr()) }
            v <- await Task.FromResult(5).WithTimeout(0)
            PrintLine((v + 1).ToStr())
            try { await Task.Delay(150).WithTimeout(0) }
            catch (e) { PrintLine("timeout=" + e.Type) }
            try { Task.FromResult(1).WithTimeout(-1) }
            catch (e) { PrintLine("negative=" + e.Type) }
            try { await Task.Retry(alwaysFail, attempts: 0, delay: 0, shouldRetry: alwaysRetry) }
            catch (e) { PrintLine("attempts=" + e.Type) }
            """;
        const string expected = """
            3/3
            exhaust=ValueError/3
            deny=ValueError/1
            6
            timeout=TimeoutError
            negative=ArgumentError
            attempts=ArgumentError
            """;

        AssertAllModes(code, expected);
    }

    [Fact]
    public void Stage2_NamedTupleAndSpread_SurviveVersion23BytecodeRoundTrip()
    {
        const string code = """
            record User(id:int, name:string) {}
            func info(k:string) -> tuple { return (name: k, age: 2) }
            func add(a:int, b:int, c:int):int -> a + b + c
            u <- info("n")
            (name2, age) <- u
            PrintLine(u.name + "/" + name2 + "/" + age.ToStr())
            xs <- [2, 3]
            PrintLine(add(1, ...xs).ToStr())
            r <- User(1, "a") with { name <- "b" }
            PrintLine(r.name)
            """;
        const string expected = "n/n/2\n6\nb\n";

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            bytecode.WriteTo(writer);

        var bytes = stream.ToArray();
        Assert.Equal(new byte[] { 0x38, 0x44, 0x4C, 0x4F, 0x02, 0x00, 0x03, 0x00 }, bytes[..8]);

        BytecodeFile loaded;
        using (var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8))
            loaded = BytecodeFile.ReadFrom(reader);

        var userClass = Assert.Single(loaded.Classes, item => item.Name == "User");
        Assert.True(userClass.IsRecord);
        Assert.Equal(["id", "name"], userClass.RecordFields.Select(field => field.Name));
        Assert.Contains(loaded.Functions.SelectMany(function => function.Instructions), inst => inst.OpCode == OpCode.CallSpread);
        var output = Capture(() => new VM(loaded).Execute());
        Assert.Equal(expected, output);
    }
}
