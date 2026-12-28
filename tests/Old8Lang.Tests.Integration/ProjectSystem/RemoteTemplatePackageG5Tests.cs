using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Old8Lang.App.Commands;
using Old8Lang.App.Services;
using Old8Lang.PackageManager.Core.Models;
using Old8Lang.PackageManager.Core.Services;
using Old8Lang.ProjectManagement;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// G5 远程模板包集成与端到端测试（覆盖 AC06：最新稳定版、精确版本、原源升级、显式回退、批量更新、
/// 断网、错误身份、签名缺失/不可信、摘要不符、解压超限、跨源跳转、部分更新失败、类型隔离与凭据脱敏）
/// </summary>
public sealed class RemoteTemplatePackageG5Tests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _templatesHome;
    private readonly string _appDllPath;

    public RemoteTemplatePackageG5Tests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"old8-g5-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        _templatesHome = Path.Combine(_tempRoot, "templates-home");
        Directory.CreateDirectory(_templatesHome);
        _appDllPath = ResolveAppDllPath();
    }

    [Fact]
    public async Task G5_EndToEndCli_PublishInstallLatestExactUpgradeDowngradeBatchUpdateAndRedaction()
    {
        var signatureService = new PackageSignatureService();
        using var publisherCert = signatureService.GenerateSelfSignedCertificate("Trusted Template Publisher", "tpl@old8.test");
        var publisherSha256 = publisherCert.GetCertHashString(HashAlgorithmName.SHA256);
        const string secretApiKey = "secret-g5-token-99887766";

        using var server = new MockTemplateRegistryServer(requiredApiKey: secretApiKey);

        // 1. 构造并发布 Company.Templates 1.0.0、1.2.0 与 2.0.0-beta.1（预发布版应被无版本安装跳过）
        var pkg100 = BuildSignedTemplateArchive("Company.Templates", "1.0.0", "corp-app", "Corp App v1.0", publisherCert);
        var pkg120 = BuildSignedTemplateArchive("Company.Templates", "1.2.0", "corp-app", "Corp App v1.2", publisherCert);
        var pkgBeta = BuildSignedTemplateArchive("Company.Templates", "2.0.0-beta.1", "corp-app", "Corp App Beta", publisherCert);
        server.AddPackage("Company.Templates", "1.0.0", PackageTypes.Template, pkg100.ArchivePath, pkg100.SignaturePath, isPrerelease: false);
        server.AddPackage("Company.Templates", "1.2.0", PackageTypes.Template, pkg120.ArchivePath, pkg120.SignaturePath, isPrerelease: false);
        server.AddPackage("Company.Templates", "2.0.0-beta.1", PackageTypes.Template, pkgBeta.ArchivePath, pkgBeta.SignaturePath, isPrerelease: true);

        // 2. 构造带有恶意/干扰 project registry 的工作目录，验证用户级模板安装刻意忽略当前项目源
        var workDir = Path.Combine(_tempRoot, "workspace-with-project");
        Directory.CreateDirectory(workDir);
        File.WriteAllText(Path.Combine(workDir, "o8package.json"), """
            {
              "projectName": "host-project",
              "version": "1.0.0",
              "registry": "http://127.0.0.1:1/should-be-ignored"
            }
            """);

        var env = new Dictionary<string, string?>
        {
            [TemplateStore.StoreHomeEnvVar] = _templatesHome,
            [GlobalPackageConfig.TrustedTemplatePublishersEnvVar] = publisherSha256,
            [GlobalPackageConfig.RegistryEnvVar] = null,
            [GlobalPackageConfig.ApiKeyEnvVar] = null
        };

        // 使用带 userinfo/query 的 URL 传入 --registry，验证索引与日志彻底脱敏
        var dirtyRegistryUrl = server.BaseUrl.Replace("http://", "http://user:pass-hidden@", StringComparison.Ordinal) + "?api_key=leak-query-secret";

        // 3. 无版本远程安装 -> 选中最新稳定版 1.2.0（跳过 2.0.0-beta.1）
        var installLatest = RunCli(
            workDir,
            env,
            "new", "install", "Company.Templates", "--registry", dirtyRegistryUrl, "--api-key", secretApiKey);
        Assert.Equal(0, installLatest.ExitCode);
        Assert.Contains("Company.Templates@1.2.0", installLatest.StdOut);
        Assert.DoesNotContain(secretApiKey, installLatest.StdOut + installLatest.StdErr);
        Assert.DoesNotContain("pass-hidden", installLatest.StdOut + installLatest.StdErr);
        Assert.DoesNotContain("leak-query-secret", installLatest.StdOut + installLatest.StdErr);

        // 验证 registry.json 脱敏且记录为 remote 源
        var registryPath = Path.Combine(_templatesHome, "registry.json");
        var registryJson = File.ReadAllText(registryPath);
        Assert.DoesNotContain(secretApiKey, registryJson);
        Assert.DoesNotContain("pass-hidden", registryJson);
        Assert.DoesNotContain("leak-query-secret", registryJson);
        Assert.Contains("\"sourceType\": \"remote\"", registryJson);
        Assert.Contains(server.BaseUrl, registryJson);

        // 4. 用远程安装的模板创建项目并记录文件摘要
        var generatedDir = Path.Combine(_tempRoot, "generated-corp");
        var createRes = RunCli(workDir, env, "new", "corp-app", "-n", "CorpDemo", "-o", generatedDir);
        Assert.Equal(0, createRes.ExitCode);
        var generatedMainPath = Path.Combine(generatedDir, "src", "main.old8");
        var generatedMainBefore = File.ReadAllText(generatedMainPath);
        Assert.Contains("Corp App v1.2", generatedMainBefore);

        // 5. 精确版本显式回退到 1.0.0
        var downgrade = RunCli(
            workDir,
            env,
            "new", "install", "Company.Templates@1.0.0", "-r", server.BaseUrl, "-k", secretApiKey);
        Assert.Equal(0, downgrade.ExitCode);
        Assert.Contains("回退", downgrade.StdOut);
        Assert.Contains("1.0.0", downgrade.StdOut);

        // 6. 原源更新（不传 --registry，固定从索引中记录的原始源升级到 1.2.0）
        var updateOne = RunCli(workDir, env, "new", "update", "Company.Templates", "--api-key", secretApiKey);
        Assert.Equal(0, updateOne.ExitCode);
        Assert.Contains("从 1.0.0 更新为 1.2.0", updateOne.StdOut);

        // 7. 批量更新：安装第二个包 1.0.0 后服务端发布 1.1.0，同时更新两个包
        var other100 = BuildSignedTemplateArchive("Team.Other", "1.0.0", "team-cli", "Team CLI v1.0", publisherCert);
        var other110 = BuildSignedTemplateArchive("Team.Other", "1.1.0", "team-cli", "Team CLI v1.1", publisherCert);
        server.AddPackage("Team.Other", "1.0.0", PackageTypes.Template, other100.ArchivePath, other100.SignaturePath);
        var installOther = RunCli(workDir, env, "new", "install", "Team.Other@1.0.0", "--registry", server.BaseUrl, "--api-key", secretApiKey);
        Assert.Equal(0, installOther.ExitCode);

        server.AddPackage("Team.Other", "1.1.0", PackageTypes.Template, other110.ArchivePath, other110.SignaturePath);
        var batchUpdate = RunCli(workDir, env, "new", "update", "--api-key", secretApiKey);
        Assert.Equal(0, batchUpdate.ExitCode);
        Assert.Contains("Company.Templates@1.2.0", batchUpdate.StdOut);
        Assert.Contains("已是最新稳定版本", batchUpdate.StdOut);
        Assert.Contains("从 1.0.0 更新为 1.1.0", batchUpdate.StdOut);

        // 8. 验证先前生成的项目内容丝毫未变
        Assert.Equal(generatedMainBefore, File.ReadAllText(generatedMainPath));

        // 9. 验证纯模板包可通过 old8lang publish 直接发布到远程仓库
        var publishSrcDir = CreateTemplateSourceDirectory("Published.ByCli", "1.0.0", "cli-pub-tpl", "Published via CLI");
        var pfxPath = Path.Combine(_tempRoot, "pub-cert.pfx");
        await signatureService.ExportCertificateAsync(publisherCert, pfxPath, "certpass");

        var publishRes = RunCli(
            publishSrcDir,
            env,
            "publish",
            "--registry", server.BaseUrl,
            "--api-key", secretApiKey,
            "--cert", pfxPath,
            "--password", "certpass",
            "-o", Path.Combine(_tempRoot, "pub-dist"),
            "-f");
        Assert.True(publishRes.ExitCode == 0, $"publish failed:\nSTDOUT:\n{publishRes.StdOut}\nSTDERR:\n{publishRes.StdErr}");
        Assert.Contains("old8lang new install Published.ByCli@1.0.0", publishRes.StdOut);

        var installPublished = RunCli(workDir, env, "new", "install", "Published.ByCli", "--registry", server.BaseUrl, "--api-key", secretApiKey);
        Assert.Equal(0, installPublished.ExitCode);
        Assert.Contains("Published.ByCli@1.0.0", installPublished.StdOut);
    }

    [Fact]
    public void G5_FailureBoundaries_OfflineAuthSignatureTrustChecksumRedirectAndPartialBatchUpdate()
    {
        var signatureService = new PackageSignatureService();
        using var trustedCert = signatureService.GenerateSelfSignedCertificate("Trusted Publisher");
        using var untrustedCert = signatureService.GenerateSelfSignedCertificate("Evil Self-Signed Publisher");
        var trustedSha256 = trustedCert.GetCertHashString(HashAlgorithmName.SHA256);
        const string validKey = "valid-key-xyz-123";
        const string wrongKey = "wrong-secret-key-000";

        using var server = new MockTemplateRegistryServer(requiredApiKey: validKey);
        var store = new TemplateStore(_templatesHome);
        var configPath = Path.Combine(_tempRoot, "global-config.json");
        new GlobalPackageConfig
        {
            Registry = server.BaseUrl,
            TrustedTemplatePublishers = [trustedSha256]
        }.Save(configPath);

        var service = new TemplatePackageService(store: store, configPath: configPath);

        // 1. 断网 / 不可达端口 -> 报错且无污染
        var deadPort = GetFreeTcpPort();
        var offlineEx = Assert.Throws<TemplateException>(() =>
            service.Install("Company.Templates", _tempRoot, registryOverride: $"http://127.0.0.1:{deadPort}", apiKeyOverride: validKey));
        Assert.Contains("无法从远程模板源", offlineEx.Message);

        // 准备正常 1.0.0 包并先安装，作为后续失败保留旧版的基线
        var ok100 = BuildSignedTemplateArchive("Company.Templates", "1.0.0", "corp-app", "v1.0", trustedCert);
        server.AddPackage("Company.Templates", "1.0.0", PackageTypes.Template, ok100.ArchivePath, ok100.SignaturePath);

        // 2. 错误身份（401）-> 报错且日志不含错误凭据
        var authEx = Assert.Throws<TemplateException>(() =>
            service.Install("Company.Templates", _tempRoot, registryOverride: server.BaseUrl, apiKeyOverride: wrongKey));
        Assert.Contains("401", authEx.Message);
        Assert.DoesNotContain(wrongKey, authEx.Message);

        // 正常安装 1.0.0
        var installed100 = service.Install("Company.Templates@1.0.0", _tempRoot, server.BaseUrl, validKey);
        Assert.Equal("1.0.0", installed100.Version);

        // 3. 签名缺失（1.1.0 无 .sig）-> 拒绝激活，保留 1.0.0
        var unsigned110 = BuildSignedTemplateArchive("Company.Templates", "1.1.0", "corp-app", "v1.1", trustedCert);
        server.AddPackage("Company.Templates", "1.1.0", PackageTypes.Template, unsigned110.ArchivePath, signaturePath: null);
        var noSigEx = Assert.Throws<TemplateException>(() =>
            service.Install("Company.Templates@1.1.0", _tempRoot, server.BaseUrl, validKey));
        Assert.Contains("缺少有效签名", noSigEx.Message);
        AssertActiveVersion(store, "Company.Templates", "1.0.0");

        // 4. 不可信发布者（1.2.0 由不在信任列表中的自签名证书签名）-> 拒绝激活，保留 1.0.0
        var untrusted120 = BuildSignedTemplateArchive("Company.Templates", "1.2.0", "corp-app", "v1.2", untrustedCert);
        server.AddPackage("Company.Templates", "1.2.0", PackageTypes.Template, untrusted120.ArchivePath, untrusted120.SignaturePath);
        var untrustedEx = Assert.Throws<TemplateException>(() =>
            service.Install("Company.Templates@1.2.0", _tempRoot, server.BaseUrl, validKey));
        Assert.Contains("不受信任", untrustedEx.Message);
        AssertActiveVersion(store, "Company.Templates", "1.0.0");

        // 5. 摘要不符（1.3.0 声明错误 checksum）-> 拒绝激活，保留 1.0.0
        var badChecksum130 = BuildSignedTemplateArchive("Company.Templates", "1.3.0", "corp-app", "v1.3", trustedCert);
        server.AddPackage(
            "Company.Templates", "1.3.0", PackageTypes.Template,
            badChecksum130.ArchivePath, badChecksum130.SignaturePath,
            overrideChecksum: "0000000000000000000000000000000000000000000000000000000000000000");
        var checksumEx = Assert.Throws<TemplateException>(() =>
            service.Install("Company.Templates@1.3.0", _tempRoot, server.BaseUrl, validKey));
        Assert.Contains("完整性校验失败", checksumEx.Message);
        AssertActiveVersion(store, "Company.Templates", "1.0.0");

        // 6. 跨源跳转（302 重定向到外部源）-> 拒绝，保留 1.0.0
        var redirect140 = BuildSignedTemplateArchive("Company.Templates", "1.4.0", "corp-app", "v1.4", trustedCert);
        server.AddPackage(
            "Company.Templates", "1.4.0", PackageTypes.Template,
            redirect140.ArchivePath, redirect140.SignaturePath,
            redirectDownloadTo: "https://evil.invalid/steal.o8pkg");
        var redirectEx = Assert.Throws<TemplateException>(() =>
            service.Install("Company.Templates@1.4.0", _tempRoot, server.BaseUrl, validKey));
        Assert.Contains("cross-origin redirect", redirectEx.Message);
        AssertActiveVersion(store, "Company.Templates", "1.0.0");

        // 7. 批量更新部分失败：第二包 Good.Templates 可升级到 1.1.0，Company.Templates 最新版 1.4.0 触发重定向失败
        var good100 = BuildSignedTemplateArchive("Good.Templates", "1.0.0", "good-tpl", "good v1.0", trustedCert);
        var good110 = BuildSignedTemplateArchive("Good.Templates", "1.1.0", "good-tpl", "good v1.1", trustedCert);
        server.AddPackage("Good.Templates", "1.0.0", PackageTypes.Template, good100.ArchivePath, good100.SignaturePath);
        service.Install("Good.Templates@1.0.0", _tempRoot, server.BaseUrl, validKey);
        server.AddPackage("Good.Templates", "1.1.0", PackageTypes.Template, good110.ArchivePath, good110.SignaturePath);

        var cmd = new NewCommand(service);
        var exitCode = cmd.Execute(["update", "--api-key", validKey]);
        Assert.Equal(1, exitCode);
        AssertActiveVersion(store, "Good.Templates", "1.1.0");
        AssertActiveVersion(store, "Company.Templates", "1.0.0");
    }

    [Fact]
    public async Task G5_SecurityAndTypeIsolation_ZipBombMismatchedManifestSourcePinningAndCredentialScope()
    {
        var signatureService = new PackageSignatureService();
        using var trustedCert = signatureService.GenerateSelfSignedCertificate("Trusted Publisher");
        var trustedSha256 = trustedCert.GetCertHashString(HashAlgorithmName.SHA256);

        using var serverA = new MockTemplateRegistryServer(requiredApiKey: null);
        using var serverB = new MockTemplateRegistryServer(requiredApiKey: null);

        var store = new TemplateStore(_templatesHome);
        var configPath = Path.Combine(_tempRoot, "global-config-sec.json");
        new GlobalPackageConfig
        {
            Registry = serverA.BaseUrl,
            ApiKey = "only-for-server-a",
            TrustedTemplatePublishers = [trustedSha256]
        }.Save(configPath);

        // 1. 凭据同源隔离：仅对 serverA 返回全局 API Key，对 serverB 返回 null
        Assert.Equal("only-for-server-a", GlobalPackageConfig.ResolveApiKeyForRegistry(serverA.BaseUrl, configPath: configPath));
        Assert.Null(GlobalPackageConfig.ResolveApiKeyForRegistry(serverB.BaseUrl, configPath: configPath));

        var service = new TemplatePackageService(store: store, configPath: configPath);

        // 2. 解压超限（高压缩比 6 MiB 单文件 ZIP 炸弹，即使经过合法签名也必须在受限解包阶段拦截）
        var bombDir = CreateTemplateSourceDirectory("Bomb.Templates", "1.0.0", "bomb-tpl", "bomb");
        File.WriteAllBytes(Path.Combine(bombDir, "templates", "demo", "content", "huge.bin"), new byte[6 * 1024 * 1024]);
        var bombArchivePath = Path.Combine(_tempRoot, "Bomb.Templates.1.0.0.o8pkg");
        ZipFile.CreateFromDirectory(bombDir, bombArchivePath, CompressionLevel.SmallestSize, includeBaseDirectory: false);
        var bombSig = await signatureService.SignPackageAsync(bombArchivePath, trustedCert);
        var bombSigPath = bombArchivePath + ".sig";
        await signatureService.WriteSignatureAsync(bombSig, bombSigPath);

        serverA.AddPackage("Bomb.Templates", "1.0.0", PackageTypes.Template, bombArchivePath, bombSigPath);
        var bombEx = Assert.Throws<TemplateException>(() =>
            service.Install("Bomb.Templates@1.0.0", _tempRoot, serverA.BaseUrl));
        Assert.Contains("超过单文件上限", bombEx.Message);

        // 3. 普通代码库包不能作为模板包安装
        var libDir = Path.Combine(_tempRoot, "lib-pkg");
        Directory.CreateDirectory(libDir);
        File.WriteAllText(Path.Combine(libDir, "o8package.json"), """{"projectName":"Math.Lib","version":"1.0.0"}""");
        File.WriteAllText(Path.Combine(libDir, "index.old8"), "func add(a, b) { return a + b }\n");
        var libArchive = await new PackageArchiveService().PackAsync(libDir, Path.Combine(_tempRoot, "Math.Lib.1.0.0.o8pkg"));
        serverA.AddPackage("Math.Lib", "1.0.0", PackageTypes.Library, libArchive, signaturePath: null);

        var wrongTypeEx = Assert.Throws<TemplateException>(() =>
            service.Install("Math.Lib", _tempRoot, serverA.BaseUrl));
        Assert.Contains("普通代码库", wrongTypeEx.Message);

        // 4. 模板包不能通过普通 PackageService 安装为项目依赖
        var tpl100 = BuildSignedTemplateArchive("Pinned.Templates", "1.0.0", "pinned-tpl", "pinned v1.0", trustedCert);
        serverA.AddPackage("Pinned.Templates", "1.0.0", PackageTypes.Template, tpl100.ArchivePath, tpl100.SignaturePath);
        var pkgCacheDir = Path.Combine(_tempRoot, "regular-packages-cache");
        using (var regularPkgService = new PackageService(
            projectRoot: _tempRoot,
            registryOverride: serverA.BaseUrl,
            packagesDirOverride: pkgCacheDir))
        {
            var regularInstall = await regularPkgService.InstallPackageAsync("Pinned.Templates", "1.0.0");
            Assert.False(regularInstall.Success);
            Assert.Contains("template", regularInstall.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(Path.Combine(pkgCacheDir, "Pinned.Templates@1.0.0")));
        }

        // 5. 来源固定：从 serverA 安装后，尝试从 serverB 安装同 ID 的 1.1.0 必须拒绝
        service.Install("Pinned.Templates@1.0.0", _tempRoot, serverA.BaseUrl);
        var tpl110 = BuildSignedTemplateArchive("Pinned.Templates", "1.1.0", "pinned-tpl", "pinned v1.1", trustedCert);
        serverB.AddPackage("Pinned.Templates", "1.1.0", PackageTypes.Template, tpl110.ArchivePath, tpl110.SignaturePath);

        var sourceConflictEx = Assert.Throws<TemplateException>(() =>
            service.Install("Pinned.Templates@1.1.0", _tempRoot, serverB.BaseUrl));
        Assert.Contains("已绑定到其他远程源", sourceConflictEx.Message);
        AssertActiveVersion(store, "Pinned.Templates", "1.0.0");

        // 6. 归档内 o8templates.json 与外层请求 ID/版本不一致必须拒绝
        var spoofed = BuildSignedTemplateArchive("Real.Id", "1.0.0", "spoof-tpl", "spoof", trustedCert);
        serverA.AddPackage("Spoofed.Id", "1.0.0", PackageTypes.Template, spoofed.ArchivePath, spoofed.SignaturePath);
        var mismatchEx = Assert.Throws<TemplateException>(() =>
            service.Install("Spoofed.Id@1.0.0", _tempRoot, serverA.BaseUrl));
        Assert.Contains("ID 不一致", mismatchEx.Message);
    }

    private static void AssertActiveVersion(TemplateStore store, string packageId, string expectedVersion)
    {
        var (registry, warning) = store.TryLoadRegistry();
        Assert.Null(warning);
        var pkg = Assert.Single(registry.Packages, p => p.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expectedVersion, pkg.Version);
    }

    private (string ArchivePath, string SignaturePath) BuildSignedTemplateArchive(
        string packageId,
        string version,
        string shortName,
        string greetingText,
        X509Certificate2 cert)
    {
        var srcDir = CreateTemplateSourceDirectory(packageId, version, shortName, greetingText);
        var archiveService = new PackageArchiveService();
        var archivePath = Path.Combine(_tempRoot, "archives", $"{packageId}.{version}.o8pkg");
        archiveService.PackAsync(srcDir, archivePath).GetAwaiter().GetResult();

        var sigService = new PackageSignatureService();
        var sig = sigService.SignPackageAsync(archivePath, cert).GetAwaiter().GetResult();
        var sigPath = archivePath + ".sig";
        sigService.WriteSignatureAsync(sig, sigPath).GetAwaiter().GetResult();
        return (archivePath, sigPath);
    }

    private string CreateTemplateSourceDirectory(
        string packageId,
        string version,
        string shortName,
        string greetingText)
    {
        var root = Path.Combine(_tempRoot, "tpl-src", $"{packageId}-{version}-{Guid.NewGuid():N}");
        var contentSrcDir = Path.Combine(root, "templates", "demo", "content", "src");
        Directory.CreateDirectory(contentSrcDir);

        File.WriteAllText(Path.Combine(root, "o8templates.json"), $$"""
            {
              "schemaVersion": 1,
              "packageId": "{{packageId}}",
              "version": "{{version}}",
              "author": "Old8Lang Test",
              "description": "Test remote template package",
              "templates": ["templates/demo"]
            }
            """);

        File.WriteAllText(Path.Combine(root, "templates", "demo", "o8template.json"), $$"""
            {
              "schemaVersion": 1,
              "name": "{{greetingText}}",
              "shortName": "{{shortName}}",
              "description": "{{greetingText}}",
              "files": [
                { "source": "o8package.json", "target": "o8package.json", "mode": "project" },
                { "source": "src/main.old8", "target": "src/main.old8", "mode": "text" }
              ]
            }
            """);

        File.WriteAllText(Path.Combine(root, "templates", "demo", "content", "o8package.json"), """
            {
              "projectName": "{{ProjectName}}",
              "version": "{{Version}}",
              "main": "src/main.old8",
              "scripts": {
                "start": "run src/main.old8"
              }
            }
            """);

        File.WriteAllText(Path.Combine(contentSrcDir, "main.old8"),
            $"PrintLine(\"{greetingText}: {{{{ProjectName}}}}\")\n");
        return root;
    }

    private (int ExitCode, string StdOut, string StdErr) RunCli(
        string workingDirectory,
        Dictionary<string, string?> envOverrides,
        params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(_appDllPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        foreach (var (key, val) in envOverrides)
        {
            if (val is null)
            {
                psi.Environment.Remove(key);
            }
            else
            {
                psi.Environment[key] = val;
            }
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet CLI process.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        Assert.True(proc.WaitForExit(30_000), "CLI process timed out.");
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    private static string ResolveAppDllPath()
    {
        var location = typeof(NewCommand).Assembly.Location;
        if (!string.IsNullOrEmpty(location) && File.Exists(location))
        {
            return location;
        }

        throw new FileNotFoundException("Old8Lang.App.dll not found; build solution first.");
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // ignore
        }
    }

    /// <summary>
    /// 隔离本地 HTTP v3 远程包仓库替身（兼容 Old8Lang.PackageManager.Server 协议并支持故障注入）
    /// </summary>
    private sealed class MockTemplateRegistryServer : IDisposable
    {
        private sealed record StoredEntry(
            string PackageId,
            string Version,
            string PackageType,
            byte[] ArchiveBytes,
            byte[]? SignatureBytes,
            string Checksum,
            bool IsPrerelease,
            string? RedirectDownloadTo);

        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loopTask;
        private readonly string? _requiredApiKey;
        private readonly List<StoredEntry> _entries = [];
        private readonly object _sync = new();

        public string BaseUrl { get; }

        public MockTemplateRegistryServer(string? requiredApiKey)
        {
            _requiredApiKey = requiredApiKey;
            var port = GetFreeTcpPort();
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _loopTask = Task.Run(() => ListenLoopAsync(_cts.Token));
        }

        public void AddPackage(
            string packageId,
            string version,
            string packageType,
            string archivePath,
            string? signaturePath,
            bool isPrerelease = false,
            string? overrideChecksum = null,
            string? redirectDownloadTo = null)
        {
            var archiveBytes = File.ReadAllBytes(archivePath);
            var sigBytes = signaturePath != null && File.Exists(signaturePath) ? File.ReadAllBytes(signaturePath) : null;
            var checksum = overrideChecksum ?? Convert.ToBase64String(SHA256.HashData(archiveBytes));

            lock (_sync)
            {
                _entries.RemoveAll(e =>
                    e.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase) &&
                    e.Version.Equals(version, StringComparison.Ordinal));
                _entries.Add(new StoredEntry(
                    packageId, version, PackageTypes.Normalize(packageType),
                    archiveBytes, sigBytes, checksum, isPrerelease, redirectDownloadTo));
            }
        }

        private async Task ListenLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync();
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    break;
                }

                _ = Task.Run(() => HandleRequestAsync(ctx), ct);
            }
        }

        private async Task HandleRequestAsync(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            try
            {
                if (!string.IsNullOrEmpty(_requiredApiKey))
                {
                    var auth = req.Headers["Authorization"];
                    if (!string.Equals(auth, $"Bearer {_requiredApiKey}", StringComparison.Ordinal))
                    {
                        await WriteJsonAsync(res, 401, new { message = "Invalid API key" });
                        return;
                    }
                }

                var path = req.Url?.AbsolutePath ?? "/";

                if (req.HttpMethod == "GET" && path == "/v3/index.json")
                {
                    await WriteJsonAsync(res, 200, new { version = "3.0.0", resources = Array.Empty<object>() });
                    return;
                }

                if (req.HttpMethod == "POST" && path == "/v3/package")
                {
                    await HandleMultipartPublishAsync(req, res);
                    return;
                }

                if (req.HttpMethod == "GET" && path.StartsWith("/v3/package/", StringComparison.Ordinal))
                {
                    var segments = path["/v3/package/".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries)
                        .Select(Uri.UnescapeDataString)
                        .ToArray();

                    if (segments.Length == 1)
                    {
                        var pkgId = segments[0];
                        var versionQuery = req.QueryString["version"];
                        var typeQuery = req.QueryString["packageType"];

                        List<StoredEntry> matched;
                        lock (_sync)
                        {
                            matched = [.. _entries
                                .Where(e => e.PackageId.Equals(pkgId, StringComparison.OrdinalIgnoreCase))
                                .Where(e => string.IsNullOrWhiteSpace(typeQuery) ||
                                            e.PackageType.Equals(PackageTypes.Normalize(typeQuery), StringComparison.OrdinalIgnoreCase))];
                        }

                        if (!string.IsNullOrWhiteSpace(versionQuery))
                        {
                            var exact = matched.FirstOrDefault(e => e.Version == versionQuery);
                            if (exact is null)
                            {
                                await WriteJsonAsync(res, 404, new { message = "Not found" });
                                return;
                            }

                            await WriteJsonAsync(res, 200, new
                            {
                                packageId = exact.PackageId,
                                version = exact.Version,
                                language = "old8lang",
                                packageType = exact.PackageType,
                                checksum = exact.Checksum,
                                size = exact.ArchiveBytes.Length,
                                isListed = true,
                                isPrerelease = exact.IsPrerelease,
                                isSigned = exact.SignatureBytes != null
                            });
                            return;
                        }

                        if (matched.Count == 0)
                        {
                            await WriteJsonAsync(res, 404, new { message = "Not found" });
                            return;
                        }

                        var latest = matched[^1];
                        await WriteJsonAsync(res, 200, new
                        {
                            packageId = latest.PackageId,
                            version = latest.Version,
                            language = "old8lang",
                            packageType = latest.PackageType,
                            checksum = latest.Checksum,
                            size = latest.ArchiveBytes.Length,
                            isListed = true,
                            isPrerelease = latest.IsPrerelease,
                            isSigned = latest.SignatureBytes != null,
                            versions = matched.Select(v => new
                            {
                                version = v.Version,
                                packageType = v.PackageType,
                                isPrerelease = v.IsPrerelease,
                                checksum = v.Checksum,
                                size = v.ArchiveBytes.Length
                            }).ToArray()
                        });
                        return;
                    }

                    if (segments.Length == 3 && segments[2] == "download")
                    {
                        var entry = FindEntry(segments[0], segments[1]);
                        if (entry is null)
                        {
                            await WriteJsonAsync(res, 404, new { message = "Not found" });
                            return;
                        }

                        if (!string.IsNullOrWhiteSpace(entry.RedirectDownloadTo))
                        {
                            res.StatusCode = 302;
                            res.Headers["Location"] = entry.RedirectDownloadTo;
                            res.Close();
                            return;
                        }

                        res.StatusCode = 200;
                        res.ContentType = "application/octet-stream";
                        res.Headers["X-Package-Type"] = entry.PackageType;
                        res.Headers["X-Package-Checksum"] = entry.Checksum;
                        res.ContentLength64 = entry.ArchiveBytes.Length;
                        await res.OutputStream.WriteAsync(entry.ArchiveBytes);
                        res.Close();
                        return;
                    }

                    if (segments.Length == 3 && segments[2] == "signature")
                    {
                        var entry = FindEntry(segments[0], segments[1]);
                        if (entry?.SignatureBytes is null)
                        {
                            await WriteJsonAsync(res, 404, new { message = "Signature not found" });
                            return;
                        }

                        res.StatusCode = 200;
                        res.ContentType = "application/json";
                        res.ContentLength64 = entry.SignatureBytes.Length;
                        await res.OutputStream.WriteAsync(entry.SignatureBytes);
                        res.Close();
                        return;
                    }
                }

                await WriteJsonAsync(res, 404, new { message = "Route not found" });
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                try
                {
                    res.StatusCode = 500;
                    res.Close();
                }
                catch (Exception templateException) when (templateException is ObjectDisposedException or AggregateException or InvalidOperationException or IOException or SocketException or OperationCanceledException) {
                    // ignore
                }
            }
        }

        private async Task HandleMultipartPublishAsync(HttpListenerRequest req, HttpListenerResponse res)
        {
            using var rawStream = new MemoryStream();
            await req.InputStream.CopyToAsync(rawStream);
            var rawBytes = rawStream.ToArray();

            var contentType = req.ContentType ?? string.Empty;
            var boundaryMarker = "boundary=";
            var bIndex = contentType.IndexOf(boundaryMarker, StringComparison.OrdinalIgnoreCase);
            if (bIndex < 0)
            {
                await WriteJsonAsync(res, 400, new { message = "Missing multipart boundary" });
                return;
            }

            var boundary = contentType[(bIndex + boundaryMarker.Length)..].Trim().Trim('"');
            var parts = ParseMultipart(rawBytes, boundary);

            if (!parts.TryGetValue("PackageFile", out var pkgBytes))
            {
                await WriteJsonAsync(res, 400, new { message = "Missing PackageFile" });
                return;
            }

            using var archiveMem = new MemoryStream(pkgBytes);
            var meta = await new PackageArchiveService().ReadPackageMetadataFromArchiveAsync(archiveMem);
            if (meta is null)
            {
                await WriteJsonAsync(res, 400, new { message = "Invalid archive metadata" });
                return;
            }

            parts.TryGetValue("SignatureFile", out var sigBytes);
            var checksum = Convert.ToBase64String(SHA256.HashData(pkgBytes));
            var declaredType = parts.TryGetValue("PackageType", out var ptBytes)
                ? Encoding.UTF8.GetString(ptBytes).Trim()
                : meta.PackageType;

            if (!string.Equals(PackageTypes.Normalize(declaredType), PackageTypes.Normalize(meta.PackageType),
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJsonAsync(res, 400, new { message = "Mismatched packageType" });
                return;
            }

            lock (_sync)
            {
                _entries.Add(new StoredEntry(
                    meta.Id, meta.Version, PackageTypes.Normalize(meta.PackageType),
                    pkgBytes, sigBytes, checksum, meta.Version.Contains('-'), null));
            }

            await WriteJsonAsync(res, 201, new
            {
                packageId = meta.Id,
                version = meta.Version,
                packageType = PackageTypes.Normalize(meta.PackageType),
                checksum
            });
        }

        private static Dictionary<string, byte[]> ParseMultipart(byte[] body, string boundary)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var delim = Encoding.ASCII.GetBytes("--" + boundary);
            var crlfCrlf = Encoding.ASCII.GetBytes("\r\n\r\n");

            int pos = IndexOfBytes(body, delim, 0);
            while (pos >= 0)
            {
                int partStart = pos + delim.Length;
                if (partStart + 2 <= body.Length && body[partStart] == '-' && body[partStart + 1] == '-')
                {
                    break;
                }

                if (partStart + 2 <= body.Length && body[partStart] == '\r' && body[partStart + 1] == '\n')
                {
                    partStart += 2;
                }

                int nextDelim = IndexOfBytes(body, delim, partStart);
                if (nextDelim < 0)
                {
                    break;
                }

                int headerEnd = IndexOfBytes(body, crlfCrlf, partStart);
                if (headerEnd >= 0 && headerEnd < nextDelim)
                {
                    var headerText = Encoding.UTF8.GetString(body, partStart, headerEnd - partStart);
                    var contentStart = headerEnd + 4;
                    var contentEnd = nextDelim;
                    if (contentEnd >= contentStart + 2 && body[contentEnd - 2] == '\r' && body[contentEnd - 1] == '\n')
                    {
                        contentEnd -= 2;
                    }

                    var nameMarker = "name=";
                    var nameStart = headerText.IndexOf(nameMarker, StringComparison.OrdinalIgnoreCase);
                    if (nameStart >= 0)
                    {
                        nameStart += nameMarker.Length;
                        string fieldName;
                        if (nameStart < headerText.Length && headerText[nameStart] == '"')
                        {
                            nameStart++;
                            var nameEnd = headerText.IndexOf('"', nameStart);
                            fieldName = nameEnd > nameStart ? headerText[nameStart..nameEnd] : string.Empty;
                        }
                        else
                        {
                            var nameEnd = headerText.IndexOfAny([';', '\r', '\n', ' '], nameStart);
                            fieldName = nameEnd > nameStart
                                ? headerText[nameStart..nameEnd]
                                : headerText[nameStart..];
                        }

                        if (!string.IsNullOrEmpty(fieldName))
                        {
                            result[fieldName] = body[contentStart..contentEnd];
                        }
                    }
                }

                pos = nextDelim;
            }

            return result;
        }

        private static int IndexOfBytes(byte[] haystack, byte[] needle, int startIndex)
        {
            for (int i = startIndex; i <= haystack.Length - needle.Length; i++)
            {
                var match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return i;
                }
            }

            return -1;
        }

        private StoredEntry? FindEntry(string packageId, string version)
        {
            lock (_sync)
            {
                return _entries.FirstOrDefault(e =>
                    e.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase) &&
                    e.Version.Equals(version, StringComparison.Ordinal));
            }
        }

        private static async Task WriteJsonAsync(HttpListenerResponse res, int statusCode, object payload)
        {
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
            res.StatusCode = statusCode;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes);
            res.Close();
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) { Trace.TraceWarning("{0}", caughtException); }
            try { _listener.Close(); } catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or SocketException or System.Net.WebSockets.WebSocketException or HttpListenerException or InvalidOperationException) { Trace.TraceWarning("{0}", caughtException); }
            try { _loopTask.Wait(1000); } catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) { Trace.TraceWarning("{0}", caughtException); }
            _cts.Dispose();
        }
    }
}
