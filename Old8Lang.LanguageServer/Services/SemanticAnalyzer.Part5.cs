using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Syntax;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from SemanticAnalyzer.</summary>
public partial class SemanticAnalyzer
{

    private void AnalyzeStatement(
        IOldLangTree statement,
        SymbolScope currentScope,
        SymbolInfo? enclosingCallable,
        HashSet<string> activeGenerics)
    {
        switch (statement)
        {
            case FuncInit funcInit:
            {
                var funcSymbol = funcInit.Id != null && currentScope.Symbols.TryGetValue(funcInit.Id.IdName, out var sym)
                    ? sym
                    : null;
                var funcScope = FindChildScopeForOwner(currentScope, ScopeKind.Function, funcSymbol)
                                ?? FindChildScopeAt(currentScope, funcInit.Position);
                var nextGenerics = ExtendGenerics(activeGenerics, funcSymbol?.GenericParameters);
                AnalyzeBlock(funcInit.Body, funcScope, funcSymbol, nextGenerics);
                break;
            }

            case AsyncFuncInit asyncFuncInit:
            {
                var funcSymbol = asyncFuncInit.Id != null && currentScope.Symbols.TryGetValue(asyncFuncInit.Id.IdName, out var sym)
                    ? sym
                    : null;
                var funcScope = FindChildScopeForOwner(currentScope, ScopeKind.Function, funcSymbol)
                                ?? FindChildScopeAt(currentScope, asyncFuncInit.Position);
                var nextGenerics = ExtendGenerics(activeGenerics, funcSymbol?.GenericParameters);
                AnalyzeBlock(asyncFuncInit.Body, funcScope, funcSymbol, nextGenerics);
                break;
            }

            case ClassInit classInit:
                AnalyzeClass(classInit, currentScope, activeGenerics);
                break;

            case SetStatement setStmt:
                AnalyzeSetStatement(setStmt, currentScope, activeGenerics);
                break;

            case ReturnStatement returnStmt:
                AnalyzeReturnStatement(returnStmt, currentScope, enclosingCallable, activeGenerics);
                break;

            case FuncRunStatement runStmt:
                if (runStmt.Expression != null)
                {
                    AnalyzeExpression(runStmt.Expression, currentScope, activeGenerics);
                }
                break;

            case ThrowStatement throwStmt:
                if (throwStmt.Expression is not null)
                {
                    AnalyzeExpression(throwStmt.Expression, currentScope, activeGenerics);
                }

                if (throwStmt.CauseExpression is not null)
                {
                    AnalyzeExpression(throwStmt.CauseExpression, currentScope, activeGenerics);
                }
                break;

            case YieldStatement yieldStmt:
                AnalyzeExpression(yieldStmt.YieldExpression, currentScope, activeGenerics);
                break;

            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    var branchScope = FindChildScopeAt(currentScope, child.Condition.Position);
                    if (ReferenceEquals(branchScope, currentScope))
                        branchScope = FindChildScopeAt(currentScope, child.Block.Position);
                    AnalyzeExpression(child.Condition, branchScope, activeGenerics);
                    AnalyzeBlock(child.Block, branchScope, enclosingCallable, activeGenerics);
                }

                if (ifStmt.ElseBlock != null)
                {
                    var elseScope = FindChildScopeAt(currentScope, ifStmt.ElseBlock.Position);
                    AnalyzeBlock(ifStmt.ElseBlock, elseScope, enclosingCallable, activeGenerics);
                }
                break;

            case WhileStatement whileStmt:
            {
                AnalyzeExpression(whileStmt.Condition, currentScope, activeGenerics);
                var blockScope = FindChildScopeAt(currentScope, whileStmt.Block.Position);
                if (whileStmt.Block is BlockStatement wb)
                {
                    AnalyzeBlock(wb, blockScope, enclosingCallable, activeGenerics);
                }
                else
                {
                    AnalyzeStatement(whileStmt.Block, blockScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case ForStatement forStmt:
            {
                var loopScope = FindChildScopeAt(currentScope, forStmt.Position, ScopeKind.Loop);
                AnalyzeSetStatement(forStmt.Init, loopScope, activeGenerics);
                AnalyzeExpression(forStmt.Condition, loopScope, activeGenerics);
                AnalyzeStatement(forStmt.Operation, loopScope, enclosingCallable, activeGenerics);
                AnalyzeBlock(forStmt.Block, loopScope, enclosingCallable, activeGenerics);
                break;
            }

            case ForInStatement forInStmt:
            {
                AnalyzeExpression(forInStmt.Expression, currentScope, activeGenerics);
                var loopScope = FindChildScopeAt(currentScope, forInStmt.Position, ScopeKind.Loop);
                if (forInStmt.Body is BlockStatement fb)
                {
                    AnalyzeBlock(fb, loopScope, enclosingCallable, activeGenerics);
                }
                else
                {
                    AnalyzeStatement(forInStmt.Body, loopScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case AsyncForInStatement asyncForInStmt:
            {
                AnalyzeExpression(asyncForInStmt.Expression, currentScope, activeGenerics);
                var loopScope = FindChildScopeAt(currentScope, asyncForInStmt.Position, ScopeKind.Loop);
                if (asyncForInStmt.Body is BlockStatement afb)
                {
                    AnalyzeBlock(afb, loopScope, enclosingCallable, activeGenerics);
                }
                else
                {
                    AnalyzeStatement(asyncForInStmt.Body, loopScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case TryStatement tryStmt:
            {
                var tryScope = FindChildScopeAt(currentScope, tryStmt.TryBlock.Position);
                AnalyzeBlock(tryStmt.TryBlock, tryScope, enclosingCallable, activeGenerics);

                foreach (var clause in tryStmt.CatchClauses)
                {
                    var catchScope = FindChildScopeAt(currentScope, clause.Body.Position, ScopeKind.Catch);
                    ReportCatchVariableShadowing(clause, currentScope);
                    if (clause.Filter != null)
                    {
                        AnalyzeExpression(clause.Filter, catchScope, activeGenerics);
                    }

                    AnalyzeBlock(clause.Body, catchScope, enclosingCallable, activeGenerics);
                }

                if (tryStmt.ElseBlock != null)
                {
                    var elseScope = FindChildScopeAt(currentScope, tryStmt.ElseBlock.Position);
                    AnalyzeBlock(tryStmt.ElseBlock, elseScope, enclosingCallable, activeGenerics);
                }

                if (tryStmt.FinallyBlock != null)
                {
                    var finallyScope = FindChildScopeAt(currentScope, tryStmt.FinallyBlock.Position);
                    AnalyzeBlock(tryStmt.FinallyBlock, finallyScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case UsingStatement usingStmt:
            {
                AnalyzeExpression(usingStmt.ResourceExpression, currentScope, activeGenerics);
                var usingScope = FindChildScopeAt(currentScope, usingStmt.Position, ScopeKind.Using);
                AnalyzeBlock(usingStmt.BlockStatement, usingScope, enclosingCallable, activeGenerics);
                break;
            }

            case SwitchStatement switchStmt:
            {
                AnalyzeExpression(switchStmt.SwitchExpression, currentScope, activeGenerics);
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    AnalyzeExpression(caseStmt.Expression, currentScope, activeGenerics);
                    var caseScope = FindChildScopeAt(currentScope, caseStmt.BlockStatement.Position);
                    AnalyzeBlock(caseStmt.BlockStatement, caseScope, enclosingCallable, activeGenerics);
                }

                if (switchStmt.DefaultBlockStatement != null)
                {
                    var defaultScope = FindChildScopeAt(currentScope, switchStmt.DefaultBlockStatement.Position);
                    AnalyzeBlock(switchStmt.DefaultBlockStatement, defaultScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case SelectStatement selectStmt:
            {
                foreach (var selectCase in selectStmt.Cases)
                {
                    AnalyzeExpression(selectCase.ChannelExpression, currentScope, activeGenerics);
                    if (selectCase.SendValueExpression != null)
                    {
                        AnalyzeExpression(selectCase.SendValueExpression, currentScope, activeGenerics);
                    }

                    var caseScope = FindChildScopeAt(currentScope, selectCase.BlockStatement.Position);
                    AnalyzeBlock(selectCase.BlockStatement, caseScope, enclosingCallable, activeGenerics);
                }

                if (selectStmt.DefaultCase != null)
                {
                    var defaultScope = FindChildScopeAt(currentScope, selectStmt.DefaultCase.Position);
                    AnalyzeBlock(selectStmt.DefaultCase, defaultScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case DeferStatement deferStmt:
                AnalyzeStatement(deferStmt.Statement, currentScope, enclosingCallable, activeGenerics);
                break;

            case BlockStatement nestedBlock:
            {
                var nestedScope = FindChildScopeAt(currentScope, nestedBlock.Position);
                AnalyzeBlock(nestedBlock, nestedScope, enclosingCallable, activeGenerics);
                break;
            }
        }
    }
}
