using System.Text.Json;
using Old8Lang.Ide.Core.Documents;
using static Old8Lang.Ide.ViewModels.ProjectJsonEditHelpers;

namespace Old8Lang.Ide.ViewModels;

/// <summary>项目配置表单的文本加载与模型重建辅助：解析校验、字段读取、脚本/依赖/环境集合重建。</summary>
internal static class ProjectFormReloader
{
    public static void Reload(ProjectFormViewModel form)
    {
        var index = JsonSourceIndex.Parse(form.DocumentText);
        if (!index.IsValid)
        {
            form.IsWritable = false;
            var line = index.ErrorOffset >= 0 ? JsonSourceIndex.LineFromOffset(form.DocumentText, index.ErrorOffset) + 1 : 0;
            form.ValidationMessage = line > 0
                ? $"JSON 无效（第 {line} 行）：{index.ErrorMessage}；表单已暂停写入"
                : $"JSON 无效：{index.ErrorMessage}；表单已暂停写入";
            return;
        }

        if (index.DuplicateKeys.Count > 0)
        {
            form.IsWritable = false;
            var duplicate = index.DuplicateKeys[0];
            var line = JsonSourceIndex.LineFromOffset(form.DocumentText, duplicate.SecondKeyStart) + 1;
            form.ValidationMessage = $"重复的键 “{duplicate.Key}”（第 {line} 行）；表单已暂停写入，请先在源码中合并";
            return;
        }

        form.IsWritable = true;
        form.ValidationMessage = "";

        var previousEnvironment = form.SelectedEnvironment;
        form.Suppress = true;
        try
        {
            form.ProjectName = ReadString(index, "projectName");
            form.Version = ReadString(index, "version");
            form.Description = ReadString(index, "description");
            form.Author = ReadString(index, "author");
            form.License = ReadString(index, "license");
            form.ProjectUrl = ReadString(index, "projectUrl");
            form.Main = ReadString(index, "main");
            form.Framework = ReadString(index, "framework");
            form.Registry = ReadString(index, "registry");
            form.Runtime = ReadString(index, "old8lang", "runtime") is { Length: > 0 } rt ? rt : "interpreter";

            RebuildScripts(form, index);
            RebuildDependencies(form, index);
            RebuildEnvironments(form, index, previousEnvironment);
            UpdateMainEntryWarning(form);
        }
        finally
        {
            form.Suppress = false;
        }
    }

    private static void RebuildScripts(ProjectFormViewModel form, JsonSourceIndex index)
    {
        _ = index;
        form.Scripts.Clear();
        var entries = ProjectScriptIndex.Parse(form.DocumentText);
        foreach (var entry in entries)
        {
            form.Scripts.Add(new ProjectScriptFormRow(form, entry));
        }
    }

    private static void RebuildDependencies(ProjectFormViewModel form, JsonSourceIndex index)
    {
        form.Dependencies.Clear();
        var references = index.FindBySegments("references");
        if (references is not { Kind: JsonValueKind.Array }) return;

        for (var i = 0; i < references.Children.Count; i++)
        {
            var item = references.Children[i];
            if (item.Kind != JsonValueKind.Object) continue;
            var packageId = item.Children.FirstOrDefault(c => c.Key == "packageId")?.StringValue ?? "";
            var version = item.Children.FirstOrDefault(c => c.Key == "version")?.StringValue ?? "";
            var isDev = item.Children.FirstOrDefault(c => c.Key == "isDevDependency")?.Kind == JsonValueKind.True;
            form.Dependencies.Add(new DependencyFormRow(form, i, packageId, version, isDev));
        }
    }

    private static void RebuildEnvironments(ProjectFormViewModel form, JsonSourceIndex index, string? previous)
    {
        form.Environments.Clear();
        var environments = index.FindBySegments("old8lang", "environments");
        if (environments is { Kind: JsonValueKind.Object })
        {
            foreach (var env in environments.Children.Where(c => c.Kind == JsonValueKind.Object))
            {
                if (env.Key is not null) form.Environments.Add(env.Key);
            }
        }

        var target = previous is not null && form.Environments.Contains(previous)
            ? previous
            : form.Environments.FirstOrDefault();
        form.SelectedEnvironment = target;
        if (target is not null)
        {
            LoadEnvironmentSection(form, target);
        }
        else
        {
            form.EnvironmentVariables.Clear();
            form.EnvRuntime = "";
            form.EnvLogLevel = "";
            form.EnvDebug = false;
        }
    }

    internal static void LoadEnvironmentSection(ProjectFormViewModel form, string environment)
    {
        var index = JsonSourceIndex.Parse(form.DocumentText);
        var prefix = new[] { "old8lang", "environments", environment };
        form.Suppress = true;
        try
        {
            form.EnvRuntime = ReadString(index, [.. prefix, "runtime"]);
            form.EnvLogLevel = ReadString(index, [.. prefix, "logLevel"]);
            form.EnvDebug = index.FindBySegments([.. prefix, "debug"])?.Kind == JsonValueKind.True;

            form.EnvironmentVariables.Clear();
            var envValues = index.FindBySegments([.. prefix, "env"]);
            if (envValues is { Kind: JsonValueKind.Object })
            {
                foreach (var item in envValues.Children)
                {
                    if (item.Key is null || item.Kind != JsonValueKind.String) continue;
                    form.EnvironmentVariables.Add(new ProjectEnvVariableRow(form, environment, item.Key, item.StringValue ?? ""));
                }
            }
        }
        finally
        {
            form.Suppress = false;
        }
    }

    private static void UpdateMainEntryWarning(ProjectFormViewModel form)
    {
        if (form.Main.Length == 0)
        {
            form.MainEntryWarning = "未配置 main 入口：“运行项目入口”目标不可用。";
            return;
        }

        var fullPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(form.DocumentFilePath) ?? "", form.Main));
        form.MainEntryWarning = File.Exists(fullPath)
            ? ""
            : $"main 入口不存在：{form.Main}；“运行项目入口”目标不可用。";
    }
}
