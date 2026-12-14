namespace Old8Lang.ProjectManagement;

/// <summary>
/// 项目配置与默认环境文件内容工厂（供 init 与模板系统共享）
/// </summary>
public static class ProjectConfigFactory
{
    public static ProjectConfig CreateApplicationConfig(
        string projectName,
        string version = "1.0.0",
        string? description = null,
        string author = "",
        string license = "MIT",
        string main = "src/main.old8",
        string old8LangVersion = "^1.0.0",
        bool includeTests = true)
    {
        var scripts = new Dictionary<string, string>
        {
            ["start"] = $"run {main}",
            ["dev"] = $"-f {main} --env development",
            ["prod"] = $"-f {main} --env production"
        };

        if (includeTests)
        {
            scripts["test"] = "run tests/test_main.old8";
        }

        return new ProjectConfig
        {
            ProjectName = projectName,
            Version = version,
            Description = description ?? $"{projectName} project",
            Author = author,
            License = license,
            Main = main,
            Framework = "interpreter",
            Old8Lang = new Old8LangConfig
            {
                Version = old8LangVersion,
                Runtime = "interpreter",
                Environments = new Dictionary<string, EnvironmentConfig>
                {
                    ["development"] = new EnvironmentConfig
                    {
                        Debug = true,
                        LogLevel = "debug",
                        Runtime = "interpreter"
                    },
                    ["production"] = new EnvironmentConfig
                    {
                        Debug = false,
                        LogLevel = "error",
                        Runtime = "il"
                    }
                }
            },
            References = [],
            Scripts = scripts
        };
    }

    public static ProjectConfig CreateLibraryConfig(
        string projectName,
        string version = "1.0.0",
        string? description = null,
        string author = "",
        string license = "MIT",
        string main = "src/index.old8",
        string old8LangVersion = "^1.0.0",
        bool includeTests = false)
    {
        var config = CreateApplicationConfig(
            projectName: projectName,
            version: version,
            description: description,
            author: author,
            license: license,
            main: main,
            old8LangVersion: old8LangVersion,
            includeTests: includeTests);

        config.Scripts["build"] = $"build-dll {main}";
        return config;
    }

    public static IReadOnlyDictionary<string, string> CreateDefaultEnvFileContents() =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [".old8env"] = """
                # Old8Lang 环境变量配置
                # 通用环境变量（所有环境共享）

                # 应用配置
                APP_NAME=MyOld8App
                APP_VERSION=1.0.0

                # 数据库配置（开发环境默认值）
                DB_HOST=localhost
                DB_PORT=5432
                DB_NAME=old8lang_dev
                """,
            [".old8env.development"] = """
                # 开发环境特定配置
                DEBUG=true
                LOG_LEVEL=debug
                API_URL=http://localhost:3000
                """,
            [".old8env.production"] = """
                # 生产环境特定配置
                DEBUG=false
                LOG_LEVEL=error
                API_URL=https://api.production.com
                """
        };
}
