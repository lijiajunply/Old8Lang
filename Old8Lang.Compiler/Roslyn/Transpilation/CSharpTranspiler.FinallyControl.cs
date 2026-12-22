using Old8Lang.AST;
using Old8Lang.AST.Statement;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static bool HasFinallyControl(OldStatement statement)
    {
        return statement switch
        {
            TryStatement tryStatement =>
                (tryStatement.FinallyBlock is not null && ContainsControlTransfer(tryStatement.FinallyBlock)) ||
                HasFinallyControl(tryStatement.TryBlock) ||
                tryStatement.CatchClauses.Any(clause => HasFinallyControl(clause.Body)) ||
                (tryStatement.ElseBlock is not null && HasFinallyControl(tryStatement.ElseBlock)) ||
                (tryStatement.FinallyBlock is not null && HasFinallyControl(tryStatement.FinallyBlock)),
            BlockStatement block => block.ImportStatements.Concat(block.OtherStatements).Any(HasFinallyControl),
            IfStatement ifStatement => ifStatement.Children.Any(child => HasFinallyControl(child.Block)) ||
                                       (ifStatement.ElseBlock is not null && HasFinallyControl(ifStatement.ElseBlock)),
            WhileStatement whileStatement => HasFinallyControl(whileStatement.Block),
            ForStatement forStatement => HasFinallyControl(forStatement.Block),
            ForInStatement forIn => HasFinallyControl(forIn.Body),
            AsyncForInStatement asyncFor => HasFinallyControl(asyncFor.Body),
            SwitchStatement switchStatement =>
                switchStatement.SwitchCaseList.Any(item => HasFinallyControl(item.BlockStatement)) ||
                (switchStatement.DefaultBlockStatement is not null &&
                 HasFinallyControl(switchStatement.DefaultBlockStatement)),
            UsingStatement usingStatement => HasFinallyControl(usingStatement.BlockStatement),
            DeferStatement deferStatement => HasFinallyControl(deferStatement.Statement),
            _ => false
        };
    }

    private static bool ContainsControlTransfer(OldStatement statement)
    {
        switch (statement)
        {
            case ReturnStatement or BreakStatement or ContinueStatement:
                return true;
            case BlockStatement block:
                return block.ImportStatements.Concat(block.OtherStatements).Any(ContainsControlTransfer);
            case IfStatement ifStatement:
                return ifStatement.Children.Any(child => ContainsControlTransfer(child.Block)) ||
                       (ifStatement.ElseBlock is not null && ContainsControlTransfer(ifStatement.ElseBlock));
            case WhileStatement whileStatement:
                return ContainsControlTransfer(whileStatement.Block);
            case ForStatement forStatement:
                return ContainsControlTransfer(forStatement.Block);
            case ForInStatement forIn:
                return ContainsControlTransfer(forIn.Body);
            case AsyncForInStatement asyncFor:
                return ContainsControlTransfer(asyncFor.Body);
            case TryStatement tryStatement:
                return ContainsControlTransfer(tryStatement.TryBlock) ||
                       tryStatement.CatchClauses.Any(clause => ContainsControlTransfer(clause.Body)) ||
                       (tryStatement.ElseBlock is not null && ContainsControlTransfer(tryStatement.ElseBlock)) ||
                       (tryStatement.FinallyBlock is not null && ContainsControlTransfer(tryStatement.FinallyBlock));
            case SwitchStatement switchStatement:
                return switchStatement.SwitchCaseList.Any(item => ContainsControlTransfer(item.BlockStatement)) ||
                       (switchStatement.DefaultBlockStatement is not null &&
                        ContainsControlTransfer(switchStatement.DefaultBlockStatement));
            case UsingStatement usingStatement:
                return ContainsControlTransfer(usingStatement.BlockStatement);
            case DeferStatement deferStatement:
                return ContainsControlTransfer(deferStatement.Statement);
            default:
                return false;
        }
    }
}
