using System.Reflection;
using System.Runtime.Loader;
using System.Text;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>
/// Playground 无解释器隔离验证：在独立 AssemblyLoadContext 中只加载 Playground.Core 及其真实依赖，
/// 不加载/不注册 Old8Lang.Interpreter 与 Old8Lang.Extern.Scripting，覆盖 8 个标准库模块、选择性导入、元组实例方法与 Scope 扩展。
/// </summary>
public class PlaygroundInterpreterIsolationTests
{
    [Fact]
    public void PlaygroundRunner_RunsStandardModulesSelectiveImportsAndTupleMethods_WithoutInterpreterBackend()
    {
        var loadContext = new PlaygroundIsolationLoadContext();
        try
        {
            var runtime = loadContext.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Old8Lang.Runtime.dll"));
            var visitors = runtime.GetType("Old8Lang.AST.Visitor.RuntimeVisitors")!;
            Assert.Equal(false, visitors.GetProperty("HasInterpreter")!.GetValue(null));
            Assert.Equal(false, visitors.GetProperty("HasInterpreterHost")!.GetValue(null));

            var playground = loadContext.LoadFromAssemblyPath(
                Path.Combine(AppContext.BaseDirectory, "Old8Lang.Playground.Core.dll"));
            Assert.DoesNotContain(playground.GetReferencedAssemblies(), name => name.Name == "Old8Lang.Interpreter");
            Assert.DoesNotContain(playground.GetReferencedAssemblies(), name => name.Name == "Old8Lang.Extern.Scripting");
            var blocked = Assert.Throws<FileLoadException>(() =>
                loadContext.LoadFromAssemblyName(new AssemblyName("Old8Lang.Interpreter")));
            Assert.Contains("Old8Lang.Interpreter", blocked.ToString());

            var runnerType = playground.GetType("Old8Lang.Playground.Core.PlaygroundRunner")!;
            var runner = Activator.CreateInstance(runnerType)!;
            var run = runnerType.GetMethod("Run")!;
            var output = new StringBuilder();
            const string source = """
                import { Sqrt, Pow as power } from "Math"
                import { Base64Encode } from "Crypto"
                import { RegexIsMatch } from "Regex"
                import { GetUnixTimeSeconds } from "Time"
                import "Csv"
                import "TemplateEngine"
                import "Scope"
                PrintLine(Sqrt(16.0))
                PrintLine(power(2.0, 3.0))
                PrintLine(Base64Encode("hi"))
                PrintLine(RegexIsMatch("abc", "b"))
                PrintLine(GetUnixTimeSeconds() > 0)
                PrintLine(Csv.ParseCsvContent("a,b\n1,2").Count())
                PrintLine(TemplateEngine.RenderHtml("plain"))
                t <- (1, 2, 3)
                PrintLine(t.Count())
                PrintLine(t.Get(1))
                PrintLine(t.ToList().Count())
                PrintLine("scope".Let((s) -> s + "!"))
                """;

            var result = run.Invoke(runner, [source, "", (Action<string>)(text => output.Append(text))])!;
            var status = result.GetType().GetProperty("Status")!.GetValue(result)!.ToString();
            if (status != "Succeeded")
            {
                var diagnostics = (System.Collections.IEnumerable)result.GetType()
                    .GetProperty("Diagnostics")!.GetValue(result)!;
                var messages = diagnostics.Cast<object>().Select(diagnostic =>
                {
                    var type = diagnostic.GetType();
                    return $"{type.GetProperty("Code")!.GetValue(diagnostic)}: {type.GetProperty("Message")!.GetValue(diagnostic)}";
                });
                Assert.Fail($"状态 {status}：{string.Join(" | ", messages)}");
            }

            Assert.Equal("4\n8\naGk=\ntrue\ntrue\n1\nplain\n3\n2\n3\nscope!\n", output.ToString());
        }
        finally
        {
            loadContext.Unload();
        }
    }

    private sealed class PlaygroundIsolationLoadContext() : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver _resolver =
            new(Path.Combine(AppContext.BaseDirectory, "Old8Lang.Playground.Core.dll"));

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is null)
            {
                return null;
            }

            if (assemblyName.Name is "Old8Lang.Interpreter" or "Old8Lang.Extern.Scripting")
            {
                throw new InvalidOperationException($"隔离上下文不应加载 {assemblyName.Name}");
            }

            var resolved = _resolver.ResolveAssemblyToPath(assemblyName);
            if (resolved is not null)
            {
                return LoadFromAssemblyPath(resolved);
            }

            var local = Path.Combine(AppContext.BaseDirectory, $"{assemblyName.Name}.dll");
            return File.Exists(local) ? LoadFromAssemblyPath(local) : null;
        }
    }
}
