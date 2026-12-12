namespace Old8Lang.Tests.Shared.Artifacts;

/// <summary>各项目/档位/平台的唯一证据目录。</summary>
public static class ArtifactPaths
{
    public static string Root =>
        Environment.GetEnvironmentVariable("O8_TEST_ARTIFACTS_ROOT")
        ?? Path.Combine(AppContext.BaseDirectory, "artifacts");

    public static string For(RunIdentity identity, string project) =>
        Path.Combine(Root, identity.RunId, project, identity.Profile, identity.Platform);

    public static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    public static string WriteAllText(string directory, string fileName, string content)
    {
        Ensure(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, content);
        return path;
    }
}
