using Old8Lang.AST;
using Old8Lang.Error;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>IL 模式打印值的辅助方法。</summary>
public static class IlPrintHelper
{

    /// <summary>按语言显示规则连接值并写入控制台。</summary>
    /// <param name="values">已经求值的参数。</param>
    /// <param name="newline">是否输出换行。</param>
    public static void Write(object?[] values, bool newline)
    {
        var output = string.Concat(values.Select(VMValueFormatter.ToDisplayString));
        if (newline)
        {
            ExecutionOutput.WriteLine(output);
        }
        else
        {
            ExecutionOutput.Write(output);
        }
    }
}
