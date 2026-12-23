using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Semantic;

namespace Old8Lang.Tests.LanguageServer.Services;

public class ContractLanguageSupportTests
{
    private const string CheckedFloorAt = """
        #!typecheck checked
        func floorAt(x:int, lower:int):int
            requires { lower >= 0 }
        {
            return x
        }
        PrintLine(floorAt(4, -1).ToStr())
        """;

    [Fact]
    public void CheckedHeader_ReportsContractPreconditionAsWarningWithClauseRelatedRange()
    {
        var manager = new DocumentManager();
        var document = manager.UpdateDocument("file:///contracts_checked.old8", CheckedFloorAt);

        var diagnostic = Assert.Single(document.Diagnostics, item => item.Code == StaticDiagnosticCodes.ContractPreconditionViolation);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(7, diagnostic.Line);
        Assert.Equal(10, diagnostic.Column);
        Assert.Contains("floorAt", diagnostic.Message);
        Assert.Contains("requires", diagnostic.Message);
        var related = Assert.Single(document.SemanticResult!.Diagnostics,
            item => item.Code == StaticDiagnosticCodes.ContractPreconditionViolation).RelatedLocations;
        Assert.NotNull(related);
        Assert.Contains(related, location => location.Line == 3);
    }

    [Fact]
    public void StrictHeader_ReportsContractPreconditionAsError()
    {
        var strictSource = CheckedFloorAt.Replace("#!typecheck checked", "#!typecheck strict");
        var manager = new DocumentManager();
        var document = manager.UpdateDocument("file:///contracts_strict.old8", strictSource);

        var diagnostic = Assert.Single(document.Diagnostics, item => item.Code == StaticDiagnosticCodes.ContractPreconditionViolation);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(7, diagnostic.Line);
        Assert.Equal(10, diagnostic.Column);
    }

    [Fact]
    public void InvalidContractBinding_IsErrorInDynamicLevelToo()
    {
        const string code = """
            func bad(x:int):int
                requires { x + 1 }
            {
                return x
            }
            """;
        var manager = new DocumentManager();
        var document = manager.UpdateDocument("file:///contracts_invalid.old8", code);

        var diagnostic = Assert.Single(document.Diagnostics,
            item => item.Code == StaticDiagnosticCodes.ContractDeclarationInvalid);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("必须是 bool", diagnostic.Message);
    }
}
