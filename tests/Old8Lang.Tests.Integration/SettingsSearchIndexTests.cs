using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration;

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
}
