using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Backends.Compiler.Persistence;

/// <summary>
/// 真实 C# 消费项目的留证执行：由测试协调者显式给出 SDK 与离线源，逐个子进程保存命令、工作目录、退出码和原始输出，
/// 并把 restore 实际生成的资产文件与运行的 DLL 摘要写入回执。任何缺项、超时或来源不符都直接失败。
/// 回执只记录本类主动设置的环境变量，不转储继承的环境。
/// </summary>
internal sealed class NestedConsumerEvidence
{
    private const string DotnetVariable = "O8_NESTED_CONSUMER_DOTNET";
    private const string SdkVersionVariable = "O8_NESTED_CONSUMER_SDK_VERSION";
    private const string NuGetConfigVariable = "O8_NESTED_CONSUMER_NUGET_CONFIG";
    private const string PackagesVariable = "O8_NESTED_CONSUMER_PACKAGES";
    private const string EvidenceVariable = "O8_NESTED_CONSUMER_EVIDENCE_DIR";

    private static readonly string[] Variables =
        [DotnetVariable, SdkVersionVariable, NuGetConfigVariable, PackagesVariable, EvidenceVariable];

    private static readonly string[] VersionArguments = ["--version"];
    private static readonly JsonSerializerOptions ReceiptOptions = new() { WriteIndented = true };

    private readonly string _dotnet;
    private readonly string _sdkVersion;
    private readonly string _nugetConfig;
    private readonly string _packages;
    private readonly string _directory;
    private readonly List<object> _steps = [];
    private readonly Dictionary<string, object> _files = new(StringComparer.Ordinal);
    private Dictionary<string, string?> _environment = [];
    private string _state = "RUNNING";
    private string? _error;

    private NestedConsumerEvidence(string dotnet, string sdkVersion, string nugetConfig, string packages, string root)
    {
        _dotnet = dotnet;
        _sdkVersion = sdkVersion;
        _nugetConfig = nugetConfig;
        _packages = packages;
        _directory = Path.Combine(root, $"cs-consumer-{Guid.NewGuid():N}");
    }

    /// <summary>五个变量都未设置时返回 <c>null</c>（默认行为）；只设置一部分视为配置错误。</summary>
    public static NestedConsumerEvidence? FromEnvironment()
    {
        var values = Variables.Select(static name => System.Environment.GetEnvironmentVariable(name)).ToArray();
        if (values.All(string.IsNullOrEmpty)) return null;
        var missing = Variables.Where((_, index) => string.IsNullOrEmpty(values[index])).ToArray();
        Require(missing.Length == 0, $"留证配置不完整，缺少 {string.Join(", ", missing)}");

        var dotnet = LocalPath(values[0]!, DotnetVariable);
        var nugetConfig = LocalPath(values[2]!, NuGetConfigVariable);
        var packages = LocalPath(values[3]!, PackagesVariable);
        var root = LocalPath(values[4]!, EvidenceVariable);
        Require(File.Exists(dotnet), $"SDK 可执行文件不存在: {dotnet}");
        Require(Directory.Exists(packages), $"离线包目录不存在: {packages}");
        Require(Directory.Exists(root), $"证据目录不存在: {root}");
        Require(!IsWithin(root, Path.GetTempPath()), $"证据目录不能位于临时目录: {root}");
        RequireOfflineConfig(nugetConfig);
        return new NestedConsumerEvidence(dotnet, values[1]!, nugetConfig, packages, root);
    }

    /// <summary>依次执行 SDK 确认、restore、严格构建和真实 DLL，返回最后一个子进程的结果供原断言使用。</summary>
    public async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(
        string projectPath, string workingDirectory, string[] referencedAssemblies)
    {
        Directory.CreateDirectory(_directory);
        _environment = ChildEnvironment(workingDirectory);
        try
        {
            Record("dotnet", _dotnet);
            Record("nugetConfig", _nugetConfig);
            Retain(projectPath);
            Retain(Path.Combine(workingDirectory, "Program.cs"));
            foreach (var assembly in referencedAssemblies) Record("reference:" + Path.GetFileName(assembly), assembly);
            Save();

            var version = await RunStepAsync("sdk-version", VersionArguments, workingDirectory, 60);
            Require(version.StandardOutput.Trim() == _sdkVersion,
                $"子进程 SDK 版本为 '{version.StandardOutput.Trim()}'，期望 '{_sdkVersion}'");

            // 不生成 apphost：直接用指定的 dotnet 运行 DLL，离线源也就不需要 Microsoft.NETCore.App.Host 包。
            string[] properties =
                ["-p:Configuration=Release", "-p:UseAppHost=false"];
            var identity = await RunStepAsync("sdk-properties",
            [
                "msbuild", projectPath, "-nologo", "-getProperty:NETCoreSdkVersion", "-getProperty:MSBuildToolsPath",
                .. properties
            ], workingDirectory, 120);
            RequireSdkIdentity(identity.StandardOutput);

            await RunStepAsync("restore",
            [
                "restore", projectPath, "--configfile", _nugetConfig, "--packages", _packages, "--disable-parallel",
                "--force", "-warnaserror", .. properties
            ], workingDirectory, 600);
            var assets = Path.Combine(workingDirectory, "obj", "project.assets.json");
            Require(File.Exists(assets), "restore 未生成 project.assets.json");
            Retain(assets);
            Save();
            RequireAssets(assets, projectPath);
            var assetsDigest = Digest(assets);

            await RunStepAsync("build",
            [
                "build", projectPath, "--no-restore", "--no-incremental", "-nologo", "-warnaserror", "-m:1",
                "-p:UseSharedCompilation=false", $"-p:NuGetPackageRoot={_packages.Replace('\\', '/')}/", .. properties
            ], workingDirectory, 600);
            Require(Digest(assets) == assetsDigest, "构建期间 project.assets.json 被改写");

            var output = Path.Combine(workingDirectory, "bin", "Release", "net10.0");
            var consumer = Path.Combine(output, "CsConsumer.dll");
            Require(File.Exists(consumer), $"构建未生成 {consumer}");
            Record("output:CsConsumer.dll", consumer);
            foreach (var assembly in referencedAssemblies)
            {
                var copied = Path.Combine(output, Path.GetFileName(assembly));
                Require(File.Exists(copied) && Digest(copied) == Digest(assembly), $"构建输出与引用的 DLL 不一致: {copied}");
            }

            Retain(Path.Combine(output, "CsConsumer.runtimeconfig.json"));
            Retain(Path.Combine(output, "CsConsumer.deps.json"));
            var run = await RunStepAsync("run", [consumer], workingDirectory, 120);
            _state = "CONSUMER_EXECUTED";
            Save();
            return (run.ExitCode, run.StandardOutput, run.StandardError);
        }
        catch (Exception exception)
        {
            _state = "FAILED";
            _error = $"{exception.GetType().FullName}: {exception.Message}";
            Save();
            throw;
        }
    }

    /// <summary>原测试断言全部通过后才写入最终状态。</summary>
    public void MarkAssertionsPassed()
    {
        _state = "ASSERTIONS_PASSED";
        Save();
    }

    private async Task<ProcessResult> RunStepAsync(string label, string[] arguments, string workingDirectory,
        int timeoutSeconds)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var result = await ProcessRunner.RunAsync(_dotnet, arguments, workingDirectory,
            timeout: TimeSpan.FromSeconds(timeoutSeconds), environment: _environment);
        var stdout = Path.Combine(_directory, label + ".stdout");
        var stderr = Path.Combine(_directory, label + ".stderr");
        await File.WriteAllBytesAsync(stdout, result.StandardOutputBytes);
        await File.WriteAllBytesAsync(stderr, result.StandardErrorBytes);
        _steps.Add(new
        {
            label,
            fileName = _dotnet,
            arguments,
            workingDirectory,
            startedAt,
            durationMs = (long)result.Duration.TotalMilliseconds,
            exitCode = result.ExitCode,
            timedOut = result.TimedOut,
            stdoutSha256 = Digest(stdout),
            stderrSha256 = Digest(stderr)
        });
        Save();
        Require(!result.TimedOut, $"{label} 超时（{timeoutSeconds} 秒）");
        Require(result.ExitCode == 0,
            $"{label} 退出码为 {result.ExitCode}:\nSTDOUT:\n{result.StandardOutput}\nSTDERR:\n{result.StandardError}");
        return result;
    }

    /// <summary>
    /// 测试宿主本身由 dotnet 启动，会把自己的 MSBuild 与宿主路径传给子进程；必须清除，否则子进程可能使用父 SDK。
    /// </summary>
    private Dictionary<string, string?> ChildEnvironment(string workingDirectory)
    {
        var sdkRoot = Path.GetDirectoryName(_dotnet)!;
        var state = Path.Combine(workingDirectory, ".nested-state");
        return new Dictionary<string, string?>
        {
            ["MSBuildSDKsPath"] = null,
            ["MSBuildExtensionsPath"] = null,
            ["MSBUILD_EXE_PATH"] = null,
            ["DOTNET_STARTUP_HOOKS"] = null,
            ["DOTNET_ADDITIONAL_DEPS"] = null,
            ["DOTNET_SHARED_STORE"] = null,
            ["DOTNET_ROLL_FORWARD"] = null,
            ["DOTNET_HOST_PATH"] = _dotnet,
            ["DOTNET_ROOT"] = sdkRoot,
            ["DOTNET_ROOT_" + RuntimeInformation.ProcessArchitecture.ToString().ToUpperInvariant()] = sdkRoot,
            ["DOTNET_MULTILEVEL_LOOKUP"] = "0",
            ["DOTNET_CLI_HOME"] = Path.Combine(state, "home"),
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "1",
            ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "0",
            ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "0",
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["NUGET_PACKAGES"] = _packages,
            ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(state, "http"),
            ["NUGET_PLUGINS_CACHE_PATH"] = Path.Combine(state, "plugins"),
            ["NUGET_SCRATCH"] = Path.Combine(state, "scratch")
        };
    }

    private void RequireSdkIdentity(string output)
    {
        using var document = JsonDocument.Parse(output);
        var properties = document.RootElement.GetProperty("Properties");
        var version = properties.GetProperty("NETCoreSdkVersion").GetString();
        var tools = properties.GetProperty("MSBuildToolsPath").GetString();
        var expected = Path.Combine(Path.GetDirectoryName(_dotnet)!, "sdk", _sdkVersion);
        Require(version == _sdkVersion && tools is { Length: > 0 } && SamePath(tools, expected),
            $"MSBuild 实际来自 '{tools}'（SDK {version}），期望 '{expected}'");
    }

    /// <summary>核对 restore 实际采用的项目、配置、源与包目录，而不是假定命令行参数已生效。</summary>
    private void RequireAssets(string assetsPath, string projectPath)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(assetsPath));
        var root = document.RootElement;
        var restore = root.GetProperty("project").GetProperty("restore");
        Require(SamePath(restore.GetProperty("projectPath").GetString()!, projectPath), "资产文件不属于本次消费项目");

        var configs = restore.GetProperty("configFilePaths").EnumerateArray().Select(static item => item.GetString()!)
            .ToArray();
        Require(configs.Length == 1 && SamePath(configs[0], _nugetConfig),
            $"restore 使用了其他 NuGet 配置: {string.Join(", ", configs)}");

        var folders = root.GetProperty("packageFolders").EnumerateObject().Select(static item => item.Name).ToArray();
        Require(folders.Length == 1 && SamePath(folders[0], _packages),
            $"restore 使用了其他包目录: {string.Join(", ", folders)}");

        foreach (var source in restore.GetProperty("sources").EnumerateObject())
            LocalPath(source.Name, "资产文件中的包源");
    }

    private static void RequireOfflineConfig(string path)
    {
        Require(File.Exists(path), $"NuGet 配置不存在: {path}");
        var configuration = XDocument.Load(path).Root;
        Require(configuration?.Element("packageSourceCredentials") is null && configuration?.Element("apikeys") is null,
            "离线 NuGet 配置不能包含凭据");
        var sources = configuration?.Element("packageSources");
        Require(sources?.Element("clear") is not null, "离线 NuGet 配置必须先清除默认包源");
        var entries = sources!.Elements("add").Concat(configuration!.Elements("auditSources").Elements("add")).ToArray();
        Require(entries.Length > 0, "离线 NuGet 配置没有包源");
        foreach (var entry in entries)
        {
            var source = LocalPath((string?)entry.Attribute("value") ?? string.Empty, "NuGet 包源");
            Require(Directory.Exists(source), $"离线包源不存在: {source}");
        }
    }

    /// <summary>只接受本机绝对路径；URL、相对路径与网络共享一律拒绝。</summary>
    private static string LocalPath(string value, string description)
    {
        Require(Path.IsPathFullyQualified(value) && !value.StartsWith(@"\\", StringComparison.Ordinal) &&
                !value.StartsWith("//", StringComparison.Ordinal), $"{description} 必须是本机绝对路径: {value}");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static bool SamePath(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), PathComparison);

    private static bool IsWithin(string path, string parent) =>
        (path + Path.DirectorySeparatorChar).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent)) + Path.DirectorySeparatorChar, PathComparison);

    private static string Digest(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private void Record(string name, string path) => _files[name] = new { path, sha256 = Digest(path) };

    private void Retain(string path)
    {
        var name = Path.GetFileName(path);
        File.Copy(path, Path.Combine(_directory, name), overwrite: true);
        Record("retained:" + name, path);
    }

    private void Save() => File.WriteAllText(Path.Combine(_directory, "receipt.json"), JsonSerializer.Serialize(new
    {
        schema = "o8.nested-consumer/1",
        state = _state,
        error = _error,
        expectedSdkVersion = _sdkVersion,
        packages = _packages,
        environment = _environment,
        files = _files,
        steps = _steps
    }, ReceiptOptions));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("嵌套消费项目留证失败：" + message);
    }
}
