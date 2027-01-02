using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.ExternProviders;
using Python.Runtime;

namespace Old8Lang.Extern.Scripting;

/// <summary>
/// Python / JavaScript 脚本外部函数的宿主调用器，承接原虚拟机 ExternFunctionWrapper 的脚本执行路径。
/// </summary>
public sealed class ScriptingExternInvoker : IScriptExternInvoker
{
    /// <inheritdoc />
    public object? Invoke(ExternType externType, string source, string funcName, object?[] args,
        string? scriptBaseDirectory)
    {
        return externType switch
        {
            ExternType.PythonScript => InvokePythonScript(source, funcName, args),
            ExternType.PythonModule => InvokePythonModule(source, funcName, args),
            ExternType.JavaScript => InvokeJavaScript(source, funcName, args, scriptBaseDirectory),
            _ => throw new NotSupportedException($"不支持的脚本 extern 类型: {externType}")
        };
    }

    private static object? InvokePythonScript(string source, string funcName, object?[] args)
    {
        PythonProvider.EnsureInitialized();

        using (Py.GIL())
        {
            // source 是脚本路径（兼容解释器约定的 py: 前缀），funcName 是函数名
            var scriptPath = source.StartsWith("py:", StringComparison.OrdinalIgnoreCase)
                ? source["py:".Length..]
                : source;
            dynamic sys = Py.Import("sys");
            string? scriptDir = Path.GetDirectoryName(scriptPath);
            PythonProvider.EnsurePythonPath(string.IsNullOrEmpty(scriptDir) ? "." : scriptDir, sys);

            string scriptName = Path.GetFileNameWithoutExtension(scriptPath);
            dynamic module = Py.Import(scriptName);
            dynamic func = module.GetAttr(funcName);

            var pyArgs = args.Select(a => a.ToPython()).ToArray();
            PyObject result = func.Invoke(pyArgs);
            return ConvertPythonResult(result);
        }
    }

    private static object? InvokePythonModule(string source, string funcName, object?[] args)
    {
        PythonProvider.EnsureInitialized();

        using (Py.GIL())
        {
            // source 格式为 "pymodule:ModuleName" 或裸模块名
            string moduleName = source.StartsWith("pymodule:", StringComparison.OrdinalIgnoreCase)
                ? source["pymodule:".Length..]
                : source;
            dynamic module = Py.Import(moduleName);
            dynamic func = module.GetAttr(funcName);

            var pyArgs = args.Select(a => a.ToPython()).ToArray();
            PyObject result = func.Invoke(pyArgs);
            return ConvertPythonResult(result);
        }
    }

    /// <summary>
    /// 转换 Python 返回值：内建 float 保留为 double，其余类型沿用字符串表示。调用方须持有 GIL。
    /// </summary>
    private static object? ConvertPythonResult(PyObject result)
    {
        using var pythonType = result.GetPythonType();

        // IsFloatType 也接受子类，故同时核对类型名（与解释器的判断一致）
        return pythonType.Name == "float" && PyFloat.IsFloatType(result)
            ? result.As<double>()
            : result.ToString();
    }

    private static object? InvokeJavaScript(string source, string funcName, object?[] args, string? scriptBaseDirectory)
    {
        // source 是 JS 文件路径，可能带解释器约定的 "js:" 前缀（如 "js:mod.js"）。
        var scriptPath = source.StartsWith("js:", StringComparison.OrdinalIgnoreCase)
            ? source["js:".Length..]
            : source;

        var fullPath = ResolveScriptPath(scriptPath, scriptBaseDirectory);
        if (fullPath is null)
        {
            throw new InvalidOperationError(new SourcePosition(), $"JavaScript 脚本文件不存在：{scriptPath}");
        }

        string scriptContent = File.ReadAllText(fullPath);

        var engine = new Jint.Engine();
        engine.Execute(scriptContent);

        var jsArgs = args.Select(a => Jint.Native.JsValue.FromObject(engine, a)).ToArray();
        var result = engine.Invoke(funcName, Array.ConvertAll(jsArgs, static v => (object?)v));

        return result.ToObject();
    }

    /// <summary>
    /// 解析 JavaScript 脚本路径：绝对路径直接检查，相对路径按工作目录、源文件目录、进程目录依次尝试。
    /// </summary>
    private static string? ResolveScriptPath(string scriptPath, string? scriptBaseDirectory)
    {
        if (Path.IsPathRooted(scriptPath))
        {
            return File.Exists(scriptPath) ? scriptPath : null;
        }

        var candidateDirectories = new[]
        {
            Directory.GetCurrentDirectory(),
            scriptBaseDirectory,
            AppContext.BaseDirectory
        };

        foreach (var directory in candidateDirectories)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            var candidate = Path.Combine(directory, scriptPath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
