using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private readonly Dictionary<string, Dictionary<string, int>> _enums = new(StringComparer.Ordinal);

    private void InitializeEnums()
    {
        _enums.Clear();
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            if (statement is not EnumInit enumInit) continue;
            var members = new Dictionary<string, int>(StringComparer.Ordinal);
            var currentValue = 0;
            foreach (var (name, valueExpression) in enumInit.Members)
            {
                if (valueExpression is not null)
                {
                    if (!EnumMemberValueEvaluator.TryEvaluate(valueExpression, out currentValue))
                    {
                        throw new CompilerException(
                            $"枚举成员 '{name}' 的值必须是整数常量", valueExpression.Position);
                    }
                }

                if (!members.TryAdd(name, currentValue))
                {
                    throw new CompilerException($"枚举成员 '{name}' 重复定义", enumInit.Position);
                }

                currentValue++;
            }

            _enums[enumInit.EnumName] = members;
        }
    }

    private bool TryEmitEnumMember(Operation operation, out string expression)
    {
        expression = string.Empty;
        if (operation.Opera != LangTokenType.Dot ||
            operation.Left is not LangId enumId ||
            operation.Right is not LangId memberId ||
            !_enums.TryGetValue(enumId.IdName, out var members))
        {
            return false;
        }

        if (!members.TryGetValue(memberId.IdName, out var value))
        {
            throw new NameError(operation.Position, $"{enumId.IdName}.{memberId.IdName}");
        }

        expression =
            $"new global::Old8Lang.AST.Expression.Value.EnumLangValue(" +
            $"{CSharpLiteralEncoder.String(enumId.IdName)}, {CSharpLiteralEncoder.String(memberId.IdName)}, " +
            $"{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {PositionExpression(operation.Position)})";
        return true;
    }
}
