using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error.Enhanced;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Implementations;
using Old8Lang.Bytecode.Closures;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - Value节点的实现
/// </summary>
public partial class BytecodeVisitor
{
    // ===== 基础值类型 =====

    public Instruction? VisitIntLangValue(IntLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitDoubleLangValue(DoubleLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitStringLangValue(StringLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitBoolLangValue(BoolLangValue node)
    {
        MarkPosition(node);
        Emit(node.Value ? OpCode.LoadTrue : OpCode.LoadFalse);
        return null;
    }

    public Instruction? VisitCharLangValue(CharLangValue node)
    {
        MarkPosition(node);
        int constIndex = _compiler.ConstantPool.AddConstant(node.Value);
        Emit(OpCode.LoadConst, constIndex);
        return null;
    }

    public Instruction? VisitNullLangValue(NullLangValue node)
    {
        MarkPosition(node);
        Emit(OpCode.LoadNull);
        return null;
    }

    public Instruction? VisitVoidLangValue(VoidLangValue node)
    {
        MarkPosition(node);
        Emit(OpCode.LoadNull); // Void表示为null
        return null;
    }

    // ===== 容器类型 =====

    public Instruction? VisitArrayLangValue(ArrayLangValue node)
    {
        MarkPosition(node);
        if (node.Values.Any(value => value is SpreadElementExpression))
        {
            var localIndex = _compiler.AllocateLocal($"<spread_array_{GetCurrentPosition()}>");
            Emit(OpCode.NewList, 0);
            Emit(OpCode.StoreLocal, localIndex);
            EmitSpreadElements(node.Values, localIndex);
            Emit(OpCode.LoadLocal, localIndex);
            Emit(OpCode.CallNative, new object[] { 1, "__list_to_array" });
            _compiler.FreeLocal(localIndex);
            return null;
        }

        // 为每个元素生成代码
        foreach (var value in node.Values)
        {
            value.Accept(this);
        }

        // 创建数组
        Emit(OpCode.NewArray, node.Values.Count);
        return null;
    }

    public Instruction? VisitListLangValue(ListLangValue node)
    {
        MarkPosition(node);
        if (node.Value.Any(expr => expr is SpreadElementExpression))
        {
            var localIndex = _compiler.AllocateLocal($"<spread_list_{GetCurrentPosition()}>");
            Emit(OpCode.NewList, 0);
            Emit(OpCode.StoreLocal, localIndex);
            EmitSpreadElements(node.Value, localIndex);
            Emit(OpCode.LoadLocal, localIndex);
            _compiler.FreeLocal(localIndex);
            return null;
        }

        // 为每个元素生成代码
        foreach (var expr in node.Value)
        {
            expr.Accept(this);
        }

        // 创建列表
        Emit(OpCode.NewList, node.Value.Count);
        return null;
    }

    /// <summary>
    /// 逐个生成集合元素并追加到目标列表局部变量；展开元素走运行期追加辅助。
    /// </summary>
    private void EmitSpreadElements(IReadOnlyList<LangExpression> elements, int listLocalIndex)
    {
        foreach (var element in elements)
        {
            Emit(OpCode.LoadLocal, listLocalIndex);
            if (element is SpreadElementExpression spread)
            {
                spread.Expression.Accept(this);
                Emit(OpCode.CallNative, new object[] { 2, "__spread_append" });
            }
            else
            {
                element.Accept(this);
                Emit(OpCode.CallNative, new object[] { 2, "__list_append" });
            }

            Emit(OpCode.Pop);
        }
    }

    public Instruction? VisitSpreadElementExpression(SpreadElementExpression node) =>
        throw new InvalidOperationError(node, "展开元素 '...' 只能出现在数组或列表字面量中");

    private void EmitRawCallArguments(IReadOnlyList<LangExpression> args)
    {
        foreach (var arg in args)
        {
            if (arg is SpreadElementExpression spread)
                spread.Expression.Accept(this);
            else
                arg.Accept(this);
        }
    }

    private static string BuildSpreadFlags(IReadOnlyList<LangExpression> args) =>
        string.Concat(args.Select(arg => arg is SpreadElementExpression ? '1' : '0'));

    private void EmitCallSpreadArguments(IReadOnlyList<LangExpression> args, IReadOnlyList<NamedArgument>? namedArgs,
        string funcName, int functionIndex, bool dynamicKind)
    {
        EmitRawCallArguments(args);
        var named = namedArgs ?? [];
        foreach (var namedArg in named)
            namedArg.Value.Accept(this);
        var namedNames = named.Count > 0 ? [.. named.Select(na => na.Name)] : Array.Empty<string>();
        Emit(OpCode.CallSpread, new object[]
        {
            dynamicKind ? 1 : 0, args.Count, named.Count, funcName, namedNames,
            dynamicKind ? -1 : functionIndex, BuildSpreadFlags(args)
        });
    }

    public Instruction? VisitDictionaryLangValue(DictionaryLangValue node)
    {
        MarkPosition(node);
        // 生成所有键值对的代码
        foreach (var tuple in node.Tuples)
        {
            // 访问元组，会生成键和值的代码
            tuple.Accept(this);
        }

        // 创建字典，参数是键值对的数量
        Emit(OpCode.NewDict, node.Tuples.Count);
        return null;
    }

    public Instruction? VisitTupleLangValue(TupleLangValue node)
    {
        MarkPosition(node);
        // 生成所有元素的代码
        foreach (var element in node.Elements)
        {
            element.Accept(this);
        }

        // 创建元组，参数是元素数量
        Emit(OpCode.NewTuple, node.Elements.Count);
        var fieldNames = node.GetFieldNames();
        if (fieldNames is not null)
        {
            Emit(OpCode.Dup);
            Emit(OpCode.SetField, "\u0003" + string.Join(",", fieldNames.Select(n => n ?? string.Empty)));
        }
        return null;
    }

    // ===== 其他值类型 - 默认实现 =====
    // 说明：这些节点在字节码模式下没有对应实现。此处必须显式报错而不是静默返回 null——
    // 静默返回会让表达式不产出任何字节码，栈随之失衡，最终在无关指令处抛出
    // "Stack empty" 之类的错误，报出的原因和位置都与真实问题无关。

    public Instruction? VisitAnyLangValue(AnyLangValue node) =>
        throw new VmUnsupportedError(node, "类实例值参与表达式求值");

    public Instruction? VisitAsyncGeneratorLangValue(AsyncGeneratorLangValue node) =>
        throw new VmUnsupportedError(node, "异步生成器值");

    public Instruction? VisitAsyncStreamLangValue(AsyncStreamLangValue node) =>
        throw new VmUnsupportedError(node, "异步流值");

    public Instruction? VisitAsyncSequenceLangValue(AsyncSequenceLangValue node) =>
        throw new VmUnsupportedError(node, "异步序列值");

    public Instruction? VisitCancellationTokenLangValue(CancellationTokenLangValue node) =>
        throw new VmUnsupportedError(node, "CancellationToken");

    public Instruction? VisitCancellationTokenSourceLangValue(CancellationTokenSourceLangValue node) =>
        throw new VmUnsupportedError(node, "CancellationTokenSource");

    public Instruction? VisitErrorLangValue(ErrorLangValue node) =>
        throw new VmUnsupportedError(node, "错误值（ErrorValue）");

    public Instruction? VisitGeneratorLangValue(GeneratorLangValue node) =>
        throw new VmUnsupportedError(node, "生成器值");
}

