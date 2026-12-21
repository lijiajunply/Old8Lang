using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

public class SettingsSearchIndexTests
{
    [Fact]
    public void Search_EmptyReturnsAll_AndChineseEnglishKeywordsMatchAccurately()
    {
        var all = SettingsSearchIndex.Search("");
        Assert.Equal(SettingsSearchIndex.Entries.Count, all.Count);
        Assert.Equal(6, SettingsSearchIndex.SearchGrouped("").Count);

        var fontSizeHits = SettingsSearchIndex.Search("字号");
        Assert.Contains(fontSizeHits, e => e.Id == "editor.fontSize");

        var lspHits = SettingsSearchIndex.Search("LSP");
        Assert.Contains(lspHits, e => e.Id == "services.lspTrace");
        Assert.Contains(lspHits, e => e.Id == "services.actions");

        var toolHits = SettingsSearchIndex.Search("工具 路径");
        Assert.Contains(toolHits, e => e.Id == "services.toolPaths");

        var repoHits = SettingsSearchIndex.Search("仓库");
        Assert.Contains(repoHits, e => e.Id == "services.repositoryRoot");

        var motionHits = SettingsSearchIndex.Search("动画");
        Assert.Contains(motionHits, e => e.Id == "appearance.motion");

        var multiWordHits = SettingsSearchIndex.Search("format save");
        Assert.Single(multiWordHits);
        Assert.Equal("editor.formatOnSave", multiWordHits[0].Id);

        var none = SettingsSearchIndex.Search("不存在的设置关键词xyz");
        Assert.Empty(none);
        Assert.Empty(SettingsSearchIndex.SearchGrouped("不存在的设置关键词xyz"));
    }

    [Fact]
    public void SettingsViewModel_SearchAutoSwitchesCategory_AndResetRestoresDefaults()
    {
        IdeSettings latest = IdeSettings.CreateDefault();
        var vm = new SettingsViewModel(
            IdeCommandRegistry.CreateDefault(),
            "/tmp/settings.json",
            s => latest = s,
            () => { },
            () => Task.CompletedTask,
            () => Task.CompletedTask);
        vm.LoadFrom(latest);

        vm.Open(SettingsSearchIndex.CategoryAppearance);
        Assert.Equal(SettingsSearchIndex.CategoryAppearance, vm.SelectedCategoryId);

        vm.SearchQuery = "字号";
        Assert.Equal(SettingsSearchIndex.CategoryEditor, vm.SelectedCategoryId);
        Assert.True(vm.ShowEditorFontSize);
        Assert.False(vm.ShowEmptySearchState);

        vm.SearchQuery = "完全匹配不到的词99999";
        Assert.True(vm.ShowEmptySearchState);

        vm.SearchQuery = "";
        Assert.False(vm.ShowEmptySearchState);

        vm.SelectCategory(SettingsSearchIndex.CategoryEditor);
        vm.EditorFontSize = 20;
        vm.WordWrap = true;
        Assert.Equal(20, latest.Editor.FontSize);
        Assert.True(latest.Editor.WordWrap);

        vm.ResetCurrentCategory();
        Assert.Equal(EditorSettings.DefaultFontSize, latest.Editor.FontSize);
        Assert.False(latest.Editor.WordWrap);
    }

    [Fact]
    public void SettingsViewModel_ExposesAndPersistsToolPathsAndRepositoryRoot()
    {
        IdeSettings latest = IdeSettings.CreateDefault();
        var vm = new SettingsViewModel(
            IdeCommandRegistry.CreateDefault(),
            "/tmp/settings.json",
            s => latest = s,
            () => { },
            () => Task.CompletedTask,
            () => Task.CompletedTask);
        vm.LoadFrom(latest);

        vm.Open(SettingsSearchIndex.CategoryServices);
        Assert.Equal(SettingsSearchIndex.CategoryServices, vm.SelectedCategoryId);
        Assert.True(vm.ShowServicesToolPaths);
        Assert.True(vm.ShowServicesRepositoryRoot);
        Assert.True(vm.ShowServicesToolPathsCard);
        Assert.Equal("", vm.ToolCliPath);

        vm.ToolCliPath = "  /opt/old8lang/Old8Lang.App.dll  ";
        vm.ToolLspPath = "/opt/old8lang/Old8Lang.LanguageServer.dll";
        vm.ToolWorkerPath = "/opt/old8lang/Old8Lang.Tooling.Worker.dll";
        vm.ToolRepositoryRoot = "/work/old8lang";

        Assert.Equal("/opt/old8lang/Old8Lang.App.dll", latest.Services.CliPath);
        Assert.Equal("/opt/old8lang/Old8Lang.LanguageServer.dll", latest.Services.LspPath);
        Assert.Equal("/opt/old8lang/Old8Lang.Tooling.Worker.dll", latest.Services.WorkerPath);
        Assert.Equal("/work/old8lang", latest.Services.RepositoryRoot);

        var reloaded = new IdeSettings
        {
            Services = new ServicesSettings
            {
                CliPath = "/custom/cli.dll",
                LspPath = "/custom/lsp.dll",
                WorkerPath = "/custom/worker.dll",
                RepositoryRoot = "/custom/repo"
            }
        };
        vm.LoadFrom(reloaded);
        Assert.Equal("/custom/cli.dll", vm.ToolCliPath);
        Assert.Equal("/custom/lsp.dll", vm.ToolLspPath);
        Assert.Equal("/custom/worker.dll", vm.ToolWorkerPath);
        Assert.Equal("/custom/repo", vm.ToolRepositoryRoot);

        vm.SearchQuery = "工具 路径";
        Assert.True(vm.ShowServicesToolPaths);
        Assert.False(vm.ShowServicesRepositoryRoot);
        Assert.True(vm.ShowServicesToolPathsCard);

        vm.SearchQuery = "仓库";
        Assert.False(vm.ShowServicesToolPaths);
        Assert.True(vm.ShowServicesRepositoryRoot);
        Assert.True(vm.ShowServicesToolPathsCard);

        vm.SearchQuery = "";
        vm.ResetCurrentCategory();
        Assert.Equal("", vm.ToolCliPath);
        Assert.Equal("", vm.ToolLspPath);
        Assert.Equal("", vm.ToolWorkerPath);
        Assert.Equal("", vm.ToolRepositoryRoot);
        Assert.Equal("", latest.Services.CliPath);
        Assert.Equal("", latest.Services.RepositoryRoot);
    }
}
