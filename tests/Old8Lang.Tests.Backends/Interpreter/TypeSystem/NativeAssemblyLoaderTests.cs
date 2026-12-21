using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Interpreter.TypeSystem;

/// <summary>
/// T16：解释器加载原生类时复用默认加载上下文中的宿主程序集，
/// 保持 WebApiServer 的宿主类型身份与既有路由行为；不同身份的副本必须明确冲突。
/// </summary>
[Collection("Sequential")]
public class NativeAssemblyLoaderTests
{
    private static T As<T>(object? value) => Assert.IsType<T>(value);

    [Fact]
    public void InterpreterNetWebApiServer_UsesHostTypeIdentity_AndPreservesRouteBehavior()
    {
        const string code = """
            import "Net"
            app <- Net.WebApiServer()
            app.Get("/t16", (req) -> {
                return "ok-t16"
            })
            """;

        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var wrapped = Assert.IsType<NativeAnyLangValue>(
            interpreter.Manager.GetValue(new LangId("app")));
        var nativeObject = wrapped.GetNativeObject();
        Assert.True(nativeObject is WebApiServer);
        var typed = As<WebApiServer>(nativeObject);

        var server = WebApiRouteProbe.UnwrapServer(wrapped);
        Assert.Same(typed, server);
        var response = WebApiRouteProbe.InvokeRoute(server, "GET", "/t16");
        Assert.Equal(200, response.StatusCode);
        Assert.Equal("ok-t16", WebApiRouteProbe.BodyText(response));
    }

    [Fact]
    public void Load_ReusesSamePathAndIdentityCopy_AndRejectsDifferentIdentitySameName()
    {
        var assembly = typeof(WebApiServer).Assembly;
        var assemblyPath = assembly.Location;
        Assert.False(string.IsNullOrWhiteSpace(assemblyPath));

        var first = NativeAssemblyLoader.Load(assemblyPath);
        var second = NativeAssemblyLoader.Load(assemblyPath);
        Assert.Same(assembly, first);
        Assert.Same(first, second);

        var tempDir = Path.Combine(Path.GetTempPath(), "o8-native-loader-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var sameIdentityCopy = Path.Combine(tempDir, "copy", Path.GetFileName(assemblyPath));
            Directory.CreateDirectory(Path.GetDirectoryName(sameIdentityCopy)!);
            File.Copy(assemblyPath, sameIdentityCopy);
            Assert.Same(first, NativeAssemblyLoader.Load(sameIdentityCopy));

            var conflictingPath = Path.Combine(tempDir, "conflict", Path.GetFileName(assemblyPath));
            Directory.CreateDirectory(Path.GetDirectoryName(conflictingPath)!);
            WriteConflictingAssembly(conflictingPath, assembly.GetName().Name!);

            var error = Assert.Throws<FileLoadException>(() => NativeAssemblyLoader.Load(conflictingPath));
            Assert.Contains(assembly.GetName().Name!, error.Message);
            Assert.Contains("身份不一致", error.Message);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void WriteConflictingAssembly(string path, string assemblyName)
    {
        var name = new AssemblyName(assemblyName)
        {
            Version = new Version(99, 0, 0, 0)
        };
        var builder = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
        builder.DefineDynamicModule(assemblyName);
        builder.Save(path);
    }
}
