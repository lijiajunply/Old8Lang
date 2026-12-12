namespace Old8Lang.Tests.Shared.Configuration;

/// <summary>
/// 只读取显式测试配置（O8_TEST_*），不做隐式全局模块注册或系统级准备。
/// </summary>
public static class TestEnvironment
{
    public const string Prefix = "O8_TEST_";

    public static string? Get(string name) =>
        Environment.GetEnvironmentVariable(Prefix + name);

    public static bool IsSet(string name) => !string.IsNullOrWhiteSpace(Get(name));

    public static string Require(string name) =>
        Get(name) ?? throw new InvalidOperationException(
            $"缺少显式测试环境变量 {Prefix}{name}；按 tests/Environment/README.md 准备后重试。");

    public static IReadOnlyList<string> RequiredMissing(params string[] names) =>
        names.Where(name => !IsSet(name)).Select(name => Prefix + name).ToArray();
}
