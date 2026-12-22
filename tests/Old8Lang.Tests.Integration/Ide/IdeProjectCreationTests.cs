using System.Diagnostics;
using System.Text.Json;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.ViewModels;
using Old8Lang.ProjectManagement;
using Old8Lang.ProjectManagement.Templates;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// 桌面 IDE 新建项目服务、命令注册、NewProjectViewModel 交互与 CLI new list --json 集成测试
/// </summary>
public class IdeProjectCreationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _templatesHome;

    public IdeProjectCreationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_ide_newproj_{Guid.NewGuid():N}");
        _templatesHome = Path.Combine(_tempDir, ".templates-home");
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(_templatesHome);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理错误
        }
    }

    [Fact]
    public void IdeCommandRegistry_RegistersFileNewProjectCommand()
    {
        var registry = IdeCommandRegistry.CreateDefault();
        var cmd = registry.Commands.FirstOrDefault(c => c.Id == IdeCommandRegistry.FileNewProject);

        Assert.NotNull(cmd);
        Assert.Equal("新建项目...", cmd.Title);
        Assert.Equal("文件", cmd.Category);
        Assert.Equal("Cmd+Shift+N", cmd.MacShortcut);
        Assert.Equal("Ctrl+Shift+N", cmd.DefaultShortcut);
        Assert.True(cmd.EvaluateAvailability(new IdeCommandContext()).CanExecute);
    }

    [Fact]
    public void ProjectCreationService_LoadsBuiltInTemplatesAndCreatesProjects()
    {
        var store = new TemplateStore(_templatesHome);
        var service = new ProjectCreationService(store);
        var catalog = service.LoadCatalog();

        var shortNames = catalog.Entries.Select(e => e.Descriptor.ShortName).ToList();
        Assert.Contains("console", shortNames);
        Assert.Contains("library", shortNames);
        Assert.Contains("webapi", shortNames);
        Assert.Contains("gui", shortNames);

        var parentDir = Path.Combine(_tempDir, "projects");
        Directory.CreateDirectory(parentDir);

        var webApiEntry = catalog.FindByShortName("webapi")!;
        var result = service.CreateProject(
            webApiEntry,
            "IdeWebApp",
            parentDir,
            new Dictionary<string, string?> { ["tests"] = null, ["port"] = "9123" });

        Assert.Equal("IdeWebApp", result.ProjectName);
        Assert.Equal(Path.Combine(parentDir, "IdeWebApp"), result.ProjectDirectory);
        Assert.True(File.Exists(result.MainEntryPath));
        Assert.Contains("OLD8_WEB_PORT=9123", File.ReadAllText(Path.Combine(result.ProjectDirectory, ".old8env")));
        Assert.True(File.Exists(Path.Combine(result.ProjectDirectory, "tests", "test_main.old8")));

        var guiEntry = catalog.FindByShortName("gui")!;
        Assert.Contains("桌面环境", guiEntry.Descriptor.RuntimeRequirement);
        var guiTests = Assert.Single(guiEntry.Descriptor.Parameters.Values);
        Assert.Equal("tests", guiTests.Name);
        Assert.Equal(TemplateParameterType.Bool, guiTests.Type);

        var guiResult = service.CreateProject(
            guiEntry,
            "IdeGui",
            parentDir,
            new Dictionary<string, string?> { ["tests"] = null });
        Assert.Equal("IdeGui", guiResult.ProjectName);
        Assert.True(File.Exists(guiResult.MainEntryPath));
        Assert.Contains("import \"Gui\"", File.ReadAllText(guiResult.MainEntryPath));
        Assert.Equal("run tests/test_main.old8",
            ProjectConfig.LoadFromDirectory(guiResult.ProjectDirectory)!.Scripts["test"]);
        Assert.True(File.Exists(Path.Combine(guiResult.ProjectDirectory, "tests", "test_main.old8")));
        Assert.False(Directory.Exists(Path.Combine(guiResult.ProjectDirectory, "CSharp")));
    }

    [Fact]
    public void NewProjectViewModel_ValidatesInputsDynamicallyAndRaisesProjectCreated()
    {
        var store = new TemplateStore(_templatesHome);
        var service = new ProjectCreationService(store);
        var vm = new NewProjectViewModel(service);

        var parentDir = Path.Combine(_tempDir, "vm-out");
        Directory.CreateDirectory(parentDir);

        vm.Open(parentDir);
        Assert.True(vm.IsOpen);
        Assert.True(vm.Templates.Count >= 3);

        // 切换到 gui 模板，仅出现布尔 tests 参数
        vm.SelectedTemplate = vm.Templates.First(t => t.Descriptor.ShortName == "gui");
        Assert.True(vm.HasParameters);
        var guiTestsParam = Assert.Single(vm.Parameters);
        Assert.Equal("tests", guiTestsParam.Name);
        Assert.True(guiTestsParam.IsBool);

        // 切换到 webapi 模板，验证动态参数出现
        vm.SelectedTemplate = vm.Templates.First(t => t.Descriptor.ShortName == "webapi");
        Assert.True(vm.HasParameters);
        var portParam = vm.Parameters.First(p => p.Name == "port");
        var testsParam = vm.Parameters.First(p => p.Name == "tests");

        // 非法项目名应拦截
        vm.ProjectName = "CON";
        Assert.False(vm.CanCreate);
        Assert.NotNull(vm.ValidationError);

        // 合法名称但非法端口应拦截
        vm.ProjectName = "ValidApi";
        portParam.TextValue = "70000";
        Assert.False(vm.CanCreate);
        Assert.NotNull(vm.ValidationError);

        // 修正参数后可创建
        portParam.TextValue = "8888";
        testsParam.BoolValue = true;
        Assert.True(vm.CanCreate);
        Assert.Null(vm.ValidationError);

        ProjectCreationResult? created = null;
        bool openFlag = false;
        vm.ProjectCreated += (res, open) =>
        {
            created = res;
            openFlag = open;
        };

        vm.CreateProject();

        Assert.False(vm.IsOpen);
        Assert.NotNull(created);
        Assert.True(openFlag);
        Assert.Equal("ValidApi", created!.ProjectName);
        Assert.Equal("ValidApi", ProjectConfig.LoadFromDirectory(created.ProjectDirectory)!.ProjectName);

        // 再次用相同名称打开时，非空目标目录应被校验拦截
        vm.Open(parentDir);
        vm.ProjectName = "ValidApi";
        Assert.False(vm.CanCreate);
        Assert.Contains("不为空", vm.ValidationError);
    }

    [Fact]
    public void CliNewListJson_ReturnsMachineReadableTemplatesAndParameters()
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _tempDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.Environment[TemplateStore.StoreHomeEnvVar] = _templatesHome;
        psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        psi.ArgumentList.Add("new");
        psi.ArgumentList.Add("list");
        psi.ArgumentList.Add("--json");

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(30_000));
        Assert.True(process.ExitCode == 0, stdout + stderr);

        using var doc = JsonDocument.Parse(stdout);
        var templates = doc.RootElement.GetProperty("templates");
        Assert.True(templates.GetArrayLength() >= 3);

        var webapi = templates.EnumerateArray().First(t => t.GetProperty("shortName").GetString() == "webapi");
        var paramNames = webapi.GetProperty("parameters").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString())
            .ToList();
        Assert.Contains("tests", paramNames);
        Assert.Contains("port", paramNames);
    }
}
