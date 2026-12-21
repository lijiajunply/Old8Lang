using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.AdvancedSemantics;

/// <summary>
/// 第四阶段 E1：联合类型名义标签身份、泛型构造、匹配、跨模块与严格持久格式的三端矩阵。
/// </summary>
public class UnionCrossModeTests
{
    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }
        finally
        {
            TestOutput.SetOut(original);
        }
    }

    private static string NormalizeIl(string output)
    {
        var lines = output.Split('\n');
        return string.Join('\n', lines
            .Where(line => !line.StartsWith("[编译信息]") && !line.StartsWith("[DEBUG]"))
            .TakeWhile(line => !line.StartsWith("------------------")))
            .Trim();
    }

    private static string NormalizeVm(string output) =>
        string.Join('\n', output.Split('\n').TakeWhile(line => !line.StartsWith("------------------"))).Trim();

    private static void AssertAllModesInWorkspace(
        string expected,
        string mainCode,
        params (string Name, string Code)[] files)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-stage4-union-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        // 临时工作区模拟带包名的项目根，使 JSON 外部声明身份使用稳定的项目命名空间与相对路径。
        File.WriteAllText(Path.Combine(tempDir, "o8package.json"),
            "{\"name\":\"o8-stage4-test\",\"version\":\"1.0.0\"}");
        try
        {
            foreach (var (name, code) in files)
            {
                var nestedPath = Path.Combine(tempDir, name);
                var parentDirectory = Path.GetDirectoryName(nestedPath);
                if (!string.IsNullOrEmpty(parentDirectory))
                    Directory.CreateDirectory(parentDirectory);
                File.WriteAllText(nestedPath, code);
            }
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);

            var interpreter = Capture(() =>
            {
                var interp = new LangInterpreter();
                interp.Build(mainCode, mainPath).Run(interp.Manager);
            });
            Assert.Equal(expected, interpreter);

            var il = Capture(() =>
            {
                var interp = new LangInterpreter();
                Old8Lang.Compiler.Compiler.Compile(interp.Build(mainCode, mainPath), mainPath, interp)();
            });
            Assert.Equal(expected, NormalizeIl(il));

            var vm = Capture(() =>
            {
                var interp = new LangInterpreter();
                var bytecode = new BytecodeCompiler().Compile(interp.Build(mainCode, mainPath));
                new VM(bytecode, baseDirectory: tempDir).Execute();
            });
            Assert.Equal(expected, NormalizeVm(vm));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static (string Interpreter, string Il, string Vm) RunModesAtPath(
        string mainCode, string mainPath, string workspaceDirectory)
    {
        var interpreter = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(mainCode, mainPath).Run(interp.Manager);
        });

        var il = Capture(() =>
        {
            var interp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interp.Build(mainCode, mainPath), mainPath, interp)();
        });

        var vm = Capture(() =>
        {
            var interp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interp.Build(mainCode, mainPath));
            new VM(bytecode, baseDirectory: workspaceDirectory).Execute();
        });

        return (interpreter, NormalizeIl(il), NormalizeVm(vm));
    }

    private static void AssertAllModesAtPath(string expected, string mainCode, string mainPath, string workspaceDirectory)
    {
        var (interpreter, il, vm) = RunModesAtPath(mainCode, mainPath, workspaceDirectory);
        Assert.Equal(expected, interpreter);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    private static void AssertAllModes(string expected, string code) =>
        AssertAllModesInWorkspace(expected, code);

    [Fact]
    public void IdentityEqualityHashAndGenericPayload_AllModes()
    {
        const string code = """
            union LoadState<T> {
                Idle
                Busy(mark: int)
                Done(value: T)
            }
            a <- LoadState<string>.Done("x")
            b <- LoadState<string>.Done("x")
            c <- LoadState<string>.Done("y")
            d <- LoadState<string>.Idle
            e <- LoadState<int>.Done(1)
            f <- LoadState<int>.Done(1)
            g <- LoadState<string>.Idle
            h <- LoadState<int>.Idle
            PrintLine("same:" + (a == b).ToStr())
            PrintLine("diffval:" + (a == c).ToStr())
            PrintLine("difftag:" + (a == d).ToStr())
            PrintLine("samegeneric:" + (e == f).ToStr())
            PrintLine("diffgeneric:" + (g == h).ToStr())
            PrintLine("nested:" + (Result<int, string>.Ok(3) == Result<int, string>.Ok(3)).ToStr())
            PrintLine("nesteddiff:" + (Result<int, string>.Ok(3) == Result<int, string>.Err("e")).ToStr())
            PrintLine("nestedgeneric:" + (Result<int, string>.Ok(3) == Result<string, string>.Ok("3")).ToStr())
            PrintLine("hashsame:" + (a.ToHash() == b.ToHash()).ToStr())
            PrintLine("hashdiffgeneric:" + (g.ToHash() != h.ToHash()).ToStr())
            m <- Dict()
            m[a] <- "va"
            m[e] <- "ve"
            PrintLine("map:" + m[b] + "/" + m[f])
            """;
        const string expected = """
            same:true
            diffval:false
            difftag:false
            samegeneric:true
            diffgeneric:false
            nested:true
            nesteddiff:false
            nestedgeneric:false
            hashsame:true
            hashdiffgeneric:true
            map:va/ve
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void SwitchPatternsGenericAndFailureDoNotWriteCaptures_AllModes()
    {
        const string code = """
            union State<T> {
                Idle
                Held(value: T)
                Failed(reason: string)
            }
            func Describe(state: State<string>) -> string {
                return switch state {
                    case State.Idle -> "idle"
                    case State.Held(x) -> "held:" + x
                    case State.Failed(reason) -> "failed:" + reason
                }
            }
            PrintLine(Describe(State<string>.Held("ok")))
            PrintLine(Describe(State<string>.Failed("bad")))
            PrintLine(Describe(State<string>.Idle))
            out <- switch State<int>.Held(1) {
                case State<string>.Held(x) -> "matched:" + x
                default -> "outer:" + "keep"
            }
            PrintLine(out)
            y <- "keep2"
            out2 <- switch State<string>.Held("v") {
                case State<int>.Held(y) -> "matched"
                default -> "outer2:" + y
            }
            PrintLine(out2)
            """;
        const string expected = """
            held:ok
            failed:bad
            idle
            outer:keep
            outer2:keep2
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void CrossModuleAliasAndSelectiveImportKeepNominalIdentity_AllModes()
    {
        const string modelA = """
            union State {
                Ready
                Held(value: string)
            }
            func fromA() -> State {
                return State.Held("a")
            }
            """;
        const string modelB = """
            union State {
                Ready
                Held(value: string)
            }
            func fromB() -> State {
                return State.Held("a")
            }
            """;
        const string aliasMain = """
            import "./a.old8" as A
            import "./b.old8" as B
            fa <- A.fromA()
            fb <- B.fromB()
            local <- A.State.Held("a")
            PrintLine("sameDecl:" + (fa == local).ToStr())
            PrintLine("diffDecl:" + (fa == fb).ToStr())
            PrintLine("hash:" + (fa.ToHash() == local.ToHash()).ToStr())
            m <- Dict()
            m[local] <- "hit"
            PrintLine("map:" + (m[fa] ?? "miss"))
            PrintLine("switch:" + switch fb {
                case A.State.Held(x) -> "wrong"
                case B.State.Held(x) -> "b:" + x
            })
            PrintLine("nullary=" + (A.State.Ready == B.State.Ready).ToStr())
            """;
        const string expected = """
            sameDecl:true
            diffDecl:false
            hash:true
            map:hit
            switch:b:a
            nullary=false
            """;
        AssertAllModesInWorkspace(expected, aliasMain, ("a.old8", modelA), ("b.old8", modelB));

        const string selectiveMain = """
            import { State as AState, fromA } from "./a.old8"
            import { State as BState, fromB } from "./b.old8"
            fa <- fromA()
            fb <- fromB()
            local <- AState.Held("a")
            PrintLine("sameDecl:" + (fa == local).ToStr())
            PrintLine("diffDecl:" + (fa == fb).ToStr())
            PrintLine("switch:" + switch fb {
                case AState.Held(x) -> "wrong"
                case BState.Held(x) -> "b:" + x
            })
            """;
        const string selectiveExpected = """
            sameDecl:true
            diffDecl:false
            switch:b:a
            """;
        AssertAllModesInWorkspace(selectiveExpected, selectiveMain,
            ("a.old8", modelA), ("b.old8", modelB));
    }

    [Fact]
    public void JsonStrictUnionFormatAndLegacyErrors_AllModes()
    {
        const string code = """
            union State<T> {
                Idle
                Held(value: T)
            }
            s <- State<string>.Held("x")
            j <- JsonSerialize(s)
            PrintLine(j)
            r <- JsonDeserializeRecord(j, State<string>.Idle)
            PrintLine("roundtrip:" + (r == s).ToStr())
            func decode(text) -> string {
                try {
                    res <- JsonDeserializeRecord(text, State<string>.Idle)
                    return "ok:" + res.ToStr()
                } catch (e) {
                    return "err:" + typeof(e).Name
                }
            }
            PrintLine(decode(j))
            PrintLine(decode("{\"$union\":\"State\",\"$tag\":\"Unknown\"}"))
            PrintLine(decode("{\"$union\":\"State\",\"$tag\":\"Held\"}"))
            PrintLine(decode("{\"$union\":\"Other\",\"$tag\":\"Idle\"}"))
            PrintLine(decode("{\"$union\":\"State\",\"$tag\":\"Idle\",\"extra\":1}"))
            PrintLine(decode("{\"$union\":\"State\",\"$tag\":\"Held\",\"$payload\":{\"value\":\"x\",\"bad\":1}}"))
            PrintLine(decode("{\"$union\":\"State\",\"$tag\":\"Held\",\"$payload\":{}}"))
            """;
        const string expected = """
            {
              "$union": "State",
              "$unionId": "union:project:o8-stage4-test:main.old8:1:0:State",
              "$typeArgs": [
                "string"
              ],
              "$tag": "Held",
              "$payload": {
                "value": "x"
              }
            }
            roundtrip:true
            ok:State.Held("x")
            err:InvalidOperationError
            err:InvalidOperationError
            err:InvalidOperationError
            err:InvalidOperationError
            err:InvalidOperationError
            err:InvalidOperationError
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void UnionInternalInitGuard_RejectsForgedStateAndReinit_AllModes()
    {
        const string code = """
            union State {
                Idle
                Done(value: int)
            }
            union Load<T> {
                Idle
                Done(value: T)
            }
            class Plain {
                value: int <- 0
                func init(v: int) { this.value <- v }
            }
            func stateError(factory) -> string {
                try {
                    x <- factory()
                    return "ok:" + x.ToStr()
                } catch (e) {
                    return "err:" + typeof(e).Name
                }
            }
            PrintLine("unknown:" + stateError(() -> State("Unknown", 7)))
            PrintLine("idleExtra:" + stateError(() -> State("Idle", 7)))
            PrintLine("doneType:" + stateError(() -> State("Done", "str")))
            PrintLine("validDirect:" + State("Done", 6).ToStr())
            PrintLine("factory:" + State.Idle.ToStr() + "/" + State.Done(5).ToStr())
            x <- State.Done(3)
            try {
                x.init("Done", 9)
                PrintLine("reinit:accepted")
            } catch (e) {
                PrintLine("reinit:" + typeof(e).Name)
            }
            PrintLine("after:" + x.ToStr())
            PrintLine("genericUnknown:" + stateError(() -> Load<string>("Unknown", "x")))
            PrintLine("genericWrong:" + stateError(() -> Load<string>("Done", 7)))
            PrintLine("genericOk:" + Load<string>.Done("y").ToStr())
            p <- Plain(5)
            PrintLine("plain:" + p.value.ToStr())
            """;
        const string expected = """
            unknown:err:TypeError
            idleExtra:err:TypeError
            doneType:err:TypeError
            validDirect:State.Done(6)
            factory:State.Idle/State.Done(5)
            reinit:TypeError
            after:State.Done(3)
            genericUnknown:err:TypeError
            genericWrong:err:TypeError
            genericOk:Load.Done("y")
            plain:5
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void JsonIdentity_DistinguishesDeclarationAndGenericIdentity_AllModes()
    {
        const string model = """
            union State<T> {
                Idle
                Done(value: T)
            }
            """;
        const string main = """
            import "./a.old8" as A
            import "./b.old8" as B
            x <- A.State<string>.Done("ok")
            j <- JsonSerialize(x)
            PrintLine(j)
            PrintLine("same:" + (JsonDeserializeRecord(j, A.State<string>.Idle) == x).ToStr())
            func decode(text, template) -> string {
                try {
                    r <- JsonDeserializeRecord(text, template)
                    return "ok:" + r.ToStr()
                } catch (e) {
                    return "err:" + typeof(e).Name
                }
            }
            PrintLine("crossDecl:" + decode(j, B.State<string>.Idle))
            PrintLine("wrongGeneric:" + decode(j, A.State<int>.Idle))
            PrintLine("legacy:" + decode("{\"$union\":\"State\",\"$tag\":\"Done\",\"$payload\":{\"value\":\"ok\"}}", A.State<string>.Idle))
            PrintLine("wrongJsonArgs:" + decode("{\"$union\":\"State\",\"$unionId\":\"union:project:o8-stage4-test:a.old8:1:0:State\",\"$typeArgs\":[\"int\"],\"$tag\":\"Done\",\"$payload\":{\"value\":1}}", A.State<string>.Idle))
            """;
        const string expected = """
            {
              "$union": "State",
              "$unionId": "union:project:o8-stage4-test:a.old8:1:0:State",
              "$typeArgs": [
                "string"
              ],
              "$tag": "Done",
              "$payload": {
                "value": "ok"
              }
            }
            same:true
            crossDecl:err:InvalidOperationError
            wrongGeneric:err:InvalidOperationError
            legacy:err:InvalidOperationError
            wrongJsonArgs:err:InvalidOperationError
            """;
        AssertAllModesInWorkspace(expected, main, ("a.old8", model), ("b.old8", model));
    }

    [Fact]
    public void GenericExplicitArguments_ValidNullAndCatchableMismatch_AllModes()
    {
        const string code = """
            union Load<T> {
                Done(value: T)
                Empty
            }
            class Box<T> {
                v:T <- null
                func init(v:T) { this.v <- v }
            }
            func ident<T>(x:T) -> T {
                return x
            }
            PrintLine("valid-load:" + Load<string>.Done("ok").ToStr())
            PrintLine("valid-box:" + Box<int>(2).v.ToStr())
            PrintLine("valid-fn:" + ident<int>(3).ToStr())
            PrintLine("valid-null-result:" + Result<any, string>.Ok(null).IsSuccess().ToStr())
            try {
                x <- Load<string>.Done(7)
                PrintLine("load-int:ok:" + x.ToStr())
            } catch (e) { PrintLine("load-int:" + typeof(e).Name) }
            try {
                x <- Load<int>.Done("bad")
                PrintLine("load-str:ok:" + x.ToStr())
            } catch (e) { PrintLine("load-str:" + typeof(e).Name) }
            try {
                x <- Result<int, string>.Err(ValueError("kept"))
                PrintLine("result-lang:ok:" + x.IsFailure().ToStr())
            } catch (e) { PrintLine("result-lang:" + typeof(e).Name) }
            try {
                x <- Result<int, string>.Ok("str")
                PrintLine("result-ok:ok:" + x.GetOrNull())
            } catch (e) { PrintLine("result-ok:" + typeof(e).Name) }
            try {
                x <- Box<string>(7)
                PrintLine("box-int:ok:" + x.v.ToStr())
            } catch (e) { PrintLine("box-int:" + typeof(e).Name) }
            try {
                x <- ident<int>("nope")
                PrintLine("fn-str:ok:" + x.ToStr())
            } catch (e) { PrintLine("fn-str:" + typeof(e).Name) }
            """;
        const string expected = """
            valid-load:Load.Done("ok")
            valid-box:2
            valid-fn:3
            valid-null-result:true
            load-int:TypeError
            load-str:TypeError
            result-lang:TypeError
            result-ok:TypeError
            box-int:TypeError
            fn-str:TypeError
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void CrossModuleGenericUnionAliasAndSelectiveImport_AllModes()
    {
        const string modelA = """
            union LoadState<T> {
                Idle
                Done(value: T)
            }
            func fromA() -> LoadState<string> {
                return LoadState<string>.Done("a")
            }
            """;
        const string modelB = """
            union LoadState<T> {
                Idle
                Done(value: T)
            }
            func fromB() -> LoadState<string> {
                return LoadState<string>.Done("a")
            }
            """;
        const string main = """
            import "./a.old8" as A
            import { LoadState as BState, fromB } from "./b.old8"
            fa <- A.fromA()
            fb <- fromB()
            local <- A.LoadState<string>.Done("a")
            other <- A.LoadState<int>.Done(1)
            PrintLine("sameDecl:" + (fa == local).ToStr())
            PrintLine("diffDecl:" + (fa == fb).ToStr())
            PrintLine("diffGeneric:" + (A.LoadState<string>.Idle == A.LoadState<int>.Idle).ToStr())
            PrintLine("event:" + (A.LoadState<string>.Idle == BState<string>.Idle).ToStr())
            PrintLine("switch:" + switch fb {
                case A.LoadState.Done(x) -> "wrong"
                case BState.Done(x) -> "b:" + x
            })
            PrintLine("fmt:" + other.ToStr())
            """;
        const string expected = """
            sameDecl:true
            diffDecl:false
            diffGeneric:false
            event:false
            switch:b:a
            fmt:LoadState.Done(1)
            """;
        AssertAllModesInWorkspace(expected, main, ("a.old8", modelA), ("b.old8", modelB));
    }

    [Fact]
    public void JsonIdentity_DistinguishesFullPathsAndProjectNamespaces_AllModes()
    {
        const string model = """
            union State<T> {
                Idle
                Done(value: T)
            }
            """;
        const string sameRootMain = """
            import "./one/lib/state.old8" as A
            import "./two/lib/state.old8" as B
            x <- A.State<string>.Done("ok")
            j <- JsonSerialize(x)
            PrintLine(j)
            PrintLine("runtimeEq:" + (x == B.State<string>.Done("ok")).ToStr())
            PrintLine("sameDecl:" + (JsonDeserializeRecord(j, A.State<string>.Idle) == x).ToStr())
            func decode(text, template) -> string {
                try {
                    r <- JsonDeserializeRecord(text, template)
                    return "ok:" + r.ToStr()
                } catch (e) {
                    return "err:" + typeof(e).Name
                }
            }
            PrintLine("crossDir:" + decode(j, B.State<string>.Idle))
            """;
        const string sameRootExpected = """
            {
              "$union": "State",
              "$unionId": "union:project:o8-stage4-test:one/lib/state.old8:1:0:State",
              "$typeArgs": [
                "string"
              ],
              "$tag": "Done",
              "$payload": {
                "value": "ok"
              }
            }
            runtimeEq:false
            sameDecl:true
            crossDir:err:InvalidOperationError
            """;
        AssertAllModesInWorkspace(sameRootExpected, sameRootMain,
            ("one/lib/state.old8", model), ("two/lib/state.old8", model));

        const string projectsMain = """
            import "./projectA/lib/state.old8" as A
            import "./projectB/lib/state.old8" as B
            import "./packages/alpha/lib/state.old8" as P
            import "./packages/beta/lib/state.old8" as Q
            x <- A.State<string>.Done("ok")
            y <- P.State<string>.Done("ok")
            PrintLine("runtime:" + (x == y).ToStr())
            PrintLine("json:" + JsonMinify(JsonSerialize(x)))
            PrintLine("jsonP:" + JsonMinify(JsonSerialize(y)))
            func decode(text, template) -> string {
                try {
                    r <- JsonDeserializeRecord(text, template)
                    return "ok:" + r.ToStr()
                } catch (e) {
                    return "err:" + typeof(e).Name
                }
            }
            PrintLine("crossRoot:" + decode(JsonSerialize(x), B.State<string>.Idle))
            PrintLine("crossPackage:" + decode(JsonSerialize(y), Q.State<string>.Idle))
            PrintLine("sameRoot:" + (JsonDeserializeRecord(JsonSerialize(x), A.State<string>.Idle) == x).ToStr())
            PrintLine("samePackage:" + (JsonDeserializeRecord(JsonSerialize(y), P.State<string>.Idle) == y).ToStr())
            """;
        const string projectsExpected = """
            runtime:false
            json:{"$union":"State","$unionId":"union:project:projectA:lib/state.old8:1:0:State","$typeArgs":["string"],"$tag":"Done","$payload":{"value":"ok"}}
            jsonP:{"$union":"State","$unionId":"union:project:pkg-alpha:lib/state.old8:1:0:State","$typeArgs":["string"],"$tag":"Done","$payload":{"value":"ok"}}
            crossRoot:err:InvalidOperationError
            crossPackage:err:InvalidOperationError
            sameRoot:true
            samePackage:true
            """;
        AssertAllModesInWorkspace(projectsExpected, projectsMain,
            ("projectA/.git/HEAD", "ref: refs/heads/main"),
            ("projectA/o8package.json", "{\"name\":\"projectA\"}"),
            ("projectA/lib/state.old8", model),
            ("projectB/.git/HEAD", "ref: refs/heads/main"),
            ("projectB/o8package.json", "{\"name\":\"projectB\"}"),
            ("projectB/lib/state.old8", model),
            ("packages/alpha/o8package.json", "{\"name\":\"pkg-alpha\",\"version\":\"1.0.0\"}"),
            ("packages/alpha/lib/state.old8", model),
            ("packages/beta/o8package.json", "{\"name\":\"pkg-beta\",\"version\":\"1.0.0\"}"),
            ("packages/beta/lib/state.old8", model));
    }

    [Fact]
    public void JsonIdentity_AllowsProjectRelocationAndRejectsStandaloneMove_AllModes()
    {
        const string model = """
            union State<T> {
                Idle
                Done(value: T)
            }
            """;
        const string emitCode = """
            import "./lib/state.old8" as S
            x <- S.State<string>.Done("ok")
            j <- JsonSerialize(x)
            PrintLine(j)
            PrintLine("roundtrip:" + (JsonDeserializeRecord(j, S.State<string>.Idle) == x).ToStr())
            """;
        const string expected = """
            {
              "$union": "State",
              "$unionId": "union:project:o8-reloc-pkg:lib/state.old8:1:0:State",
              "$typeArgs": [
                "string"
              ],
              "$tag": "Done",
              "$payload": {
                "value": "ok"
              }
            }
            roundtrip:true
            """;

        var root = Path.Combine(Path.GetTempPath(), "o8-stage4-reloc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string projectA = Path.Combine(root, "first", "reloc-project");
            string projectB = Path.Combine(root, "second", "reloc-project");
            foreach (var project in new[] { projectA, projectB })
            {
                Directory.CreateDirectory(Path.Combine(project, "lib"));
                File.WriteAllText(Path.Combine(project, "o8package.json"),
                    "{\"name\":\"o8-reloc-pkg\",\"version\":\"1.0.0\"}");
                File.WriteAllText(Path.Combine(project, "lib", "state.old8"), model);
            }
            AssertAllModesAtPath(expected, emitCode, Path.Combine(projectA, "main.old8"), projectA);
            AssertAllModesAtPath(expected, emitCode, Path.Combine(projectB, "main.old8"), projectB);

            string standaloneA = Path.Combine(root, "standalone-a");
            string standaloneB = Path.Combine(root, "standalone-b");
            foreach (var dir in new[] { standaloneA, standaloneB })
            {
                Directory.CreateDirectory(Path.Combine(dir, "lib"));
                File.WriteAllText(Path.Combine(dir, "lib", "state.old8"), model);
            }
            var standaloneAOutput = RunModesAtPath(emitCode, Path.Combine(standaloneA, "main.old8"), standaloneA);
            Assert.Contains("union:standalone:", standaloneAOutput.Interpreter);
            Assert.EndsWith("roundtrip:true", standaloneAOutput.Interpreter.Trim());
            Assert.Equal(standaloneAOutput.Interpreter, standaloneAOutput.Il);
            Assert.Equal(standaloneAOutput.Interpreter, standaloneAOutput.Vm);

            var sourceState = Path.GetFullPath(Path.Combine(standaloneA, "lib", "state.old8")).Replace('\\', '/');
            var oldIdentity = $"union:standalone:{sourceState}:1:0:State";
            var oldJson = "{\"$union\":\"State\",\"$unionId\":\"" + oldIdentity +
                          "\",\"$typeArgs\":[\"string\"],\"$tag\":\"Done\",\"$payload\":{\"value\":\"ok\"}}";
            var escapedJson = oldJson.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var movedLoadCode = """
                import "./lib/state.old8" as S
                func decode(text) -> string {
                    try {
                        r <- JsonDeserializeRecord(text, S.State<string>.Idle)
                        return "ok:" + r.ToStr()
                    } catch (e) {
                        return "err:" + typeof(e).Name
                    }
                }
                PrintLine("moved:" + decode("ESC_JSON"))
                """.Replace("ESC_JSON", escapedJson);
            AssertAllModesAtPath("moved:err:InvalidOperationError", movedLoadCode,
                Path.Combine(standaloneB, "load.old8"), standaloneB);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void JsonIdentity_StandaloneSiblingDirectoriesWithSameTailPath_AllModes()
    {
        const string model = """
            union State<T> {
                Idle
                Done(value: T)
            }
            """;
        const string main = """
            import "./one/lib/state.old8" as A
            import "./two/lib/state.old8" as B
            x <- A.State<string>.Done("ok")
            j <- JsonSerialize(x)
            PrintLine("eq:" + (x == B.State<string>.Done("ok")).ToStr())
            PrintLine("same:" + (JsonDeserializeRecord(j, A.State<string>.Idle) == x).ToStr())
            func decode(text, template) -> string {
                try {
                    r <- JsonDeserializeRecord(text, template)
                    return "ok:" + r.ToStr()
                } catch (e) {
                    return "err:" + typeof(e).Name
                }
            }
            PrintLine("cross:" + decode(j, B.State<string>.Idle))
            """;
        var root = Path.Combine(Path.GetTempPath(), "o8-stage4-standalone-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "one", "lib"));
        Directory.CreateDirectory(Path.Combine(root, "two", "lib"));
        try
        {
            File.WriteAllText(Path.Combine(root, "one", "lib", "state.old8"), model);
            File.WriteAllText(Path.Combine(root, "two", "lib", "state.old8"), model);
            AssertAllModesAtPath("eq:false\nsame:true\ncross:err:InvalidOperationError",
                main, Path.Combine(root, "main.old8"), root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JsonIdentity_UnnamedSameBasenameRootsRemainDistinct_AllModes(bool unnamedPackage)
    {
        const string code = """
            import "./left/app/lib/state.old8" as A
            import "./right/app/lib/state.old8" as B
            x <- A.State<string>.Done("ok")
            PrintLine(x == B.State<string>.Done("ok"))
            PrintLine(JsonDeserializeRecord(JsonSerialize(x), A.State<string>.Idle) == x)
            try {
                wrong <- JsonDeserializeRecord(JsonSerialize(x), B.State<string>.Idle)
                PrintLine("wrong")
            } catch (e) {
                PrintLine(typeof(e).Name)
            }
            """;
        const string model = "union State<T> { Idle Done(value:T) }";
        var marker = unnamedPackage ? "o8package.json" : ".git/HEAD";
        var markerContent = unnamedPackage ? "{}" : "ref: refs/heads/main";
        AssertAllModesInWorkspace("false\ntrue\nInvalidOperationError", code,
            ($"left/app/{marker}", markerContent),
            ($"right/app/{marker}", markerContent),
            ("left/app/lib/state.old8", model),
            ("right/app/lib/state.old8", model));
    }

}