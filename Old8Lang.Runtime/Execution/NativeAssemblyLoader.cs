using System.Reflection;
using System.Runtime.Loader;

namespace Old8Lang.Execution;

/// <summary>
/// 原生 DLL 加载：默认加载上下文内按规范路径复用已加载程序集，
/// 同名不同路径的不同版本明确报冲突，避免把宿主类型再加载成另一份 Assembly。
/// </summary>
public static class NativeAssemblyLoader
{
    public static Assembly Load(string path)
    {
        var canonicalPath = NormalizePath(path);
        var requestedName = AssemblyName.GetAssemblyName(canonicalPath);

        foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
        {
            if (assembly.IsDynamic)
                continue;

            var location = TryGetLocation(assembly);
            if (location is null)
                continue;

            if (string.Equals(location, canonicalPath, StringComparison.OrdinalIgnoreCase))
                return assembly;

            if (!string.Equals(assembly.GetName().Name, requestedName.Name, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!SameIdentity(assembly.GetName(), requestedName))
            {
                throw new FileLoadException(
                    $"已加载同名程序集 '{requestedName.Name}'（路径 '{location}'，版本 {assembly.GetName().Version}）" +
                    $"与请求路径 '{canonicalPath}'（版本 {requestedName.Version}）身份不一致，拒绝混用不同版本");
            }

            // 身份一致且默认上下文已有同版本快照时直接复用，保持类型身份统一。
            return assembly;
        }

        return AssemblyLoadContext.Default.LoadFromAssemblyPath(canonicalPath);
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return path;
        }
    }

    private static string? TryGetLocation(Assembly assembly)
    {
        try
        {
            var location = assembly.Location;
            return string.IsNullOrWhiteSpace(location) ? null : Path.GetFullPath(location);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return null;
        }
    }

    private static bool SameIdentity(AssemblyName left, AssemblyName right) =>
        string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase) &&
        left.Version == right.Version &&
        string.Equals(left.CultureName ?? "", right.CultureName ?? "", StringComparison.OrdinalIgnoreCase) &&
        (left.GetPublicKeyToken() ?? []).SequenceEqual(right.GetPublicKeyToken() ?? []);
}
