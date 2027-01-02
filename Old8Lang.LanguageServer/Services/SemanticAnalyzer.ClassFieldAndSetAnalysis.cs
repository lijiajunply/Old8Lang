using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

public partial class SemanticAnalyzer
{
    private void AnalyzeClass(ClassInit classInit, SymbolScope parentScope, HashSet<string> activeGenerics)
    {
        var classSymbol = parentScope.Symbols.TryGetValue(classInit.ClassName, out var sym) ? sym : null;
        var classScope = FindChildScopeForOwner(parentScope, ScopeKind.Class, classSymbol)
                         ?? FindChildScopeAt(parentScope, classInit.Position, ScopeKind.Class);
        var classGenerics = ExtendGenerics(activeGenerics, classSymbol?.GenericParameters);

        foreach (var memberStmt in classInit.Body.ImportStatements.Concat(classInit.Body.OtherStatements))
        {
            switch (memberStmt)
            {
                case ClassFieldSetStatement fieldSet:
                    AnalyzeFieldInitializer(fieldSet.Id, fieldSet.Value, classScope, classGenerics);
                    break;

                case SetStatement { Id: not null } plainField:
                    AnalyzeFieldInitializer(plainField.Id, plainField.Value, classScope, classGenerics);
                    break;

                case ClassFuncInitStatement methodStmt:
                {
                    var methodSymbol = classSymbol?.Members.GetValueOrDefault(methodStmt.Id.IdName);
                    var methodScope = FindChildScopeForOwner(classScope, ScopeKind.Method, methodSymbol)
                                      ?? FindChildScopeAt(classScope, methodStmt.Position, ScopeKind.Method);
                    var methodGenerics = ExtendGenerics(classGenerics, methodSymbol?.GenericParameters);
                    AnalyzeBlock(methodStmt.Function.Body, methodScope, methodSymbol, methodGenerics);
                    break;
                }

                case FuncInit plainMethod when plainMethod.Id != null:
                {
                    var methodSymbol = classSymbol?.Members.GetValueOrDefault(plainMethod.Id.IdName);
                    var methodScope = FindChildScopeForOwner(classScope, ScopeKind.Method, methodSymbol)
                                      ?? FindChildScopeAt(classScope, plainMethod.Position, ScopeKind.Method);
                    var methodGenerics = ExtendGenerics(classGenerics, methodSymbol?.GenericParameters);
                    AnalyzeBlock(plainMethod.Body, methodScope, methodSymbol, methodGenerics);
                    break;
                }

                case ClassInit nestedClass:
                    AnalyzeClass(nestedClass, classScope, classGenerics);
                    break;
            }
        }
    }

    private void AnalyzeFieldInitializer(
        LangId fieldId,
        LangExpression valueExpr,
        SymbolScope classScope,
        HashSet<string> activeGenerics)
    {
        // 解析器为无初始值的字段声明（public name: string）合成与 fieldId 同位置的 null 字面量，不视为赋值
        if (IsSyntheticNullInitializer(fieldId.Position, valueExpr))
        {
            return;
        }

        AnalyzeExpression(valueExpr, classScope, activeGenerics);

        if (!string.IsNullOrEmpty(fieldId.AssumptionType))
        {
            var actualType = InferExpressionType(valueExpr, classScope);
            if (!string.IsNullOrEmpty(actualType) &&
                !TypeResolver.IsAssignableTo(actualType, fieldId.AssumptionType, _combinedSymbols, workspaceIndex, document.Uri, activeGenerics))
            {
                AddDiagnostic(
                    DiagnosticSeverity.Error,
                    $"类型不匹配: 无法将 '{actualType}' 赋值给 '{fieldId.AssumptionType}' 类型的字段 '{fieldId.IdName}'",
                    valueExpr.Position.Line > 0 ? valueExpr.Position : fieldId.Position);
            }
        }
    }

    private void AnalyzeSetStatement(SetStatement setStmt, SymbolScope scope, HashSet<string> activeGenerics)
    {
        if (setStmt.Id != null && IsSyntheticNullInitializer(setStmt.Id.Position, setStmt.Value))
        {
            return;
        }

        // 分析右值表达式
        if (setStmt.Value != null)
        {
            AnalyzeExpression(setStmt.Value, scope, activeGenerics);
        }

        // 普通变量赋值：x <- expr 或 x: type <- expr
        if (setStmt.Id != null && !string.IsNullOrEmpty(setStmt.Id.IdName))
        {
            var varName = setStmt.Id.IdName;
            var rhsType = setStmt.Value != null ? InferExpressionType(setStmt.Value, scope) : null;

            string? expectedType = !string.IsNullOrEmpty(setStmt.Id.AssumptionType)
                ? setStmt.Id.AssumptionType
                : null;

            if (expectedType == null)
            {
                var line = Math.Max(0, setStmt.Id.Position.Line - 1);
                var col = Math.Max(0, setStmt.Id.Position.Column);
                var existing = scope.Resolve(varName, line, col);
                if (existing is { HasExplicitTypeAnnotation: true } && !string.IsNullOrEmpty(existing.Type))
                {
                    expectedType = existing.Type;
                }
            }

            if (!string.IsNullOrEmpty(expectedType) && !string.IsNullOrEmpty(rhsType) &&
                !TypeResolver.IsAssignableTo(rhsType, expectedType, _combinedSymbols, workspaceIndex, document.Uri, activeGenerics))
            {
                AddDiagnostic(
                    DiagnosticSeverity.Error,
                    $"类型不匹配: 无法将 '{rhsType}' 赋值给 '{expectedType}' 类型的变量 '{varName}'",
                    setStmt.Value?.Position.Line > 0 ? setStmt.Value.Position : setStmt.Id.Position);
            }

            return;
        }

        // 复杂左值赋值（成员访问 obj.field <- val 或索引 arr[i] <- val）
        if (setStmt.LeftExpression != null)
        {
            AnalyzeLeftExpression(setStmt.LeftExpression, setStmt.Value, scope, activeGenerics);
        }
    }

    private void AnalyzeLeftExpression(
        LangExpression leftExpr,
        LangExpression? valueExpr,
        SymbolScope scope,
        HashSet<string> activeGenerics)
    {
        switch (leftExpr)
        {
            // 与语法解析器保持同步：?. 不能出现在赋值目标中
            case Operation { Opera: LangTokenType.QuestionDot } safeDotOp:
            {
                AddDiagnostic(
                    DiagnosticSeverity.Error,
                    "安全成员访问 '?.' 不能作为赋值目标；它只用于读取，赋值请使用普通成员访问 '.'",
                    safeDotOp.Position);
                AnalyzeDotOperation(safeDotOp, scope, activeGenerics);
                break;
            }

            case Operation { Opera: LangTokenType.Dot } dotOp:
            {
                var member = AnalyzeDotOperation(dotOp, scope, activeGenerics);
                if (member is { HasExplicitTypeAnnotation: true } && valueExpr != null)
                {
                    var rhsType = InferExpressionType(valueExpr, scope);
                    var memberType = TypeResolver.ExtractReturnType(member.Type);
                    if (!string.IsNullOrEmpty(rhsType) && !string.IsNullOrEmpty(memberType) &&
                        !TypeResolver.IsAssignableTo(rhsType, memberType, _combinedSymbols, workspaceIndex, document.Uri, activeGenerics))
                    {
                        AddDiagnostic(
                            DiagnosticSeverity.Error,
                            $"类型不匹配: 无法将 '{rhsType}' 赋值给 '{memberType}' 类型的成员 '{member.Name}'",
                            valueExpr.Position.Line > 0 ? valueExpr.Position : dotOp.Position);
                    }
                }
                break;
            }

            case Operation { Left: LangId { IdName: "array_destruct" or "object_destruct" } }:
                // 解构赋值的合成左值节点不作未定义检查
                break;

            case TupleLiteralExpression:
                // 元组解构目标（含形参解构降级语句）的绑定名由符号表声明，不作为读取检查。
                break;

            default:
                AnalyzeExpression(leftExpr, scope, activeGenerics);
                break;
        }
    }

    private void AnalyzeReturnStatement(
        ReturnStatement returnStmt,
        SymbolScope scope,
        SymbolInfo? enclosingCallable,
        HashSet<string> activeGenerics)
    {
        if (returnStmt.Expression != null)
        {
            AnalyzeExpression(returnStmt.Expression, scope, activeGenerics);
        }

        if (enclosingCallable is not { HasExplicitTypeAnnotation: true })
        {
            return;
        }

        var expectedReturn = TypeResolver.ExtractReturnType(enclosingCallable.Type);
        if (string.IsNullOrEmpty(expectedReturn) ||
            string.Equals(expectedReturn, "void", StringComparison.OrdinalIgnoreCase) ||
            TypeResolver.IsDynamicType(expectedReturn))
        {
            return;
        }

        if (returnStmt.Expression == null)
        {
            return;
        }

        var actualType = InferExpressionType(returnStmt.Expression, scope);
        if (!string.IsNullOrEmpty(actualType) &&
            !TypeResolver.IsAssignableTo(actualType, expectedReturn, _combinedSymbols, workspaceIndex, document.Uri, activeGenerics))
        {
            AddDiagnostic(
                DiagnosticSeverity.Error,
                $"返回类型不匹配: 期望 '{expectedReturn}'，实际为 '{actualType}'",
                returnStmt.Expression.Position.Line > 0 ? returnStmt.Expression.Position : returnStmt.Position);
        }
    }

    private void AnalyzeExpression(LangExpression? expr, SymbolScope scope, HashSet<string> activeGenerics)
    {
        if (expr == null)
        {
            return;
        }

        switch (expr)
        {
            case ScalarLiteralExpression:
            case IntLangValue:
            case DoubleLangValue:
            case StringLangValue:
            case CharLangValue:
            case BoolLangValue:
            case NullLangValue:
            case ThisExpression:
            case SuperExpression:
                break;

            case LangId id:
                AnalyzeIdentifierRead(id, scope);
                break;

            case PatternConditionExpression patternCondition:
                AnalyzeExpression(patternCondition.MatchedValue, scope, activeGenerics);
                break;

            case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dotOp:
                AnalyzeDotOperation(dotOp, scope, activeGenerics);
                break;

            case Operation { Opera: LangTokenType.As } asOp:
                AnalyzeExpression(asOp.Left, scope, activeGenerics);
                // 右侧是类型名，不做变量未定义检查
                break;

            case Operation op:
                AnalyzeExpression(op.Left, scope, activeGenerics);
                AnalyzeExpression(op.Right, scope, activeGenerics);
                break;

            case CallExpression call:
                AnalyzeDirectCall(call.Id, call.Arguments, call.NamedArguments, scope, activeGenerics);
                break;

            case Instance inst:
                AnalyzeDirectCall(inst.Id, inst.Ids, inst.NamedArgs, scope, activeGenerics);
                break;

            case FunctionCallExpression funcCall:
                AnalyzeFunctionCallExpression(funcCall, scope, activeGenerics);
                break;

            case GenericInstanceExpression genInst:
                if (genInst.BaseExpression is LangId genBaseId)
                {
                    AnalyzeIdentifierRead(genBaseId, scope);
                }
                else
                {
                    AnalyzeExpression(genInst.BaseExpression, scope, activeGenerics);
                }
                break;

            case LambdaExpression lambda:
            {
                var lambdaScope = FindChildScopeAt(scope, lambda.Position, ScopeKind.Lambda);
                AnalyzeBlock(lambda.Body, lambdaScope, enclosingCallable: null, activeGenerics);
                break;
            }

            case TernaryExpression ternary:
                AnalyzeExpression(ternary.Condition, scope, activeGenerics);
                AnalyzeExpression(ternary.TrueExpression, scope, activeGenerics);
                AnalyzeExpression(ternary.FalseExpression, scope, activeGenerics);
                break;

            case AwaitExpression awaitExpr:
                AnalyzeExpression(awaitExpr.Expression, scope, activeGenerics);
                break;

            case StringTemplateValue template:
                foreach (var item in template.ExpressionList)
                {
                    AnalyzeExpression(item, scope, activeGenerics);
                }
                break;

            case ListLiteralExpression listLit:
                foreach (var el in listLit.Elements)
                {
                    AnalyzeExpression(el, scope, activeGenerics);
                }
                break;

            case ArrayLiteralExpression arrayLit:
                foreach (var el in arrayLit.Elements)
                {
                    AnalyzeExpression(el, scope, activeGenerics);
                }
                break;

            case SpreadElementExpression spreadExpr:
                AnalyzeExpression(spreadExpr.Expression, scope, activeGenerics);
                break;

            case DictionaryLiteralExpression dictLit:
                foreach (var (k, v) in dictLit.Entries)
                {
                    AnalyzeExpression(k, scope, activeGenerics);
                    AnalyzeExpression(v, scope, activeGenerics);
                }
                break;

            case TupleLiteralExpression tupleLit:
                foreach (var el in tupleLit.Elements)
                {
                    AnalyzeExpression(el, scope, activeGenerics);
                }
                break;

            case RangeLiteralExpression rangeLit:
                AnalyzeExpression(rangeLit.Start, scope, activeGenerics);
                AnalyzeExpression(rangeLit.End, scope, activeGenerics);
                AnalyzeExpression(rangeLit.Step, scope, activeGenerics);
                break;

            case IndexExpression indexExpr:
                AnalyzeExpression(indexExpr.Target, scope, activeGenerics);
                AnalyzeExpression(indexExpr.Key, scope, activeGenerics);
                break;

            case SliceExpression sliceExpr:
                AnalyzeExpression(sliceExpr.Id, scope, activeGenerics);
                AnalyzeExpression(sliceExpr.Start, scope, activeGenerics);
                AnalyzeExpression(sliceExpr.End, scope, activeGenerics);
                AnalyzeExpression(sliceExpr.Step, scope, activeGenerics);
                break;

            case NestedIndexExpression nestedIdx:
                AnalyzeExpression(nestedIdx.Target, scope, activeGenerics);
                AnalyzeExpression(nestedIdx.Index, scope, activeGenerics);
                break;

            case NestedSliceExpression nestedSlice:
                AnalyzeExpression(nestedSlice.Target, scope, activeGenerics);
                AnalyzeExpression(nestedSlice.Start, scope, activeGenerics);
                AnalyzeExpression(nestedSlice.End, scope, activeGenerics);
                AnalyzeExpression(nestedSlice.Step, scope, activeGenerics);
                break;

            case MatchExpression matchExpr:
                AnalyzeMatchExpression(matchExpr, scope, activeGenerics);
                break;

            case ListComprehension comp:
                AnalyzeListComprehension(comp, scope, activeGenerics);
                break;
        }
    }

    private void AnalyzeMatchExpression(MatchExpression matchExpr, SymbolScope scope, HashSet<string> activeGenerics)
    {
        AnalyzeExpression(matchExpr.MatchValue, scope, activeGenerics);
        foreach (var matchCase in matchExpr.Cases)
        {
            var caseScope = new SymbolScope
            {
                Kind = ScopeKind.Block,
                Parent = scope,
                Range = scope.Range
            };

            if (!string.IsNullOrEmpty(matchCase.BindingVariable) && matchCase.BindingVariable != "_")
            {
                var binding = new SymbolInfo
                {
                    Name = matchCase.BindingVariable,
                    Kind = SymbolKind.Variable,
                    Type = !string.IsNullOrEmpty(matchCase.TypeAnnotation) ? matchCase.TypeAnnotation : "any",
                    Location = new SourceLocation
                    {
                        Uri = document.Uri,
                        Line = Math.Max(0, matchExpr.Position.Line - 1),
                        Column = Math.Max(0, matchExpr.Position.Column),
                        EndLine = Math.Max(0, matchExpr.Position.Line - 1),
                        EndColumn = Math.Max(0, matchExpr.Position.Column + matchCase.BindingVariable.Length)
                    }
                };
                caseScope.Declare(binding, recordDuplicateCheck: false);
                _readSymbols.Add(binding);
            }

            if (matchCase.TuplePattern != null)
            {
                DeclareTuplePatternBindings(matchCase.TuplePattern, caseScope, matchExpr.Position);
            }

            DeclareStructuralPatternBindings(matchCase.ObjectPattern, caseScope);
            DeclareStructuralPatternBindings(matchCase.ListPattern, caseScope);
            DeclareStructuralPatternBindings(matchCase.OrPattern, caseScope);

            if (matchCase.GuardCondition != null)
            {
                AnalyzeExpression(matchCase.GuardCondition, caseScope, activeGenerics);
            }

            AnalyzeExpression(matchCase.ResultExpression, caseScope, activeGenerics);
        }
    }

    /// <summary>
    /// 把对象/列表结构模式的绑定变量递归声明到 case 作用域：
    /// 守卫与分支结果都按遮蔽后的绑定名解析，不做声明会被误报未定义。
    /// </summary>
    private void DeclareStructuralPatternBindings(StructuralPattern? pattern, SymbolScope scope)
    {
        switch (pattern)
        {
            case StructuralBindingPattern binding
                when !string.IsNullOrEmpty(binding.Name) && binding.Name != "_":
                DeclarePatternBinding(binding.Name, binding.Position, scope);
                break;

            case StructuralObjectPattern objectPattern:
                foreach (var field in objectPattern.Fields)
                {
                    DeclareStructuralPatternBindings(field.Target, scope);
                }
                break;

            case StructuralListPattern listPattern:
                foreach (var element in listPattern.Elements)
                {
                    DeclareStructuralPatternBindings(element, scope);
                }

                if (listPattern.Rest is { IsDiscard: false } rest &&
                    !string.IsNullOrEmpty(rest.Name))
                {
                    DeclarePatternBinding(rest.Name, rest.Position, scope);
                }
                break;

            case StructuralTuplePattern tuplePattern:
                foreach (var element in tuplePattern.Elements)
                    DeclareStructuralPatternBindings(element, scope);
                break;

            case StructuralUnionPattern unionPattern:
                foreach (var payload in unionPattern.PayloadPatterns)
                    DeclareStructuralPatternBindings(payload, scope);
                break;

            case StructuralTypePattern typePattern
                when !string.IsNullOrEmpty(typePattern.BindingName) && typePattern.BindingName != "_":
                DeclarePatternBinding(typePattern.BindingName, typePattern.Position, scope);
                break;

            case StructuralOrPattern orPattern:
                foreach (var alternative in orPattern.Alternatives)
                    DeclareStructuralPatternBindings(alternative, scope);
                break;
        }
    }

    private void DeclarePatternBinding(string name, SourcePosition position, SymbolScope scope)
    {
        var binding = new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Variable,
            Type = "any",
            Location = new SourceLocation
            {
                Uri = document.Uri,
                Line = Math.Max(0, position.Line - 1),
                Column = Math.Max(0, position.Column),
                EndLine = Math.Max(0, position.Line - 1),
                EndColumn = Math.Max(0, position.Column + name.Length)
            }
        };
        scope.Declare(binding, recordDuplicateCheck: false);
        _readSymbols.Add(binding);
    }

    private void DeclareTuplePatternBindings(TuplePattern pattern, SymbolScope scope, SourcePosition fallbackPos)
    {
        foreach (var element in pattern.Elements)
        {
            if (!element.IsWildcard && !string.IsNullOrEmpty(element.Variable) && element.Variable != "_")
            {
                var binding = new SymbolInfo
                {
                    Name = element.Variable,
                    Kind = SymbolKind.Variable,
                    Type = "any",
                    Location = new SourceLocation
                    {
                        Uri = document.Uri,
                        Line = Math.Max(0, fallbackPos.Line - 1),
                        Column = Math.Max(0, fallbackPos.Column),
                        EndLine = Math.Max(0, fallbackPos.Line - 1),
                        EndColumn = Math.Max(0, fallbackPos.Column + element.Variable.Length)
                    }
                };
                scope.Declare(binding, recordDuplicateCheck: false);
                _readSymbols.Add(binding);
            }
        }
    }

} 
