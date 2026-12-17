using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.AST.Visitor;

public partial class BytecodeVisitor
{
    private void EmitErrorNativeCall(string helper, IReadOnlyList<object> head, IReadOnlyList<object> tail,
        IReadOnlyList<LangExpression> positional, IReadOnlyList<NamedArgument>? named)
    {
        named ??= [];
        int total = head.Count + 2 + named.Count + tail.Count + positional.Count + named.Count;
        foreach (var value in head)
            Emit(OpCode.LoadConst, _compiler.AddConstant(value));
        Emit(OpCode.LoadConst, _compiler.AddConstant(positional.Count));
        Emit(OpCode.LoadConst, _compiler.AddConstant(named.Count));
        foreach (var item in named)
            Emit(OpCode.LoadConst, _compiler.AddConstant(item.Name));
        foreach (var value in tail)
            Emit(OpCode.LoadConst, _compiler.AddConstant(value));
        foreach (var argument in positional)
            argument.Accept(this);
        foreach (var item in named)
            item.Value.Accept(this);
        Emit(OpCode.CallNative, new object[] { total, helper });
    }

    private void EmitErrorNoValueCall(string helper, params object[] constants)
    {
        foreach (var value in constants)
            Emit(OpCode.LoadConst, _compiler.AddConstant(value));
        Emit(OpCode.CallNative, new object[] { constants.Length, helper });
        Emit(OpCode.Pop);
    }

    private void EmitBusinessDefaultInit(IReadOnlyList<LangExpression> positional,
        IReadOnlyList<NamedArgument>? named, SourcePosition position)
    {
        named ??= [];
        Emit(OpCode.Dup);
        Emit(OpCode.LoadConst, _compiler.AddConstant(positional.Count));
        Emit(OpCode.LoadConst, _compiler.AddConstant(named.Count));
        foreach (var item in named)
            Emit(OpCode.LoadConst, _compiler.AddConstant(item.Name));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.Column));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.FileName ?? string.Empty));
        foreach (var argument in positional)
            argument.Accept(this);
        foreach (var item in named)
            item.Value.Accept(this);
        int total = 1 + 2 + named.Count + 3 + positional.Count + named.Count;
        Emit(OpCode.CallNative, new object[] { total, "__error_business_default_init" });
        Emit(OpCode.Pop);
    }

    private void EmitBusinessEnsure(SourcePosition position)
    {
        Emit(OpCode.Dup);
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.Column));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.FileName ?? string.Empty));
        Emit(OpCode.CallNative, new object[] { 4, "__error_business_ensure" });
        Emit(OpCode.Pop);
    }
}
