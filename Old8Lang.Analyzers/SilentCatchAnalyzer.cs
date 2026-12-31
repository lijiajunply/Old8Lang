using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Old8Lang.Analyzers;

/// <summary>
/// O8A003：禁止静默空 catch 块。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SilentCatchAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "O8A003";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "禁止静默空 catch 块",
        "空 catch 块会静默吞掉异常；请收窄捕获类型或添加 when 过滤，并在花括号之间写明单行/多行注释说明忽略理由",
        "Old8Lang.Governance",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterSyntaxNodeAction(AnalyzeCatch, SyntaxKind.CatchClause);
    }

    private static void AnalyzeCatch(SyntaxNodeAnalysisContext context)
    {
        var catchClause = (CatchClauseSyntax)context.Node;
        var block = catchClause.Block;
        if (block.Statements.Count > 0)
        {
            return;
        }

        var hasFilter = catchClause.Filter is not null && !IsConstantTrueFilter(catchClause.Filter, context.SemanticModel);
        var isBare = catchClause.Declaration is null && catchClause.Filter is null;
        var catchesGeneralException = catchClause.Declaration is null || IsSystemException(catchClause.Declaration.Type, context.SemanticModel);

        if (isBare || (!hasFilter && catchesGeneralException))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, catchClause.GetLocation()));
            return;
        }

        if (!HasCommentBetweenBraces(block))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, catchClause.GetLocation()));
        }
    }

    private static bool IsConstantTrueFilter(CatchFilterClauseSyntax filter, SemanticModel model)
    {
        var constant = model.GetConstantValue(filter.FilterExpression);
        return constant.HasValue && constant.Value is bool value && value;
    }

    private static bool IsSystemException(TypeSyntax typeSyntax, SemanticModel model)
    {
        var type = model.GetTypeInfo(typeSyntax).Type;
        return type is not null && type.ToDisplayString() == "System.Exception";
    }

    private static bool HasCommentBetweenBraces(BlockSyntax block)
    {
        foreach (var trivia in block.OpenBraceToken.TrailingTrivia)
        {
            if (IsComment(trivia))
            {
                return true;
            }
        }

        foreach (var trivia in block.CloseBraceToken.LeadingTrivia)
        {
            if (IsComment(trivia))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia);
}
