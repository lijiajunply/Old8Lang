using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Old8Lang.Analyzers;

/// <summary>
/// O8A001：解析器禁止用字符串常量直接比较 LangToken.Value 分派关键字。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ParserStringDispatchAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "O8A001";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "解析器禁止手工字符串分派关键字",
        "解析器禁止用字符串常量比较 LangToken.Value；请在词法 LangTokenType 关键字定义中登记并为关键字分派专用 Token，不要按字符串匹配（仅 '_' 弃元与 throw CreateSyntaxError 诊断拒绝路径例外）",
        "Old8Lang.Governance",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(startContext =>
        {
            if (startContext.Compilation.AssemblyName != "Old8Lang.Syntax")
            {
                return;
            }

            startContext.RegisterSyntaxNodeAction(AnalyzeBinary, SyntaxKind.EqualsExpression, SyntaxKind.NotEqualsExpression);
            startContext.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
            startContext.RegisterSyntaxNodeAction(AnalyzeIsPattern, SyntaxKind.IsPatternExpression);
            startContext.RegisterSyntaxNodeAction(AnalyzeSwitchStatement, SyntaxKind.SwitchStatement);
            startContext.RegisterSyntaxNodeAction(AnalyzeSwitchExpression, SyntaxKind.SwitchExpression);
        });
    }

    private static void AnalyzeBinary(SyntaxNodeAnalysisContext context)
    {
        var binary = (BinaryExpressionSyntax)context.Node;
        if (!IsParserSource(binary.SyntaxTree))
        {
            return;
        }

        var model = context.SemanticModel;
        if (IsLangTokenValue(binary.Left, model) && TryGetStringConstant(binary.Right, model, out var rightConstant))
        {
            ReportIfNeeded(context, binary.GetLocation(), binary, rightConstant);
        }

        if (IsLangTokenValue(binary.Right, model) && TryGetStringConstant(binary.Left, model, out var leftConstant))
        {
            ReportIfNeeded(context, binary.GetLocation(), binary, leftConstant);
        }
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (!IsParserSource(invocation.SyntaxTree))
        {
            return;
        }

        var model = context.SemanticModel;
        if (model.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol symbol)
        {
            return;
        }

        if (symbol.Name == "Equals" && symbol.ContainingType?.SpecialType == SpecialType.System_String)
        {
            AnalyzeStringEquals(context, invocation, symbol, model);
            return;
        }

        if (symbol.Name == "Contains")
        {
            AnalyzeContains(context, invocation, symbol, model);
        }
    }

    private static void AnalyzeStringEquals(
        SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation,
        IMethodSymbol symbol,
        SemanticModel model)
    {
        var arguments = invocation.ArgumentList.Arguments;
        ExpressionSyntax? left = null;
        ExpressionSyntax? right = null;
        if (symbol.IsStatic)
        {
            if (arguments.Count >= 2)
            {
                left = arguments[0].Expression;
                right = arguments[1].Expression;
            }
        }
        else if (invocation.Expression is MemberAccessExpressionSyntax member && arguments.Count >= 1)
        {
            left = member.Expression;
            right = arguments[0].Expression;
        }

        if (left is null || right is null)
        {
            return;
        }

        if (IsLangTokenValue(left, model) && TryGetStringConstant(right, model, out var rightConstant))
        {
            ReportIfNeeded(context, invocation.GetLocation(), invocation, rightConstant);
        }
        else if (IsLangTokenValue(right, model) && TryGetStringConstant(left, model, out var leftConstant))
        {
            ReportIfNeeded(context, invocation.GetLocation(), invocation, leftConstant);
        }
    }

    private static void AnalyzeContains(
        SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation,
        IMethodSymbol symbol,
        SemanticModel model)
    {
        var arguments = invocation.ArgumentList.Arguments;
        ExpressionSyntax? collection = null;
        ExpressionSyntax? valueArgument = null;
        var containingType = symbol.ContainingType?.ToDisplayString();
        if (symbol.ReducedFrom is null
            && symbol.IsStatic
            && containingType is "System.Linq.Enumerable" or "System.MemoryExtensions"
            && arguments.Count >= 2)
        {
            collection = arguments[0].Expression;
            valueArgument = arguments[1].Expression;
        }
        else if (arguments.Count >= 1 && invocation.Expression is MemberAccessExpressionSyntax member)
        {
            collection = member.Expression;
            valueArgument = arguments[0].Expression;
        }

        if (collection is null || valueArgument is null || !IsLangTokenValue(valueArgument, model))
        {
            return;
        }

        if (!IsExempt(invocation) && HasNonDiscardStringConstant(collection, model))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation()));
        }
    }

    private static bool HasNonDiscardStringConstant(ExpressionSyntax expression, SemanticModel model)
    {
        expression = Unwrap(expression);
        if (expression is CastExpressionSyntax cast)
        {
            expression = Unwrap(cast.Expression);
        }

        IEnumerable<ExpressionSyntax>? elements = null;
        if (expression is ArrayCreationExpressionSyntax arrayCreation)
        {
            elements = arrayCreation.Initializer?.Expressions;
        }
        else if (expression is ImplicitArrayCreationExpressionSyntax implicitArray)
        {
            elements = implicitArray.Initializer.Expressions;
        }
        else if (expression is ObjectCreationExpressionSyntax objectCreation)
        {
            elements = objectCreation.Initializer?.Expressions;
        }
        else if (expression is CollectionExpressionSyntax collectionExpression)
        {
            var constantElements = new List<ExpressionSyntax>();
            foreach (var element in collectionExpression.Elements)
            {
                if (element is ExpressionElementSyntax expressionElement)
                {
                    constantElements.Add(expressionElement.Expression);
                }
            }

            elements = constantElements;
        }

        if (elements is null)
        {
            return false;
        }

        foreach (var element in elements)
        {
            if (TryGetStringConstant(element, model, out var constant) && constant != "_")
            {
                return true;
            }
        }

        return false;
    }

    private static void AnalyzeIsPattern(SyntaxNodeAnalysisContext context)
    {
        var isPattern = (IsPatternExpressionSyntax)context.Node;
        if (!IsParserSource(isPattern.SyntaxTree) || !IsLangTokenValue(isPattern.Expression, context.SemanticModel))
        {
            return;
        }

        foreach (var constant in ExtractStringConstants(isPattern.Pattern, context.SemanticModel))
        {
            if (constant == "_" || IsExempt(isPattern))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(Rule, isPattern.GetLocation()));
            return;
        }
    }

    private static void AnalyzeSwitchStatement(SyntaxNodeAnalysisContext context)
    {
        var switchStatement = (SwitchStatementSyntax)context.Node;
        if (!IsParserSource(switchStatement.SyntaxTree) || !IsLangTokenValue(switchStatement.Expression, context.SemanticModel))
        {
            return;
        }

        foreach (var section in switchStatement.Sections)
        {
            foreach (var label in section.Labels)
            {
                if (label is CaseSwitchLabelSyntax caseLabel)
                {
                    if (TryGetStringConstant(caseLabel.Value, context.SemanticModel, out var constant))
                    {
                        ReportIfNeeded(context, caseLabel.Value.GetLocation(), caseLabel, constant);
                    }
                }
                else if (label is CasePatternSwitchLabelSyntax patternLabel)
                {
                    foreach (var constant in ExtractStringConstants(patternLabel.Pattern, context.SemanticModel))
                    {
                        if (constant == "_" || IsExempt(patternLabel))
                        {
                            continue;
                        }

                        context.ReportDiagnostic(Diagnostic.Create(Rule, patternLabel.GetLocation()));
                        break;
                    }
                }
            }
        }
    }

    private static void AnalyzeSwitchExpression(SyntaxNodeAnalysisContext context)
    {
        var switchExpression = (SwitchExpressionSyntax)context.Node;
        if (!IsParserSource(switchExpression.SyntaxTree) || !IsLangTokenValue(switchExpression.GoverningExpression, context.SemanticModel))
        {
            return;
        }

        foreach (var arm in switchExpression.Arms)
        {
            foreach (var constant in ExtractStringConstants(arm.Pattern, context.SemanticModel))
            {
                if (constant == "_" || IsExempt(arm.Pattern))
                {
                    continue;
                }

                context.ReportDiagnostic(Diagnostic.Create(Rule, arm.Pattern.GetLocation()));
                break;
            }
        }
    }

    private static IEnumerable<string> ExtractStringConstants(PatternSyntax pattern, SemanticModel model)
    {
        switch (pattern)
        {
            case ConstantPatternSyntax constantPattern:
                if (TryGetStringConstant(constantPattern.Expression, model, out var constant))
                {
                    yield return constant;
                }
                break;
            case BinaryPatternSyntax binaryPattern:
                foreach (var value in ExtractStringConstants(binaryPattern.Left, model))
                {
                    yield return value;
                }
                foreach (var value in ExtractStringConstants(binaryPattern.Right, model))
                {
                    yield return value;
                }
                break;
            case UnaryPatternSyntax unaryPattern:
                foreach (var value in ExtractStringConstants(unaryPattern.Pattern, model))
                {
                    yield return value;
                }
                break;
            case ParenthesizedPatternSyntax parenthesizedPattern:
                foreach (var value in ExtractStringConstants(parenthesizedPattern.Pattern, model))
                {
                    yield return value;
                }
                break;
        }
    }

    private static void ReportIfNeeded(
        SyntaxNodeAnalysisContext context,
        Location location,
        SyntaxNode locationNode,
        string constant)
    {
        if (constant == "_" || IsExempt(locationNode))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rule, location));
    }

    private static bool IsExempt(SyntaxNode node)
    {
        foreach (var ancestor in node.Ancestors())
        {
            if (ancestor is ThrowStatementSyntax throwStatement && IsCreateSyntaxErrorInvocation(throwStatement.Expression))
            {
                return true;
            }

            if (ancestor is ThrowExpressionSyntax throwExpression && IsCreateSyntaxErrorInvocation(throwExpression.Expression))
            {
                return true;
            }

            if (ancestor is IfStatementSyntax ifStatement
                && ifStatement.Condition.Span.Contains(node.Span)
                && IsThrowCreateSyntaxErrorOnly(ifStatement.Statement))
            {
                return true;
            }

            if (ancestor is SwitchSectionSyntax switchSection && IsThrowCreateSyntaxErrorOnly(switchSection))
            {
                return true;
            }

            if (ancestor is SwitchExpressionArmSyntax arm
                && arm.Expression is ThrowExpressionSyntax armThrow
                && IsCreateSyntaxErrorInvocation(armThrow.Expression))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsThrowCreateSyntaxErrorOnly(SwitchSectionSyntax section)
    {
        return section.Statements.Count == 1 && IsThrowCreateSyntaxErrorOnly(section.Statements[0]);
    }

    private static bool IsThrowCreateSyntaxErrorOnly(StatementSyntax statement)
    {
        if (statement is BlockSyntax block)
        {
            return block.Statements.Count == 1 && IsThrowCreateSyntaxErrorOnly(block.Statements[0]);
        }

        return statement is ThrowStatementSyntax throwStatement && IsCreateSyntaxErrorInvocation(throwStatement.Expression);
    }

    private static bool IsCreateSyntaxErrorInvocation(ExpressionSyntax? expression)
    {
        if (expression is not InvocationExpressionSyntax invocation)
        {
            return false;
        }

        return invocation.Expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.Text == "CreateSyntaxError",
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text == "CreateSyntaxError",
            _ => false
        };
    }

    private static bool IsParserSource(SyntaxTree tree)
    {
        var path = tree.FilePath.Replace('\\', '/');
        if (path.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
            || path.IndexOf("/Generated/", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return false;
        }

        return path.IndexOf("/LangParser/Parsers/", StringComparison.Ordinal) >= 0
            || path.StartsWith("LangParser/Parsers/", StringComparison.Ordinal);
    }

    private static bool IsLangTokenValue(ExpressionSyntax expression, SemanticModel model)
    {
        expression = Unwrap(expression);
        if (expression is ConditionalAccessExpressionSyntax conditional)
        {
            return conditional.WhenNotNull is MemberBindingExpressionSyntax binding
                && binding.Name.Identifier.Text == "Value"
                && IsLangTokenType(model.GetTypeInfo(conditional.Expression).Type);
        }

        if (expression is not MemberAccessExpressionSyntax member || member.Name.Identifier.Text != "Value")
        {
            return false;
        }

        return IsLangTokenType(model.GetTypeInfo(member.Expression).Type);
    }

    private static bool IsLangTokenType(ITypeSymbol? type) =>
        type is not null
        && type.Name == "LangToken"
        && type.ContainingNamespace?.ToDisplayString() == "Old8Lang.LangParser";

    private static bool TryGetStringConstant(ExpressionSyntax expression, SemanticModel model, out string value)
    {
        var constant = model.GetConstantValue(Unwrap(expression));
        if (constant.HasValue && constant.Value is string text)
        {
            value = text;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }
}
