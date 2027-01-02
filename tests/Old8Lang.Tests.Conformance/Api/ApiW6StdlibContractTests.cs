namespace Old8Lang.Tests.Conformance.Api;

/// <summary>W6 工程标准库：Path / Log / Args 三模式行为与错误契约。</summary>
[Trait("Category", "Conformance")]
public class ApiW6StdlibContractTests
{
    private const string PathCase = """
        import Path
        sep <- Path.SeparatorText()
        PrintLine((Path.Join("a", "b", "c") == "a" + sep + "b" + sep + "c").ToStr())
        PrintLine((Path.Combine(["x", "y", "z"]) == Path.Join("x", "y", "z")).ToStr())
        PrintLine((Path.Join("root", ["sub", "file.txt"]) == Path.Join("root", "sub", "file.txt")).ToStr())
        PrintLine((Path.Normalize("a/./b/../c") == Path.Join("a", "c")).ToStr())
        PrintLine((Path.Normalize("a\\b\\..\\c") == Path.Join("a", "c")).ToStr())
        PrintLine(Path.BaseName(Path.Join("tmp", "dir", "file.txt")))
        PrintLine((Path.DirName(Path.Join("tmp", "dir", "file.txt")) == Path.Join("tmp", "dir")).ToStr())
        PrintLine(Path.Extension("archive.tar.gz"))
        PrintLine((Path.WithoutExtension(Path.Join("tmp", "note.txt")) == Path.Join("tmp", "note")).ToStr())
        PrintLine(Path.IsAbsolute(sep + "tmp" + sep + "x").ToStr())
        PrintLine(Path.IsAbsolute(Path.Join("rel", "path")).ToStr())
        PrintLine(Path.RelativeTo(Path.Join("root", "sub", "f.txt"), Path.Join("root", "sub")))
        PrintLine("[" + Path.Normalize("") + "][" + Path.Join() + "]")
        PrintLine(Path.Normalize("../a/./b/../.."))
        """;

    private const string LogCase = """
        import Log
        import File
        p <- "o8conf-w6-log-contract-n1.txt"
        if File.FileExists(p) { File.DeleteFile(p) }
        Log.Reset()
        PrintLine(Log.GetLevel() + ":" + Log.GetFormat() + ":" + Log.GetOutput())
        Log.SetLevel("warn")
        PrintLine(Log.IsEnabled("debug").ToStr() + ":" + Log.IsEnabled("warn").ToStr() + ":" + Log.IsEnabled("error").ToStr())
        Log.SetOutput(p)
        Log.Debug("hidden-debug")
        Log.Info("hidden-info")
        Log.Warn("careful", {"count": 2, "ok": true})
        Log.Warning("again")
        Log.Error("broken")
        txt <- File.FileRead(p)
        PrintLine(txt.Contains("[WARN] careful count=2 ok=true").ToStr())
        PrintLine(txt.Contains("[WARN] again").ToStr())
        PrintLine(txt.Contains("[ERROR] broken").ToStr())
        PrintLine(txt.Contains("hidden").ToStr())
        Log.SetLevel("debug")
        Log.SetFormat("json")
        Log.Info("json-msg", {"a": 1, "name": "bob"})
        j <- File.FileRead(p)
        PrintLine(j.Contains("\"level\":\"info\"").ToStr())
        PrintLine(j.Contains("\"message\":\"json-msg\"").ToStr())
        PrintLine(j.Contains("\"a\":1").ToStr())
        PrintLine(j.Contains("\"name\":\"bob\"").ToStr())
        Log.SetOutput("none")
        Log.Info("silent")
        PrintLine(Log.GetFormat() + ":" + Log.GetOutput())
        Log.Reset()
        PrintLine(Log.GetLevel() + ":" + Log.GetFormat() + ":" + Log.GetOutput())
        File.DeleteFile(p)
        """;

    private const string ArgsCase = """
        import Args
        r <- Args.Parse(["-v", "--output=out.txt", "-c", "7", "in.txt", "extra.txt"], ["verbose|v"], ["output|o", "count|c=1"], ["input"])
        PrintLine(r["verbose"].ToStr())
        PrintLine(r["output"])
        PrintLine(r["count"])
        PrintLine(r["input"])
        PrintLine(r["extra"].ToList().Count.ToStr())
        PrintLine(r["options"]["output"])
        r2 <- Args.Parse(["-vq", "pos", "--", "--not-option"], ["verbose|v", "quiet|q"], null, ["file"])
        PrintLine(r2["verbose"].ToStr() + ":" + r2["quiet"].ToStr() + ":" + r2["file"])
        r3 <- Args.Parse([], ["verbose|v"], ["count|c=2"], ["file"])
        PrintLine(r3["count"])
        PrintLine(r3["file"] == null ? "null" : "no")
        r4 <- Args.Parse(["-v"], {"flags": ["verbose|v"], "options": ["name|n=default"], "positionals": ["file"]})
        PrintLine(r4["name"])
        r5 <- Args.Parse(["--count", "-5", "-3"], ["q"], ["count|c=0"], ["pos"])
        PrintLine(r5["count"] + ":" + r5["pos"])
        PrintLine(Args.ParseArgs(["-x"], ["x|y"], null, null)["x"].ToStr())
        PrintLine(Args.ParseArguments(["--name", "zoe"], null, ["name|n"], null)["name"])
        PrintLine(Args.Help("tool", "desc", ["verbose|v"], ["output|o=out.txt"], ["input"]))
        PrintLine("---")
        PrintLine(Args.GetArgs().Length.ToStr())
        """;

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-MOD-344-N1", "API-MOD-344:normal", PathCase, """
            true
            true
            true
            true
            true
            file.txt
            true
            .gz
            true
            true
            false
            f.txt
            [][]
            ..
            """),

        Contract.Ok("API-MOD-344-B1", "API-MOD-344:boundary", """
            import Path
            sep <- Path.SeparatorText()
            PrintLine((Path.Join() == "").ToStr())
            PrintLine((Path.Join("", "") == "").ToStr())
            PrintLine((Path.Join("root", "", "file") == "root" + sep + "file").ToStr())
            PrintLine((Path.Normalize("") == "").ToStr())
            PrintLine((Path.Normalize(".") == ".").ToStr())
            PrintLine((Path.Normalize("a/../../b") == ".." + sep + "b").ToStr())
            PrintLine((Path.Normalize("../a") == ".." + sep + "a").ToStr())
            PrintLine((Path.BaseName("") == "").ToStr())
            PrintLine((Path.BaseName("a/b/") == "b").ToStr())
            PrintLine((Path.DirName("file") == "").ToStr())
            PrintLine((Path.Extension("noext") == "").ToStr())
            PrintLine(Path.IsAbsolute("").ToStr())
            PrintLine(Path.IsAbsolute(".").ToStr())
            PrintLine((Path.RelativeTo("a/b", "") == "a" + sep + "b").ToStr())
            """, """
            true
            true
            true
            true
            true
            true
            true
            true
            true
            true
            true
            false
            false
            true
            """),

        Contract.Error("API-MOD-344-E1", "API-MOD-344:invalid_args_negative", """
            import Path
            Path.SeparatorText(1)
            """, code: "ARGUMENT_ERROR", line: 2),

        Contract.Ok("API-MOD-345-N1", "API-MOD-345:normal", LogCase, """
            info:text:stdout
            false:true:true
            true
            true
            true
            false
            true
            true
            true
            true
            json:none
            info:text:stdout
            """),

        Contract.Ok("API-MOD-345-B1", "API-MOD-345:boundary", """
            import Log
            import File
            p <- "o8conf-w6-log-boundary-b1.txt"
            if File.FileExists(p) { File.DeleteFile(p) }
            Log.Reset()
            Log.SetOutput(p)
            Log.SetLevel("ERROR")
            Log.Debug("d")
            Log.Info("i")
            Log.Warn("w")
            Log.Error("e1")
            Log.SetLevel("debug")
            Log.Debug("d2", {})
            Log.SetFormat("json")
            Log.Warn("w2", {"k": 1})
            Log.Info("")
            txt <- File.FileRead(p)
            PrintLine(txt.Contains("[ERROR] e1").ToStr())
            PrintLine(txt.Contains("[DEBUG] d2").ToStr())
            PrintLine(txt.Contains("\"message\":\"\"").ToStr())
            PrintLine(txt.Contains("\"level\":\"warn\"").ToStr())
            Log.SetOutput("none")
            Log.Error("suppressed")
            Log.Reset()
            PrintLine(Log.GetLevel() + ":" + Log.GetFormat() + ":" + Log.GetOutput())
            File.DeleteFile(p)
            """, """
            true
            true
            true
            true
            info:text:stdout
            """),

        Contract.Error("API-MOD-345-E1", "API-MOD-345:invalid_args_negative", """
            import Log
            Log.SetLevel("nope")
            """, code: "ARGUMENT_ERROR", line: 2),

        Contract.Error("API-MOD-345-E2", "API-MOD-345:invalid_args_negative", """
            import Log
            Log.SetFormat("xml")
            """, code: "ARGUMENT_ERROR", line: 2),

        Contract.Ok("API-MOD-346-N1", "API-MOD-346:normal", ArgsCase, """
            true
            out.txt
            7
            in.txt
            1
            out.txt
            true:true:pos
            2
            null
            default
            -5:-3
            true
            zoe
            Usage: tool [options] <input>

            desc

            Options:
              -v, --verbose
              -o, --output <value> (default: out.txt)

            Positionals:
              input
            ---
            0
            """),

        Contract.Ok("API-MOD-346-B1", "API-MOD-346:boundary", """
            import Args
            r <- Args.Parse([], ["verbose|v"], ["count|c=2"], ["file"])
            PrintLine(r["verbose"].ToStr())
            PrintLine(r["count"])
            PrintLine(r["file"] == null ? "null" : "no")
            PrintLine(r["extra"].ToList().Count.ToStr())
            r2 <- Args.Parse(["--", "--verbose", "-c", "9"], ["verbose|v"], ["count|c=0"], ["file"])
            PrintLine(r2["verbose"].ToStr())
            PrintLine(r2["count"])
            PrintLine(r2["file"])
            r3 <- Args.Parse(["-vvv", "x"], ["verbose|v"], null, ["file"])
            PrintLine(r3["verbose"].ToStr() + ":" + r3["file"])
            r4 <- Args.Parse(["--output=", "--flag"], ["flag"], ["output|o=def"], null)
            PrintLine("[" + r4["output"] + "]: " + r4["flag"].ToStr())
            r5 <- Args.Parse([], [], [], [])
            PrintLine(r5["args"].ToList().Count.ToStr())
            PrintLine(Args.GetArgs().Length.ToStr())
            """, """
            false
            2
            null
            0
            false
            0
            --verbose
            true:x
            []: true
            0
            0
            """),

        Contract.Error("API-MOD-346-E1", "API-MOD-346:invalid_args_negative", """
            import Args
            Args.Parse(["--bad"], ["verbose|v"], null, null)
            """, code: "ARGUMENT_ERROR", line: 2),

        Contract.Error("API-MOD-346-E2", "API-MOD-346:invalid_args_negative", """
            import Args
            Args.Parse(["--out"], null, ["out|o"], null)
            """, code: "ARGUMENT_ERROR", line: 2),

        Contract.Error("API-MOD-346-E3", "API-MOD-346:invalid_args_negative", """
            import Args
            Args.Parse(["--verbose=1"], ["verbose|v"], null, null)
            """, code: "ARGUMENT_ERROR", line: 2)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void W6Stdlib_BehavesAsDocumented(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
