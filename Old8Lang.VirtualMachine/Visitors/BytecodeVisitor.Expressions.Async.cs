using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 异步表达式
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitAwaitExpression(AwaitExpression node)
    {
        MarkPosition(node);
        // 生成被 await 的表达式代码（应该返回 Task ID）
        node.Expression.Accept(this);

        // 发出 Await 指令
        Emit(node.IgnoreCancellation ? OpCode.AwaitUncancellable : OpCode.Await);

        return null;
    }


    public Instruction? VisitAsyncStreamExpression(AsyncStreamExpression node)
    {
        MarkPosition(node);
        // 异步流表达式: async { block }
        // 创建一个匿名异步生成器函数来包装块

        // node.Block 是主构造参数 block 绑定的公开属性；按 "Block" 反射取不到该参数
        var block = node.Block;

        // 编译为异步生成器函数
        var funcName = $"<async_stream_{GetCurrentPosition()}>";
        var parameters = new List<string>();
        var parameterTypes = new List<string>();
        var defaultValues = new List<object?>();

        // 编译异步生成器函数
        _compiler.CompileAsyncGeneratorFunction(funcName, parameters, parameterTypes, defaultValues, block,
            declarationPosition: node.Position);

        // 调用函数（无参数）
        Emit(OpCode.Call, new object[] { 0, funcName });

        return null;
    }


}
