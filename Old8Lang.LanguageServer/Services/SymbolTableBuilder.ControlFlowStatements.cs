using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;

namespace Old8Lang.LanguageServer.Services;

public partial class SymbolTableBuilder
{
    private void VisitWhileStatement(WhileStatement whileStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(whileStatement.Condition, scope);
        if (whileStatement.Block is BlockStatement whileBlock)
        {
            var blockScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(whileBlock, whileStatement.Position));
            VisitBlockStatement(whileBlock, blockScope);
        }
        else
        {
            VisitStatement(whileStatement.Block, scope);
        }
    }

    private void VisitForStatement(ForStatement forStatement, SymbolScope scope)
    {
        var loopScope = CreateChildScope(ScopeKind.Loop, scope, CreateDeclarationBlockRange(forStatement.Position, forStatement.Block));

        // C 风格 for 循环初始化变量始终在循环作用域内独立声明（遮蔽外层同名变量）；
        // `_` 是弃元，不进入符号表。
        if (forStatement.Init?.Id != null && !string.IsNullOrEmpty(forStatement.Init.Id.IdName) &&
            forStatement.Init.Id.IdName != "_")
        {
            var id = forStatement.Init.Id;
            var hasExplicit = !string.IsNullOrEmpty(id.AssumptionType);
            var varType = hasExplicit
                ? id.AssumptionType
                : TypeResolver.InferExpressionType(forStatement.Init.Value, scope, RootScope?.Symbols) ?? "any";

            loopScope.Declare(new SymbolInfo
            {
                Name = id.IdName,
                Kind = SymbolKind.Variable,
                Type = varType,
                Location = CreateLocation(id.Position, id.IdName.Length, forStatement.Init.Position),
                HasExplicitTypeAnnotation = hasExplicit
            });
        }

        VisitExpressionForNestedScopes(forStatement.Condition, loopScope);
        VisitBlockStatement(forStatement.Block, loopScope);
    }

    private void VisitForInStatement(ForInStatement forInStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(forInStatement.Expression, scope);

        var bodyBlock = forInStatement.Body as BlockStatement;
        var range = bodyBlock != null
            ? CreateDeclarationBlockRange(forInStatement.Position, bodyBlock)
            : CreateLocation(forInStatement.Position, 3);
        var loopScope = CreateChildScope(ScopeKind.Loop, scope, range);

        foreach (var id in forInStatement.Ids)
        {
            if (string.IsNullOrEmpty(id.IdName) || id.IdName == "_") continue;
            loopScope.Declare(new SymbolInfo
            {
                Name = id.IdName,
                Kind = SymbolKind.Variable,
                Type = string.IsNullOrEmpty(id.AssumptionType) ? "any" : id.AssumptionType,
                Location = CreateLocation(id.Position, id.IdName.Length, forInStatement.Position),
                HasExplicitTypeAnnotation = !string.IsNullOrEmpty(id.AssumptionType)
            });
        }

        if (forInStatement.Filter is not null)
        {
            DeclareIfPatternBindings(forInStatement.Filter, loopScope);
            VisitExpressionForNestedScopes(forInStatement.Filter, loopScope);
        }

        if (bodyBlock != null)
        {
            VisitBlockStatement(bodyBlock, loopScope);
        }
        else
        {
            VisitStatement(forInStatement.Body, loopScope);
        }
    }

    private void VisitAsyncForInStatement(AsyncForInStatement asyncForInStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(asyncForInStatement.Expression, scope);

        var bodyBlock = asyncForInStatement.Body as BlockStatement;
        var range = bodyBlock != null
            ? CreateDeclarationBlockRange(asyncForInStatement.Position, bodyBlock)
            : CreateLocation(asyncForInStatement.Position, 5);
        var loopScope = CreateChildScope(ScopeKind.Loop, scope, range);

        foreach (var id in asyncForInStatement.Ids)
        {
            if (string.IsNullOrEmpty(id.IdName) || id.IdName == "_") continue;
            loopScope.Declare(new SymbolInfo
            {
                Name = id.IdName,
                Kind = SymbolKind.Variable,
                Type = string.IsNullOrEmpty(id.AssumptionType) ? "any" : id.AssumptionType,
                Location = CreateLocation(id.Position, id.IdName.Length, asyncForInStatement.Position),
                HasExplicitTypeAnnotation = !string.IsNullOrEmpty(id.AssumptionType)
            });
        }

        if (asyncForInStatement.Filter is not null)
        {
            DeclareIfPatternBindings(asyncForInStatement.Filter, loopScope);
            VisitExpressionForNestedScopes(asyncForInStatement.Filter, loopScope);
        }

        if (bodyBlock != null)
        {
            VisitBlockStatement(bodyBlock, loopScope);
        }
        else
        {
            VisitStatement(asyncForInStatement.Body, loopScope);
        }
    }

    private void VisitTryStatement(TryStatement tryStatement, SymbolScope scope)
    {
        var tryScopeRange = CreateBlockRange(tryStatement.TryBlock, tryStatement.Position);
        if (tryStatement.ElseBlock != null)
        {
            // else 是 tryScope 的子作用域，父范围必须延伸覆盖它，否则按位置查找作用域时无法进入 else。
            var elseRange = CreateBlockRange(tryStatement.ElseBlock, tryStatement.Position);
            tryScopeRange = new SourceLocation
            {
                Uri = tryScopeRange.Uri,
                Line = tryScopeRange.Line,
                Column = tryScopeRange.Column,
                EndLine = elseRange.EndLine,
                EndColumn = elseRange.EndColumn
            };
        }

        var tryScope = CreateChildScope(ScopeKind.Block, scope, tryScopeRange);
        VisitBlockStatement(tryStatement.TryBlock, tryScope);

        foreach (var clause in tryStatement.CatchClauses)
        {
            var exceptionVar = clause.Variable;
            var catchBlock = clause.Body;
            var startPos = exceptionVar is { Position.Line: > 0 } ? exceptionVar.Position : catchBlock.Position;
            var catchScope = CreateChildScope(ScopeKind.Catch, scope, CreateDeclarationBlockRange(startPos, catchBlock));

            if (clause.BindingKind == CatchBindingKind.Named && exceptionVar != null && !string.IsNullOrEmpty(exceptionVar.IdName))
            {
                var exceptionType = clause.Types.Count == 0
                    ? null
                    : string.Join(" | ", clause.Types.Select(type => type.Name));
                catchScope.Declare(new SymbolInfo
                {
                    Name = exceptionVar.IdName,
                    Kind = SymbolKind.Variable,
                    Type = string.IsNullOrEmpty(exceptionType) ? "Exception" : exceptionType,
                    Location = CreateLocation(exceptionVar.Position, exceptionVar.IdName.Length, catchBlock.Position),
                    HasExplicitTypeAnnotation = !string.IsNullOrEmpty(exceptionType)
                });
            }

            VisitExpressionForNestedScopes(clause.Filter, catchScope);
            VisitBlockStatement(catchBlock, catchScope);
        }

        if (tryStatement.ElseBlock != null)
        {
            // else 是成功分支，可读取 try 内已建立的局部；未确定赋值由共享语义分析诊断。
            var elseScope = CreateChildScope(ScopeKind.Block, tryScope,
                CreateBlockRange(tryStatement.ElseBlock, tryStatement.Position));
            VisitBlockStatement(tryStatement.ElseBlock, elseScope);
        }

        if (tryStatement.FinallyBlock != null)
        {
            var finallyScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(tryStatement.FinallyBlock, tryStatement.Position));
            VisitBlockStatement(tryStatement.FinallyBlock, finallyScope);
        }
    }

    private void VisitUsingStatement(UsingStatement usingStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(usingStatement.ResourceExpression, scope);
        var usingScope = CreateChildScope(
            ScopeKind.Using,
            scope,
            CreateDeclarationBlockRange(usingStatement.Position, usingStatement.BlockStatement));

        if (!string.IsNullOrEmpty(usingStatement.VariableName))
        {
            var resourceType = TypeResolver.InferExpressionType(usingStatement.ResourceExpression, scope, RootScope?.Symbols) ?? "any";
            usingScope.Declare(new SymbolInfo
            {
                Name = usingStatement.VariableName,
                Kind = SymbolKind.Variable,
                Type = resourceType,
                Location = CreateLocation(usingStatement.VariablePosition, usingStatement.VariableName.Length, usingStatement.Position)
            });
        }

        VisitBlockStatement(usingStatement.BlockStatement, usingScope);
    }

    private void VisitSwitchStatement(SwitchStatement switchStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(switchStatement.SwitchExpression, scope);

        foreach (var caseStmt in switchStatement.SwitchCaseList)
        {
            VisitExpressionForNestedScopes(caseStmt.Expression, scope);
            var caseScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(caseStmt.BlockStatement, caseStmt.Position));
            VisitBlockStatement(caseStmt.BlockStatement, caseScope);
        }

        if (switchStatement.DefaultBlockStatement != null)
        {
            var defaultScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(switchStatement.DefaultBlockStatement, switchStatement.Position));
            VisitBlockStatement(switchStatement.DefaultBlockStatement, defaultScope);
        }
    }

    private void VisitSelectStatement(SelectStatement selectStatement, SymbolScope scope)
    {
        foreach (var selectCase in selectStatement.Cases)
        {
            VisitExpressionForNestedScopes(selectCase.ChannelExpression, scope);
            VisitExpressionForNestedScopes(selectCase.SendValueExpression, scope);

            var caseScope = CreateChildScope(ScopeKind.Block, scope, CreateDeclarationBlockRange(selectCase.Position, selectCase.BlockStatement));
            if (!string.IsNullOrEmpty(selectCase.VariableName))
            {
                caseScope.Declare(new SymbolInfo
                {
                    Name = selectCase.VariableName,
                    Kind = SymbolKind.Variable,
                    Type = "any",
                    Location = CreateLocation(selectCase.Position, selectCase.VariableName.Length)
                });
            }

            VisitBlockStatement(selectCase.BlockStatement, caseScope);
        }

        if (selectStatement.DefaultCase != null)
        {
            var defaultScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(selectStatement.DefaultCase, selectStatement.Position));
            VisitBlockStatement(selectStatement.DefaultCase, defaultScope);
        }
    }

    /// <summary>
    /// 在表达式中递归发现 Lambda 表达式并建立对应的词法作用域。
    /// </summary>
    private void VisitExpressionForNestedScopes(LangExpression? expr, SymbolScope scope)
    {
        if (expr == null) return;

        switch (expr)
        {
            case LambdaExpression lambda:
            {
                var lambdaScope = CreateChildScope(
                    ScopeKind.Lambda,
                    scope,
                    CreateLambdaRange(lambda));

                foreach (var param in lambda.Parameters)
                {
                    // `_` 形参一律是弃元，不进入普通符号表；解构隐藏参数保留为合成绑定供降级语句引用
                    if (param.IdName == "_")
                    {
                        continue;
                    }

                    lambdaScope.Declare(new SymbolInfo
                    {
                        Name = param.IdName,
                        Kind = SymbolKind.Parameter,
                        Type = string.IsNullOrEmpty(param.AssumptionType) ? "var" : param.AssumptionType,
                        Location = CreateLocation(param.Position, param.IdName.Length, lambda.Position),
                        HasExplicitTypeAnnotation = !string.IsNullOrEmpty(param.AssumptionType),
                        HasDefaultValue = param.DefaultValue != null,
                        IsParams = param.IsParams,
                        IsSynthetic = IsSyntheticParameter(param)
                    });
                }

                VisitBlockStatement(lambda.Body, lambdaScope);
                break;
            }
            case Operation op:
                if (op.Opera is LangTokenType.Dot or LangTokenType.QuestionDot)
                {
                    VisitExpressionForNestedScopes(op.Left, scope);

                    var receiverName = ExtractReceiverName(op.Left);
                    if (op.Right is CallExpression memberCall)
                    {
                        RecordCallSite(scope, memberCall.Id.IdName, memberCall.Id.Position, memberCall.Position, receiverName, isMemberCall: true);
                        foreach (var arg in memberCall.Arguments) VisitExpressionForNestedScopes(arg, scope);
                        foreach (var named in memberCall.NamedArguments) VisitExpressionForNestedScopes(named.Value, scope);
                    }
                    else if (op.Right is Instance memberInst)
                    {
                        RecordCallSite(scope, memberInst.Id.IdName, memberInst.Id.Position, memberInst.Position, receiverName, isMemberCall: true);
                        foreach (var arg in memberInst.Ids) VisitExpressionForNestedScopes(arg, scope);
                        foreach (var named in memberInst.NamedArgs) VisitExpressionForNestedScopes(named.Value, scope);
                    }
                    else
                    {
                        VisitExpressionForNestedScopes(op.Right, scope);
                    }
                }
                else
                {
                    VisitExpressionForNestedScopes(op.Left, scope);
                    VisitExpressionForNestedScopes(op.Right, scope);
                }
                break;
            case CallExpression call:
                RecordCallSite(scope, call.Id.IdName, call.Id.Position, call.Position, receiverName: null, isMemberCall: false);
                foreach (var arg in call.Arguments) VisitExpressionForNestedScopes(arg, scope);
                foreach (var named in call.NamedArguments) VisitExpressionForNestedScopes(named.Value, scope);
                break;
            case Instance inst:
                RecordCallSite(scope, inst.Id.IdName, inst.Id.Position, inst.Position, receiverName: null, isMemberCall: false);
                foreach (var arg in inst.Ids) VisitExpressionForNestedScopes(arg, scope);
                foreach (var named in inst.NamedArgs) VisitExpressionForNestedScopes(named.Value, scope);
                break;
            case FunctionCallExpression funcCall:
                if (funcCall.FunctionExpression is LangId fnId)
                {
                    RecordCallSite(scope, fnId.IdName, fnId.Position, funcCall.Position, receiverName: null, isMemberCall: false);
                }
                else
                {
                    VisitExpressionForNestedScopes(funcCall.FunctionExpression, scope);
                }
                foreach (var arg in funcCall.Arguments) VisitExpressionForNestedScopes(arg, scope);
                break;
            case TernaryExpression ternary:
                VisitExpressionForNestedScopes(ternary.Condition, scope);
                VisitExpressionForNestedScopes(ternary.TrueExpression, scope);
                VisitExpressionForNestedScopes(ternary.FalseExpression, scope);
                break;
            case AwaitExpression awaitExpr:
                VisitExpressionForNestedScopes(awaitExpr.Expression, scope);
                break;
            case ListLiteralExpression listLit:
                foreach (var el in listLit.Elements) VisitExpressionForNestedScopes(el, scope);
                break;
            case ArrayLiteralExpression arrLit:
                foreach (var el in arrLit.Elements) VisitExpressionForNestedScopes(el, scope);
                break;
            case SpreadElementExpression spread:
                VisitExpressionForNestedScopes(spread.Expression, scope);
                break;
            case TupleLiteralExpression tupleLit:
                foreach (var el in tupleLit.Elements) VisitExpressionForNestedScopes(el, scope);
                break;
        }
    }

    private void RecordCallSite(
        SymbolScope scope,
        string symbolName,
        SourcePosition idPosition,
        SourcePosition fallbackPosition,
        string? receiverName,
        bool isMemberCall)
    {
        if (string.IsNullOrEmpty(symbolName))
        {
            return;
        }

        var callSite = new CallSite
        {
            SymbolName = symbolName,
            Location = CreateLocation(idPosition, symbolName.Length, fallbackPosition),
            ReceiverName = receiverName,
            IsMemberCall = isMemberCall
        };

        var owner = FindEnclosingCallableOwner(scope);
        if (owner != null)
        {
            owner.Calls.Add(callSite);
        }
        else
        {
            TopLevelCalls.Add(callSite);
        }
    }

    private static SymbolInfo? FindEnclosingCallableOwner(SymbolScope scope)
    {
        var current = scope;
        while (current != null)
        {
            if (current.Kind is ScopeKind.Function or ScopeKind.Method && current.OwnerSymbol != null)
            {
                return current.OwnerSymbol;
            }

            current = current.Parent;
        }

        return null;
    }

    private static string? ExtractReceiverName(LangExpression? receiver)
    {
        return receiver switch
        {
            LangId id => id.IdName,
            ThisExpression => "this",
            SuperExpression => "super",
            _ => null
        };
    }

    /// <summary>
    /// 格式化文档注释为 Markdown
    /// </summary>
    private static string FormatDocComment(DocCommentInfo docComment)
    {
        var lines = new List<string>();

        if (!string.IsNullOrEmpty(docComment.Summary))
        {
            lines.Add(docComment.Summary);
            lines.Add("");
        }

        if (docComment.Parameters.Count > 0)
        {
            lines.Add("**参数:**");
            foreach (var param in docComment.Parameters)
            {
                var paramLine = $"- `{param.Name}`";
                if (!string.IsNullOrEmpty(param.Type))
                {
                    paramLine += $" *({param.Type})*";
                }

                if (!string.IsNullOrEmpty(param.Description))
                {
                    paramLine += $": {param.Description}";
                }

                lines.Add(paramLine);
            }

            lines.Add("");
        }

        if (docComment.Returns != null)
        {
            var returnLine = "**返回:**";
            if (!string.IsNullOrEmpty(docComment.Returns.Type))
            {
                returnLine += $" *{docComment.Returns.Type}*";
            }

            if (!string.IsNullOrEmpty(docComment.Returns.Description))
            {
                returnLine += $" - {docComment.Returns.Description}";
            }

            lines.Add(returnLine);
            lines.Add("");
        }

        if (docComment.Throws.Count > 0)
        {
            lines.Add("**异常:**");
            foreach (var throwInfo in docComment.Throws)
            {
                var throwLine = $"- `{throwInfo.Type}`";
                if (!string.IsNullOrEmpty(throwInfo.Description))
                {
                    throwLine += $": {throwInfo.Description}";
                }

                lines.Add(throwLine);
            }

            lines.Add("");
        }

        if (docComment.Examples.Count > 0)
        {
            lines.Add("**示例:**");
            foreach (var example in docComment.Examples)
            {
                lines.Add("```old8lang");
                lines.Add(example);
                lines.Add("```");
            }
        }

        return string.Join("\n", lines);
    }

    private SymbolScope CreateChildScope(
        ScopeKind kind,
        SymbolScope parent,
        SourceLocation range,
        SymbolInfo? ownerSymbol = null)
    {
        var child = new SymbolScope
        {
            Kind = kind,
            Parent = parent,
            Range = range,
            OwnerSymbol = ownerSymbol
        };
        parent.Children.Add(child);
        return child;
    }

} 
