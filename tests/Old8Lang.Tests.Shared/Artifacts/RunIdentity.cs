namespace Old8Lang.Tests.Shared.Artifacts;

/// <summary>一次运行的稳定身份；不跨运行复用 runId。</summary>
public sealed record RunIdentity(string RunId, string Configuration, string Profile, string Platform)
{
    public static RunIdentity Create(string profile, string configuration)
    {
        var runId = Environment.GetEnvironmentVariable("O8_TEST_RUN_ID");
        if (string.IsNullOrWhiteSpace(runId))
            runId = $"{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}"[..26];

        var platform = $"{Environment.OSVersion.Platform.ToString().ToLowerInvariant()}-" +
                       $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
        return new RunIdentity(runId, configuration, profile, platform);
    }
}
