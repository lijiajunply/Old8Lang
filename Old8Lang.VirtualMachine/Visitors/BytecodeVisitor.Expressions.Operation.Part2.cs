using Old8Lang.Syntax;
using Old8Lang.Runtime;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Expressions.Operation.</summary>
public partial class BytecodeVisitor
{

    /// <summary>解析 is / is not 右操作数携带的类型名（含 null 字面量）。</summary>
    private static string ResolveTypeOperandName(LangExpression? right)
    {
        return right switch
        {
            LangId identifier => identifier.IdName,
            TypeLangValue typeValue => typeValue.ToString(),
            NullLangValue => "null",
            ILiteralSyntax { Kind: LiteralKind.Null } => "null",
            ILiteralSyntax { Kind: LiteralKind.String or LiteralKind.RawString } stringLiteral =>
                ((StringLangValue)ScalarLiteralRuntimeValueFactory.Create(stringLiteral)).Value,
            _ => throw new Exception(
                $"类型检查运算符的右操作数必须是类型名称，实际为: {right?.GetType().Name}")
        };
    }

    /// <summary>名称是否指向本文件声明的接口（含只登记在 GenericClasses 的泛型接口）。</summary>
    private bool IsDeclaredInterfaceName(string typeName)
    {
        if (_interfaceTemplates.TryGetValue(typeName, out var template) && template.IsInterface)
        {
            return true;
        }

        return _compiler.GenericClasses.TryGetValue(typeName, out var genericTemplate) &&
               genericTemplate.IsInterface;
    }

    /// <summary>
    /// 生成接口目标的 <c>as</c>：栈上已加载左值时，实现接口则保留原值，否则压入 null。
    /// </summary>
    /// <remarks>
    /// 不直接发 <c>Cast</c>：泛型接口没有字节码接口元数据，<c>Cast</c> 的失败兜底
    /// 认不出该名字是已定义类型，会把原值当作转换结果返回（解释器/IL 为 null）。
    /// </remarks>
    private void EmitInterfaceSafeCast(string typeName)
    {
        Emit(OpCode.Dup);
        Emit(OpCode.IsType, typeName);
        var failJump = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1);
        var endJump = GetCurrentPosition();
        Emit(OpCode.Jump, -1);

        PatchJump(failJump, GetCurrentPosition());
        Emit(OpCode.Pop);
        Emit(OpCode.LoadNull);
        PatchJump(endJump, GetCurrentPosition());
    }

    /// <summary>
    /// 生成运行期类型判定。赋值守卫允许 int 拓宽到 double，而 is 判定必须严格区分，
    /// 因此 double 目标额外排除整型值。
    /// </summary>
    private void EmitStrictTypeCheck(string typeName)
    {
        if (typeName == "double")
        {
            Emit(OpCode.Dup);
            Emit(OpCode.IsType, "int");
            var notDoubleJump = GetCurrentPosition();
            Emit(OpCode.JumpIfTrue, -1);
            Emit(OpCode.IsType, "double");
            var endJump = GetCurrentPosition();
            Emit(OpCode.Jump, -1);

            PatchJump(notDoubleJump, GetCurrentPosition());
            Emit(OpCode.Pop);
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(false));
            PatchJump(endJump, GetCurrentPosition());
            return;
        }

        Emit(OpCode.IsType, typeName);
    }
}
