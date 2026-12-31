using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Compiler 函数 - 编译代码字符串为中间代码
/// </summary>
public sealed class CompilerFunction : BaseGlobalFunction
{
    public override string[] Names => ["Compiler", "compiler"];
    public override string[] ParameterNames => ["code"];
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        if (parameters.Count == 0) return new VoidLangValue();

        var values = EvaluateParameters(parameters, manager);
        if (values[0] is not StringLangValue code)
        {
            throw new TypeError(position, "string", values[0].TypeToString(),
                "Compiler 的 code 参数必须是字符串");
        }

        if (manager.Interpreter is null)
        {
            throw new InvalidOperationError(position, "Compiler 需要解释器上下文");
        }

        // 仅解释模式：解析动态源码并把其中定义的函数登记到当前作用域（CMD-096）。
        var program = manager.Interpreter.BuildModule(code.Value, "<compiler>");
        program.Accept(RuntimeVisitors.CreateInterpreter(manager));
        return new VoidLangValue();
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        // VM 模式下不支持 Compiler,返回 null
        return null;
    }
}
