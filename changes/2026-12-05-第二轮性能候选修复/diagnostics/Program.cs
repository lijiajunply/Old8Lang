using System.Diagnostics;
using System.Text.Json;
using Old8Lang.LangParser;

const string source = "result:int <- 0; for i <- 0, i < 100, i <- i + 1 { result <- result + i }";
var initWatch = Stopwatch.StartNew();
System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(LangTokenizer).TypeHandle);
var initMs = initWatch.Elapsed.TotalMilliseconds;
var samples = new List<object>();
for (var i = 0; i < 2; i++)
{
    var sw = Stopwatch.StartNew();
    var (tokens, directives) = LangTokenizer.TokenizeWithDirectives(source);
    var tokenize = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    var parser = new LangParser(tokens!, directives, source);
    var construct = sw.Elapsed.TotalMilliseconds;
    sw.Restart();
    var ast = parser.ParseProgram();
    var parse = sw.Elapsed.TotalMilliseconds;
    samples.Add(new { tokenize, construct, parse, statements = ast.Total });
}
Console.WriteLine(JsonSerializer.Serialize(new { initMs, samples }));
