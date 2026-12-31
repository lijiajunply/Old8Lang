using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Modules.Abstractions;
using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

/// <summary>
/// 验证标准库模块的仅解释模式静态限制规则仍按元数据生效；
/// 官方 Gui 模块已支持三模式，不再声明 StaticInterpreterOnly。
/// </summary>
public class StaticModeCompatibilityTests
{
    private const string RestrictedModuleName = "RestrictedTestModule";
    private const string GuiModuleName = "Gui";

    [Fact]
    public void StaticInterpreterOnlyModule_IsRestrictedOnlyInIlAndVm()
    {
        var catalog = new StandardLibraryCatalog();
        catalog.Register(new StandardLibraryModuleDescriptor(
            RestrictedModuleName,
            "TestAssembly",
            [],
            StaticInterpreterOnly: true));
        catalog.Register(new StandardLibraryModuleDescriptor(
            GuiModuleName,
            "TestAssembly",
            []));

        var position = new SourcePosition(2, 8);
        foreach (var mode in new[] { SemanticTargetMode.Il, SemanticTargetMode.Vm })
        {
            var restriction = StaticModeCompatibility.GetImportRestriction(
                RestrictedModuleName,
                position,
                RestrictedModuleName.Length,
                mode,
                catalog);
            Assert.NotNull(restriction);
            Assert.Equal(StaticDiagnosticCodes.ModeIncompatible, restriction.DiagnosticCode);
            Assert.Equal(StaticDiagnosticSource.ModeSourceName, restriction.Source);
            Assert.Equal(2, restriction.Line);
            Assert.Equal(8, restriction.Column);
            Assert.Equal(8 + RestrictedModuleName.Length, restriction.EndColumn);
            Assert.Contains(mode == SemanticTargetMode.Il ? "IL" : "VM", restriction.Reason);
            Assert.Contains(RestrictedModuleName, restriction.Reason);
        }

        Assert.Null(StaticModeCompatibility.GetImportRestriction(
            RestrictedModuleName,
            position,
            RestrictedModuleName.Length,
            SemanticTargetMode.Interpreter,
            catalog));

        foreach (var mode in new[] { SemanticTargetMode.Interpreter, SemanticTargetMode.Il, SemanticTargetMode.Vm })
        {
            Assert.Null(StaticModeCompatibility.GetImportRestriction(
                GuiModuleName,
                position,
                GuiModuleName.Length,
                mode,
                catalog));
        }
    }

    [Fact]
    public void WithoutExplicitCatalog_FallsBackToDefaultCatalog()
    {
        var defaultCatalog = StandardLibraryRegistry.DefaultCatalog;
        Assert.NotNull(defaultCatalog);

        var restriction = StaticModeCompatibility.GetImportRestriction(
            RestrictedModuleName,
            new SourcePosition(1, 1),
            RestrictedModuleName.Length,
            SemanticTargetMode.Il);

        Assert.Null(restriction);
    }
}
