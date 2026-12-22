using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Print 函数 - 打印文本到输出（不换行）
/// </summary>
public sealed class PrintFunction : BaseGlobalFunction
{
    public override string[] Names => ["Print", "print"];
    public override string[] ParameterNames => ["values"];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => -1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        if (parameters.Count == 0) return new VoidLangValue();

        var results = EvaluateParameters(parameters, manager);
        var value = results[0].ToDisplayString();
        for (var i = 1; i < results.Count; i++)
        {
            value += results[i].ToDisplayString();
        }

        manager.Interpreter.OutputProvider.Write(value);
        return new VoidLangValue();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        if (arguments.Length == 0) return null;

        var value = ToString(arguments[0]);
        for (var i = 1; i < arguments.Length; i++)
        {
            value += ToString(arguments[i]);
        }

        ExecutionOutput.Write(value);
        return null;
    }

    private static string ToString(object? value)
    {
        // 与 ToStr() 同一套格式化：集合/字典/元组不再打印 .NET 类型名
        return VMValueFormatter.ToDisplayString(value);
    }
}

/// <summary>
/// ReadLine 函数 - 从输入读取一行文本
/// </summary>
public sealed class ReadLineFunction : BaseGlobalFunction
{
    public override string[] Names => ["ReadLine", "readLine"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var res = manager.Interpreter.OutputProvider.ReadLine();
        return new StringLangValue(res);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return ExecutionInput.ReadLine() ?? "";
    }
}

/// <summary>
/// Input 函数 - 显示提示并读取一行输入
/// </summary>
public sealed class InputFunction : BaseGlobalFunction
{
    public override string[] Names => ["Input", "input"];
    public override string[] ParameterNames => ["prompt"];
    public override Type?[] ParameterTypes => [typeof(string)];
    public override Type DeclaredReturnType => typeof(string);
    public override string Documentation => "读取用户输入并返回字符串";
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        if (parameters.Count == 1)
        {
            var prompt = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager)).ToDisplayString();
            manager.Interpreter.OutputProvider.Write(prompt);
        }

        var input = manager.Interpreter.OutputProvider.ReadLine();
        return new StringLangValue(input);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        if (arguments.Length == 1)
        {
            ExecutionOutput.Write(ToString(arguments[0]));
        }

        return ExecutionInput.ReadLine() ?? "";
    }

    private static string ToString(object? value)
    {
        if (value == null) return "null";
        if (value is string s) return s;
        if (value is LangValueType langValue) return langValue.ToDisplayString();
        return value.ToString() ?? "";
    }
}

/// <summary>
/// Error 函数 - 打印错误信息
/// </summary>
public sealed class ErrorFunction : BaseGlobalFunction
{
    public override string[] Names => ["Error", "error"];
    public override string[] ParameterNames => ["values"];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => -1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        if (parameters.Count == 0)
        {
            manager.Interpreter.OutputProvider.Error("");
            return new VoidLangValue();
        }

        var results = EvaluateParameters(parameters, manager);
        var value = results[0].ToDisplayString();
        for (var i = 1; i < results.Count; i++)
        {
            value += results[i].ToDisplayString();
        }

        manager.Interpreter.OutputProvider.Error(value);
        return new VoidLangValue();
    }

    /// <summary>
    /// 把 <c>Error(...)</c> 的实参按语言显示形式拼接成一行错误信息（IL 模式调用）。
    /// </summary>
    /// <remarks>必须是 public static：IL 生成按 <see cref="Type.GetMethod(string, Type[])"/> 查找该方法。</remarks>
    public static string FormatErrorMessage(object?[] values)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var value in values)
        {
            builder.Append(ToString(value));
        }

        return builder.ToString();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        if (arguments.Length == 0)
        {
            ExecutionOutput.ErrorWriteLine();
            return null;
        }

        var value = ToString(arguments[0]);
        for (var i = 1; i < arguments.Length; i++)
        {
            value += ToString(arguments[i]);
        }

        ExecutionOutput.ErrorWriteLine(value);
        return null;
    }

    private static string ToString(object? value)
    {
        // 与 ToStr() 同一套格式化：集合/字典/元组不再打印 .NET 类型名
        return VMValueFormatter.ToDisplayString(value);
    }
}

/// <summary>
/// Clear 函数 - 清空控制台
/// </summary>
public sealed class ClearFunction : BaseGlobalFunction
{
    public override string[] Names => ["Clear", "clear"];
    public override string[] ParameterNames => [];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        manager.Interpreter.OutputProvider.Clear();
        return new VoidLangValue();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        ClearConsoleIfSupported();
        return null;
    }

    /// <summary>
    /// 输出被重定向时清屏没有意义，且 Windows 上 Console.Clear 会抛“句柄无效”。
    /// </summary>
    public static void ClearConsoleIfSupported()
    {
        if (!Console.IsOutputRedirected)
        {
            Console.Clear();
        }
    }
}
