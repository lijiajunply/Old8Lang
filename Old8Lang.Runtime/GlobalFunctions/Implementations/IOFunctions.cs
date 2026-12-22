using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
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

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        IlPrintHelper.Emit(ilGenerator, local, parameters, newline: false);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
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

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // 从标准输入读一行，null 归一为空串（与解释器 OutputProvider.ReadLine 契约一致）。
        ilGenerator.Emit(OpCodes.Call, typeof(ExecutionInput).GetMethod(nameof(ExecutionInput.ReadLine), Type.EmptyTypes)!);
        var end = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Brtrue, end);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldstr, "");
        ilGenerator.MarkLabel(end);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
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

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local,
        SourcePosition position)
    {
        // 先输出提示（不换行），再从标准输入读一行；与解释器/VM 的输出与读取契约一致。
        if (parameters.Count == 1)
        {
            parameters[0].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var promptType = parameters[0].Accept(new TypeInferenceVisitor(local));
            if (promptType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, promptType);
            }

            ilGenerator.Emit(OpCodes.Call, typeof(InstanceMethods.Core.IlValueBridge)
                .GetMethod(nameof(InstanceMethods.Core.IlValueBridge.Wrap), [typeof(object)])!);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(LangValueType)
                .GetMethod(nameof(LangValueType.ToDisplayString), Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Call, typeof(ExecutionOutput)
                .GetMethod(nameof(ExecutionOutput.Write), [typeof(string)])!);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(ExecutionInput).GetMethod(nameof(ExecutionInput.ReadLine), Type.EmptyTypes)!);
        var end = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Brtrue, end);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldstr, "");
        ilGenerator.MarkLabel(end);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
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

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // IL 模式使用 Console.Error.WriteLine
        if (parameters.Count == 0)
        {
            var errorProp = GlobalMethodInfoCache.GetPropertyGetter(typeof(ExecutionOutput), nameof(ExecutionOutput.Error));
            ilGenerator.Emit(OpCodes.Call, errorProp);
            var writeLineMethod = GlobalMethodInfoCache.GetMethod(typeof(TextWriter), "WriteLine", Type.EmptyTypes);
            ilGenerator.Emit(OpCodes.Callvirt, writeLineMethod);
            return;
        }

        // 与解释器/VM 一致：所有实参按从左到右求值，转成字符串后拼接，只写一次 stderr。
        // 实参依次存进 object[]（值类型装箱），求值顺序与书写顺序相同。
        ilGenerator.Emit(OpCodes.Ldc_I4, parameters.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < parameters.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);

            var expr = parameters[index];
            expr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var exprType = expr.Accept(new TypeInferenceVisitor(local));
            if (exprType is { IsValueType: true })
            {
                // null 推断（未知表达式）不装箱，避免对引用可能为 null 的值发射 box。
                ilGenerator.Emit(OpCodes.Box, exprType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call,
            GlobalMethodInfoCache.GetMethod(typeof(ErrorFunction), nameof(FormatErrorMessage), [typeof(object[])]));

        // Console.Error 必须压在消息字符串之前入栈（callvirt 需要实例在实参下方），
        // 先把拼接结果存进局部槽再按正确顺序重新入栈。
        var messageLocal = ilGenerator.DeclareLocal(typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, messageLocal);

        var errorProperty = GlobalMethodInfoCache.GetPropertyGetter(typeof(ExecutionOutput), nameof(ExecutionOutput.Error));
        ilGenerator.Emit(OpCodes.Call, errorProperty);
        ilGenerator.Emit(OpCodes.Ldloc, messageLocal);
        var writeLineStringMethod = GlobalMethodInfoCache.GetMethod(typeof(TextWriter), "WriteLine", [typeof(string)]);
        ilGenerator.Emit(OpCodes.Callvirt, writeLineStringMethod);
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

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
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

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        var clearMethod = GlobalMethodInfoCache.GetMethod(
            typeof(ClearFunction), nameof(ClearConsoleIfSupported), Type.EmptyTypes);
        if (clearMethod is not null)
        {
            ilGenerator.Emit(OpCodes.Call, clearMethod);
        }
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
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
