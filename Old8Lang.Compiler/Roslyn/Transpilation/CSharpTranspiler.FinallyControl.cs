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

    private static bool ContainsControlTransfer(OldStatement statement, bool insideLoop = false)
    {
        switch (statement)
        {
            case ReturnStatement:
                return true;
            case BreakStatement or ContinueStatement:
                return !insideLoop;
            case BlockStatement block:
                return block.ImportStatements.Concat(block.OtherStatements)
                    .Any(child => ContainsControlTransfer(child, insideLoop));
            case IfStatement ifStatement:
                return ifStatement.Children.Any(child => ContainsControlTransfer(child.Block, insideLoop)) ||
                       (ifStatement.ElseBlock is not null && ContainsControlTransfer(ifStatement.ElseBlock, insideLoop));
            case WhileStatement whileStatement:
                return ContainsControlTransfer(whileStatement.Block, insideLoop: true);
            case ForStatement forStatement:
                return ContainsControlTransfer(forStatement.Init, insideLoop) ||
                       ContainsControlTransfer(forStatement.Operation, insideLoop) ||
                       ContainsControlTransfer(forStatement.Block, insideLoop: true);
            case ForInStatement forIn:
                return ContainsControlTransfer(forIn.Body, insideLoop: true);
            case AsyncForInStatement asyncFor:
                return ContainsControlTransfer(asyncFor.Body, insideLoop: true);
            case TryStatement tryStatement:
                return ContainsControlTransfer(tryStatement.TryBlock, insideLoop) ||
                       tryStatement.CatchClauses.Any(clause => ContainsControlTransfer(clause.Body, insideLoop)) ||
                       (tryStatement.ElseBlock is not null && ContainsControlTransfer(tryStatement.ElseBlock, insideLoop)) ||
                       (tryStatement.FinallyBlock is not null && ContainsControlTransfer(tryStatement.FinallyBlock, insideLoop));
            case SwitchStatement switchStatement:
                return switchStatement.SwitchCaseList.Any(item => ContainsControlTransfer(item.BlockStatement, insideLoop)) ||
                       (switchStatement.DefaultBlockStatement is not null &&
                        ContainsControlTransfer(switchStatement.DefaultBlockStatement, insideLoop));
            case SelectStatement selectStatement:
                return selectStatement.Cases.Any(item => ContainsControlTransfer(item.BlockStatement, insideLoop)) ||
                       (selectStatement.DefaultCase is not null &&
                        ContainsControlTransfer(selectStatement.DefaultCase, insideLoop));
            case UsingStatement usingStatement:
                return ContainsControlTransfer(usingStatement.BlockStatement, insideLoop);
            case AsyncScopeStatement asyncScope:
                return ContainsControlTransfer(asyncScope.Block, insideLoop);
            case DeferStatement deferStatement:
                return ContainsControlTransfer(deferStatement.Statement, insideLoop);
            default:
                return false;
        }
    }
}