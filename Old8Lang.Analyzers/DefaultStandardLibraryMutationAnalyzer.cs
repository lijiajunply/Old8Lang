using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Old8Lang.Analyzers;

/// <summary>
/// O8A002：禁止非组合根修改进程默认标准库目录。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DefaultStandardLibraryMutationAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "O8A002";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "禁止非组合根修改进程默认标准库目录",
        "仅组合根可修改进程默认标准库目录；请改由 Old8Lang.Hosting / Old8Lang.Modules.Official 装配，或通过显式 StandardLibraryCatalog / IStandardLibraryRegistry 注入目录",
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
            var assemblyName = startContext.Compilation.AssemblyName;
            if (assemblyName is "Old8Lang.Hosting" or "Old8Lang.Modules.Official" or "Old8Lang.Runtime")
            {
                return;
            }

            startContext.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        });
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol symbol)
        {
            return;
        }

        var containingType = symbol.ContainingType?.ToDisplayString();
        var isRegisterAll = symbol.Name == "RegisterAll"
            && symbol.Parameters.Length == 0
            && containingType == "Old8Lang.Modules.Official.OfficialModules";
        var isDefaultCatalogMutation = containingType == "Old8Lang.ModuleSystem.StandardLibrary.StandardLibraryRegistry"
            && (symbol.Name == "Register" || symbol.Name == "SetDefaultCatalog");

        if (isRegisterAll || isDefaultCatalogMutation)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.GetLocation()));
        }
    }
}
