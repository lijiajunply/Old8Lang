using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;

namespace Old8Lang.Compiler.Roslyn.Infrastructure;

/// <summary>
/// 进程级只读元数据引用池：最小核心 BCL + Old8Lang 运行时/宿主模块程序集。
/// </summary>
public static class RoslynReferenceCache
{
    private static readonly string[] CoreBclNames =
    [
        "System.Private.CoreLib",
        "System.Runtime",
        "System.Collections",
        "System.Collections.Concurrent",
        "System.Linq",
        "System.Linq.Expressions",
        "System.Threading",
        "System.Threading.Tasks",
        "System.Console",
        "System.Text.Json",
        "System.Memory",
        "System.ObjectModel",
        "System.Runtime.Extensions",
        "netstandard"
    ];

    private static readonly Lazy<IReadOnlyList<MetadataReference>> ReferencesLazy =
        new(BuildReferences, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly ConcurrentDictionary<string, MetadataReference> ExtraReferences = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>获取可复用的只读元数据引用列表。</summary>
    public static IReadOnlyList<MetadataReference> References => ReferencesLazy.Value;

    /// <summary>追加一个尚未登记的程序集引用。</summary>
    public static MetadataReference AddReference(string assemblyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        var fullPath = Path.GetFullPath(assemblyPath);
        return ExtraReferences.GetOrAdd(fullPath, static path => MetadataReference.CreateFromFile(path));
    }

    /// <summary>合并默认引用池与额外引用。</summary>
    public static IReadOnlyList<MetadataReference> GetReferences(IEnumerable<string>? extraAssemblyPaths)
    {
        if (extraAssemblyPaths is null)
        {
            return References;
        }

        var paths = extraAssemblyPaths
            .Where(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (paths.Length == 0)
        {
            return References;
        }

        var result = new List<MetadataReference>(References.Count + paths.Length);
        result.AddRange(References);
        foreach (var path in paths)
        {
            result.Add(AddReference(path));
        }

        return result;
    }

    private static IReadOnlyList<MetadataReference> BuildReferences()
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (!string.IsNullOrWhiteSpace(tpa))
        {
            foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (!string.IsNullOrEmpty(name))
                {
                    byName.TryAdd(name, path);
                }
            }
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var location = assembly.Location;
            if (string.IsNullOrEmpty(location) || !File.Exists(location))
            {
                continue;
            }

            var name = assembly.GetName().Name;
            if (!string.IsNullOrEmpty(name))
            {
                byName[name] = location;
            }
        }

        var baseDirectory = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(baseDirectory) && Directory.Exists(baseDirectory))
        {
            foreach (var path in Directory.EnumerateFiles(baseDirectory, "*.dll"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.StartsWith("Old8Lang", StringComparison.OrdinalIgnoreCase) ||
                    name is "netstandard" or "System.Runtime")
                {
                    byName[name] = path;
                }
            }
        }

        var selected = new List<MetadataReference>();
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void TryAddPath(string path)
        {
            if (File.Exists(path) && added.Add(path))
            {
                selected.Add(MetadataReference.CreateFromFile(path));
            }
        }

        void TryAdd(string name)
        {
            if (byName.TryGetValue(name, out var path))
            {
                TryAddPath(path);
            }
        }

        var referencePackDirectory = FindReferencePackDirectory();
        if (referencePackDirectory is not null)
        {
            foreach (var name in CoreBclNames)
            {
                TryAddPath(Path.Combine(referencePackDirectory, name + ".dll"));
            }

            TryAddPath(Path.Combine(referencePackDirectory, "System.Runtime.dll"));
        }
        else
        {
            foreach (var name in CoreBclNames)
            {
                TryAdd(name);
            }
        }

        foreach (var pair in byName.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (pair.Key.StartsWith("Old8Lang", StringComparison.OrdinalIgnoreCase))
            {
                TryAddPath(pair.Value);
            }
        }

        return selected;
    }

    private static string? FindReferencePackDirectory()
    {
        try
        {
            var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location);
            if (string.IsNullOrEmpty(runtimeDirectory))
            {
                return null;
            }

            // shared/Microsoft.NETCore.App/<version> -> dotnet root
            var sharedRoot = Directory.GetParent(runtimeDirectory)?.Parent?.FullName;
            if (string.IsNullOrEmpty(sharedRoot))
            {
                return null;
            }

            var dotnetRoot = Directory.GetParent(sharedRoot)?.FullName;
            if (string.IsNullOrEmpty(dotnetRoot))
            {
                return null;
            }

            var packsDirectory = Path.Combine(dotnetRoot, "packs", "Microsoft.NETCore.App.Ref");
            if (!Directory.Exists(packsDirectory))
            {
                return null;
            }

            var major = Environment.Version.Major;
            foreach (var versionDirectory in Directory.EnumerateDirectories(packsDirectory)
                         .OrderByDescending(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
            {
                var candidate = Path.Combine(versionDirectory, "ref", $"net{major}.0");
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "System.Runtime.dll")))
                {
                    return candidate;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        return null;
    }
}
