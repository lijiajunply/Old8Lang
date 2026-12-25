using System.Xml.Linq;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// 三种模式的行覆盖率：脚本中 <c>//+</c> 标注应执行的行，<c>//-</c> 标注可执行但未执行的行，其余行不应出现在报告中
/// </summary>
public sealed class CoverageCliTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"old8-coverage-{Guid.NewGuid():N}");

    public CoverageCliTests()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "lib"));
        Directory.CreateDirectory(Path.Combine(_directory, "packages", "dep"));
        Write("o8package.json", """{"projectName":"cov","version":"1.0.0","main":"main.old8","scripts":{"test":"run main.old8"}}""");
        Write("main.old8", MainScript);
        Write("lib/util.old8", UtilScript);
        Write("lib/never.old8", NeverCalledScript);
        Write("packages/dep/o8package.json", """{"projectName":"dep","version":"1.0.0","main":"dep.old8"}""");
        Write("packages/dep/dep.old8", "func FromPackage() { return 5 }\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("interpreter", "run", "test")]
    [InlineData("il", "-il", "main.old8")]
    [InlineData("vm", "-vm", "main.old8")]
    public async Task Report_MatchesHandAnnotatedLines(string mode, params string[] command)
    {
        var result = await RunAsync([.. command, "--coverage", "报告/coverage.xml"]);

        Assert.True(result.ExitCode == 0, result.StandardOutput + result.StandardError);
        var document = XDocument.Load(Path.Combine(_directory, "报告", "coverage.xml"));
        Assert.Contains($"执行模式: {mode}", Assert.Single(document.Nodes().OfType<XComment>()).Value);
        var report = document.Root!;
        var files = report.Descendants("class").ToDictionary(item => item.Attribute("filename")!.Value);
        Assert.Equal(["lib/never.old8", "lib/util.old8", "main.old8"], files.Keys.Order(StringComparer.Ordinal));

        var expected = new List<string>();
        var actual = new List<string>();
        foreach (var (file, element) in files)
        {
            var lines = File.ReadAllLines(Path.Combine(_directory, file));
            expected.AddRange(lines.Index().Where(line => line.Item.EndsWith("//+") || line.Item.EndsWith("//-"))
                .Select(line => $"{file}:{line.Index + 1}{line.Item[^1]}"));
            actual.AddRange(element.Descendants("line").Select(line =>
                $"{file}:{line.Attribute("number")!.Value}{(line.Attribute("hits")!.Value == "0" ? '-' : '+')}"));
        }

        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
        var covered = expected.Count(line => line.EndsWith('+'));
        Assert.Equal((covered.ToString(), expected.Count.ToString()),
            (report.Attribute("lines-covered")?.Value, report.Attribute("lines-valid")?.Value));
        Assert.Contains($"（{covered}/{expected.Count} 行，3 个文件）", result.StandardOutput);
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task ScriptFailure_StillWritesReport_AndKeepsExitCode(string mode)
    {
        Write("fail.old8", "x <- 1\nif x == 2 {\n    x <- 3\n}\nthrow \"stop\"\n");

        var plain = await RunAsync(mode, "fail.old8");
        var covered = await RunAsync(mode, "fail.old8", "--coverage", "out.xml");

        Assert.NotEqual(0, plain.ExitCode);
        Assert.Equal(plain.ExitCode, covered.ExitCode);
        var report = XDocument.Load(Path.Combine(_directory, "out.xml")).Root!;
        Assert.Equal(("3", "4"), (report.Attribute("lines-covered")?.Value, report.Attribute("lines-valid")?.Value));
    }

    [Theory]
    [InlineData("-il", "broken.old8")]
    [InlineData("-vm", "broken.old8")]
    [InlineData("-s", "main.old8")]
    [InlineData("-f", "broken.old8")]
    [InlineData("-f", "main.old8", "--perf-detailed")]
    public async Task UnsupportedOrUnparsableRuns_FailWithoutLeavingOldReport(params string[] arguments)
    {
        Write("broken.old8", "x <- (\n");
        Write("out.xml", "<old/>");

        var result = await RunAsync([.. arguments, "--coverage", "out.xml"]);

        Assert.NotEqual(0, result.ExitCode);
        Assert.False(File.Exists(Path.Combine(_directory, "out.xml")), "不应留下旧报告或空报告");
    }

    private void Write(string path, string content) => File.WriteAllText(Path.Combine(_directory, path), content);

    private Task<ProcessResult> RunAsync(params string[] arguments) => ProcessRunner.RunAsync(
        "dotnet", [BuildArtifactLocator.AppAssemblyPath, .. arguments], _directory, timeout: TimeSpan.FromSeconds(60));

    private const string UtilScript = """
        func Used(a) {
            return a + 1 //+
        }
        func Unused(a) {
            b <- a //-
            return b //-
        }
        extension object {
            func Twice() {
                return [this, this].Length //+
            }
            func NeverExtended() {
                return this //-
            }
        }
        func Arrow(a) -> a * 2 //+
        func ArrowUnused(a) -> a * 3 //-
        """;

    private const string NeverCalledScript = """
        func OnlyDeclared() {
            return 1 //-
        }
        """;

    private const string MainScript = """
        import "dep"
        import "./lib/util.old8"
        import "./lib/never.old8"

        // 分支
        x <- Used(1) //+
        if x > 1 { //+
            PrintLine("then") //+
        } elif x > 0 {
            PrintLine("elif") //-
        } else {
            PrintLine("else") //-
        }
        /* 循环 */
        for i in [1, 2] { //+
            if i == 5 { //+
                break //-
            }
        }
        n <- 0 //+
        while n < 2 { //+
            n <- n + 1 //+
        }
        for j <- 0, j < 2, j++ { //+
            n <- j //+
        }
        // 异常
        func Risky(flag) {
            try { //+
                if flag { throw "x" } //+
                return 1 //-
            } catch e {
                return 2 //+
            } finally {
                n <- 3 //+
            }
        }
        Risky(true) //+
        class Box {
            public Value:int <- 1
            public Auto:int { get; set; }
            public Doubled:int { get { return Value * 2 } } //+
            public func Get() {
                return Value //+
            }
            public func Never() {
                return 0 //-
            }
            public func init(v) {
                this.Value <- v //+
            }
        }
        record Point(X:int, Y:int) { }
        enum Color {
            Red,
            Green
        }
        type Count <- int
        interface IShape {
            func Area():int
        }
        mixin Loud {
            func Shout() {
                return "!" //+
            }
        }
        class Speaker : Loud { }
        PrintLine(Speaker().Shout() + Color.Red.ToStr()) //+
        box <- Box(3) //+
        PrintLine(box.Get() + box.Doubled + Point(1, 2).X) //+
        f <- (a:int):int -> a + 1 //+
        g <- (a:int) -> { //+
            return a //-
        }
        PrintLine(f(1) + Arrow(2)) //+
        func Gen() {
            k <- 0 //+
            while k < 2 { //+
                yield k //+
                k <- k + 1 //+
            }
            PrintLine("done") //+
        }
        for v in Gen() { //+
            PrintLine(v) //+
        }
        async func Later(a) {
            await Task.Delay(1) //+
            return a //+
        }
        r <- await Later(1) //+
        async func NeverAsync() {
            return 0 //-
        }
        switch r { //+
            case 1 { PrintLine("one") } //+
            case 2 {
                PrintLine("two") //-
            }
        }
        text <- switch r { //+
            case 1 -> "a"
            default -> "b"
        }
        PrintLine( //+
            [w * 2 for w in [1, 2]].Length
        )
        h <- (a:int):int -> { //+
            return a + 1 //+
        }
        PrintLine(h(1)) //+
        unusedTyped <- (a:int):int -> { //+
            return a + 2 //-
        }
        if false { //+
            PrintLine("dead") //-
        }
        func OneLine() { return 1 } //-
        func Generic<T>(v:T):T {
            return v //+
        }
        PrintLine(Generic(5)) //+
        func Hot(n:int):int {
            total <- 0 //+
            for i in [1~n] { //+
                if i > 100000 { //+
                    total <- -1 //-
                }
                total <- total + i //+
            }
            return total //+
        }
        hotSum <- 0 //+
        for round in [1~50] { //+
            hotSum <- hotSum + Hot(100) //+
        }
        PrintLine(hotSum) //+
        func Outer() {
            func Inner() {
                return 7 //+
            }
            func InnerUnused() {
                return 8 //-
            }
            return Inner() //+
        }
        PrintLine(Outer()) //+
        PrintLine(5.Twice()) //+
        func Deferred() {
            defer PrintLine("bye") //+
            defer { //+
                PrintLine("block") //+
            }
        }
        Deferred() //+

        PrintLine(FromPackage()) //+
        """;
}
