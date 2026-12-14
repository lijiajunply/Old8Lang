using System.Reflection;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.App.Services;

/// <summary>
/// 转发到 Old8Lang.ProjectSystem 中的共享内置模板注册表
/// </summary>
public static class BuiltInTemplateRegistry
{
    public const string BuiltInPackageId = Old8Lang.ProjectManagement.Templates.BuiltInTemplateRegistry.BuiltInPackageId;

    public static IReadOnlyList<TemplateEntry> LoadBuiltInTemplates(Assembly? assembly = null) =>
        Old8Lang.ProjectManagement.Templates.BuiltInTemplateRegistry.LoadBuiltInTemplates(assembly);
}
