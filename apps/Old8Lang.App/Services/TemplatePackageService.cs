using Old8Lang.PackageManager.Core.Exceptions;
using Old8Lang.PackageManager.Core.Models;
using Old8Lang.PackageManager.Core.Services;
using Old8Lang.ProjectManagement;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.App.Services;

/// <summary>
/// 模板包管理服务（组合内置模板、本地快照存储、远程仓库下载与签名验证）
/// </summary>
public sealed class TemplatePackageService
{
    public TemplateStore Store { get; }
    private readonly Func<IReadOnlyList<TemplateEntry>> _builtInLoader;
    private readonly string? _configPath;
    private readonly Func<string, string?, RemotePackageSource> _remoteSourceFactory;

    public TemplatePackageService(
        TemplateStore? store = null,
        Func<IReadOnlyList<TemplateEntry>>? builtInLoader = null,
        string? configPath = null,
        Func<string, string?, RemotePackageSource>? remoteSourceFactory = null)
    {
        Store = store ?? new TemplateStore();
        _builtInLoader = builtInLoader ?? (() => BuiltInTemplateRegistry.LoadBuiltInTemplates());
        _configPath = configPath;
        _remoteSourceFactory = remoteSourceFactory ?? ((registryUrl, apiKey) =>
            new RemotePackageSource(
                name: "Old8Lang Templates Registry",
                source: registryUrl,
                apiKey: apiKey,
                timeout: 30,
                language: "old8lang",
                httpClient: null));
    }

    public TemplateCatalog CreateCatalog()
    {
        var builtIns = _builtInLoader();
        return new TemplateCatalog(builtIns, Store);
    }

    /// <summary>
    /// 判断输入参数是本地目录路径还是远程包标识
    /// </summary>
    public static bool IsLocalPathSpecifier(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return false;
        }

        if (spec.StartsWith("./", StringComparison.Ordinal) ||
            spec.StartsWith("../", StringComparison.Ordinal) ||
            spec.StartsWith(".\\", StringComparison.Ordinal) ||
            spec.StartsWith("..\\", StringComparison.Ordinal) ||
            spec == "." ||
            spec == ".." ||
            spec.StartsWith("~/", StringComparison.Ordinal) ||
            spec == "~" ||
            Path.IsPathRooted(spec) ||
            spec.Contains('/') ||
            spec.Contains('\\'))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 解析远程模板包标识（PackageId 或 PackageId@major.minor.patch）
    /// </summary>
    public static (string PackageId, string? ExactVersion) ParseRemoteSpecifier(string specifier)
    {
        if (string.IsNullOrWhiteSpace(specifier))
        {
            throw new TemplateException("请指定模板包 ID 或本地目录路径。");
        }

        var trimmed = specifier.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex < 0)
        {
            TemplateValidator.ValidatePackageId(trimmed, "new install");
            return (trimmed, null);
        }

        if (trimmed.IndexOf('@', atIndex + 1) >= 0)
        {
            throw new TemplateException($"模板包标识 '{specifier}' 格式无效，仅允许使用一次 '@' 指定精确版本（如 Company.Templates@1.2.0）。");
        }

        var packageId = trimmed[..atIndex];
        var version = trimmed[(atIndex + 1)..];
        if (string.IsNullOrWhiteSpace(packageId) || string.IsNullOrWhiteSpace(version))
        {
            throw new TemplateException($"模板包标识 '{specifier}' 格式无效，示例: Company.Templates@1.2.0。");
        }

        TemplateValidator.ValidatePackageId(packageId, "new install");
        TemplateValidator.ValidateStrictSemVer(version, "new install");
        return (packageId, version);
    }

    public TemplateInstallResult Install(
        string specifier,
        string workingDirectory,
        string? registryOverride = null,
        string? apiKeyOverride = null)
    {
        if (string.IsNullOrWhiteSpace(specifier))
        {
            throw new TemplateException(
                "请指定要安装的模板目录或远程模板包，例如: old8lang new install ./my-templates 或 old8lang new install Company.Templates");
        }

        if (IsLocalPathSpecifier(specifier))
        {
            if (!string.IsNullOrWhiteSpace(registryOverride))
            {
                throw new TemplateException("本地目录安装不支持 '--registry' 选项。");
            }

            var resolvedPath = ResolveLocalPath(specifier, workingDirectory);
            var catalog = CreateCatalog();
            return Store.InstallLocalDirectory(resolvedPath, catalog.BuiltInShortNames);
        }

        var (packageId, exactVersion) = ParseRemoteSpecifier(specifier);
        var registryUrl = GlobalPackageConfig.ResolveTemplateRegistryUrl(registryOverride, _configPath);
        var apiKey = GlobalPackageConfig.ResolveApiKeyForRegistry(registryUrl, apiKeyOverride, _configPath);
        var trustedPublishers = GlobalPackageConfig.ResolveTrustedTemplatePublishers(_configPath);

        return InstallFromRemoteRegistry(
            packageId: packageId,
            exactVersion: exactVersion,
            registryUrl: registryUrl,
            apiKey: apiKey,
            trustedPublishers: trustedPublishers,
            allowDowngrade: exactVersion is not null);
    }

    public InstalledTemplatePackageRecord Uninstall(string packageId) => Store.Uninstall(packageId);

    public IReadOnlyList<(string PackageId, bool Success, string Message)> Update(
        string? packageId = null,
        string? apiKeyOverride = null)
    {
        var (registry, warning) = Store.TryLoadRegistry();
        if (!string.IsNullOrEmpty(warning))
        {
            throw new TemplateException(warning);
        }

        var targets = string.IsNullOrWhiteSpace(packageId)
            ? registry.Packages.ToList()
            : [.. registry.Packages.Where(p => p.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase))];

        if (!string.IsNullOrWhiteSpace(packageId) && targets.Count == 0)
        {
            throw new TemplateException($"未找到已安装的模板包 '{packageId}'。");
        }

        if (targets.Count == 0)
        {
            return [];
        }

        var trustedPublishers = GlobalPackageConfig.ResolveTrustedTemplatePublishers(_configPath);
        var results = new List<(string PackageId, bool Success, string Message)>();

        foreach (var pkg in targets)
        {
            if (string.Equals(pkg.SourceType, "local", StringComparison.OrdinalIgnoreCase))
            {
                results.Add((pkg.PackageId, false,
                    $"本地源模板包 '{pkg.PackageId}@{pkg.Version}' 不支持自动 update，请使用 'old8lang new install \"{pkg.Source}\"' 重新安装。"));
                continue;
            }

            var originUrl = pkg.Source;
            var apiKey = GlobalPackageConfig.ResolveApiKeyForRegistry(originUrl, apiKeyOverride, _configPath);
            try
            {
                var latestVersion = ResolveLatestStableTemplateVersion(pkg.PackageId, originUrl, apiKey);
                if (latestVersion is null)
                {
                    results.Add((pkg.PackageId, false,
                        $"更新 '{pkg.PackageId}' 失败（已保留版本 {pkg.Version}）: 原始远程源 '{GlobalPackageConfig.SanitizeRegistryUrl(originUrl)}' 未找到可用稳定版本。"));
                    continue;
                }

                if (TemplateValidator.CompareStrictSemVer(latestVersion, pkg.Version) <= 0)
                {
                    results.Add((pkg.PackageId, true,
                        $"模板包 '{pkg.PackageId}@{pkg.Version}' 已是最新稳定版本。"));
                    continue;
                }

                var updated = InstallFromRemoteRegistry(
                    packageId: pkg.PackageId,
                    exactVersion: latestVersion,
                    registryUrl: originUrl,
                    apiKey: apiKey,
                    trustedPublishers: trustedPublishers,
                    allowDowngrade: false);

                results.Add((pkg.PackageId, true,
                    $"已将远程模板包 '{updated.PackageId}' 从 {pkg.Version} 更新为 {updated.Version}。"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or HttpRequestException or TemplateException or OperationCanceledException or TimeoutException)
            {
                var safeMsg = GlobalPackageConfig.RedactSecrets(ex.Message, apiKey, originUrl);
                results.Add((pkg.PackageId, false,
                    $"更新 '{pkg.PackageId}' 失败（已保留版本 {pkg.Version}）: {safeMsg}"));
            }
        }

        return results;
    }

    private TemplateInstallResult InstallFromRemoteRegistry(
        string packageId,
        string? exactVersion,
        string registryUrl,
        string? apiKey,
        IReadOnlyList<string> trustedPublishers,
        bool allowDowngrade)
    {
        var sanitizedUrl = GlobalPackageConfig.SanitizeRegistryUrl(registryUrl);
        var catalog = CreateCatalog();
        string? tempArchivePath = null;

        try
        {
            using var remoteSource = _remoteSourceFactory(sanitizedUrl, apiKey);

            // 1. 解析目标版本（无版本安装仅选最新稳定三段版本）
            var targetVersion = exactVersion;
            if (string.IsNullOrWhiteSpace(targetVersion))
            {
                targetVersion = ResolveLatestStableTemplateVersion(remoteSource, packageId, sanitizedUrl);
                if (targetVersion is null)
                {
                    ThrowTemplateNotFoundOrWrongType(remoteSource, packageId, null, sanitizedUrl);
                }
            }

            // 2. 获取元数据并检查类型隔离
            var metadata = remoteSource
                .GetPackageMetadataAsync(packageId, targetVersion!, PackageTypes.Template)
                .GetAwaiter()
                .GetResult();

            if (metadata is null)
            {
                ThrowTemplateNotFoundOrWrongType(remoteSource, packageId, targetVersion, sanitizedUrl);
            }

            // 3. 解包前获取签名文件
            var signature = remoteSource
                .GetPackageSignatureAsync(packageId, targetVersion!)
                .GetAwaiter()
                .GetResult();

            // 4. 隔离下载原始归档字节（位于 templates/staging/downloads，与普通 packages/ 缓存隔离）
            var downloadsDir = Path.Combine(Store.StagingDirectory, "downloads");
            Directory.CreateDirectory(downloadsDir);
            tempArchivePath = Path.Combine(
                downloadsDir,
                $"{packageId.ToLowerInvariant()}-{targetVersion}-{Guid.NewGuid():N}.o8pkg");

            var downloadResult = remoteSource
                .DownloadPackageToFileAsync(
                    packageId,
                    targetVersion!,
                    tempArchivePath,
                    maxBytes: TemplateStore.MaxTotalPackageBytes)
                .GetAwaiter()
                .GetResult();

            // 5. 交由 TemplateStore 完成完整性/签名/信任/受限解包/短名冲突与原子提交
            var declaredType = !string.IsNullOrWhiteSpace(downloadResult.HeaderPackageType)
                ? downloadResult.HeaderPackageType
                : metadata!.PackageType;
            var expectedChecksum = !string.IsNullOrWhiteSpace(metadata!.Checksum)
                ? metadata.Checksum
                : downloadResult.HeaderChecksum;

            return Store.InstallRemoteArchive(
                new RemoteTemplateArchiveInstallRequest
                {
                    ExpectedPackageId = packageId,
                    ExpectedVersion = targetVersion!,
                    ArchiveFilePath = tempArchivePath,
                    SourceUrl = sanitizedUrl,
                    DeclaredPackageType = declaredType,
                    ExpectedChecksum = expectedChecksum,
                    Signature = signature,
                    TrustedThumbprints = trustedPublishers,
                    AllowCertificateChainTrust = true,
                    AllowDowngrade = allowDowngrade
                },
                catalog.BuiltInShortNames);
        }
        catch (TemplateException)
        {
            throw;
        }
        catch (PackageSourceNetworkException ex) when (ex.StatusCode is 401 or 403)
        {
            throw new TemplateException(
                $"访问远程模板源 '{sanitizedUrl}' 身份认证失败（HTTP {ex.StatusCode}），请检查 API Key 配置（--api-key 或 OLD8LANG_API_KEY）。",
                ex);
        }
        catch (PackageSourceNetworkException ex)
        {
            var safeMsg = GlobalPackageConfig.RedactSecrets(ex.Message, apiKey);
            throw new TemplateException($"无法从远程模板源 '{sanitizedUrl}' 获取模板包 '{packageId}': {safeMsg}", ex);
        }
        catch (PackageNotFoundException ex)
        {
            throw new TemplateException($"在远程模板源 '{sanitizedUrl}' 中未找到模板包 '{packageId}'。", ex);
        }
        catch (PackageManagerException ex)
        {
            var safeMsg = GlobalPackageConfig.RedactSecrets(ex.Message, apiKey);
            throw new TemplateException($"远程模板包 '{packageId}' 下载或校验失败: {safeMsg}", ex);
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempArchivePath) && File.Exists(tempArchivePath))
            {
                try { File.Delete(tempArchivePath); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            }
        }
    }

    private string? ResolveLatestStableTemplateVersion(string packageId, string registryUrl, string? apiKey)
    {
        var sanitizedUrl = GlobalPackageConfig.SanitizeRegistryUrl(registryUrl);
        using var remoteSource = _remoteSourceFactory(sanitizedUrl, apiKey);
        return ResolveLatestStableTemplateVersion(remoteSource, packageId, sanitizedUrl);
    }

    private static string? ResolveLatestStableTemplateVersion(
        RemotePackageSource remoteSource,
        string packageId,
        string sanitizedUrl)
    {
        var versions = remoteSource
            .GetPackageVersionsAsync(packageId, includePrerelease: false, packageType: PackageTypes.Template)
            .GetAwaiter()
            .GetResult();

        var validStableVersions = new List<string>();
        foreach (var v in versions)
        {
            try
            {
                TemplateValidator.ValidateStrictSemVer(v, sanitizedUrl);
                validStableVersions.Add(v);
            }
            catch (TemplateException)
            {
                // 跳过非三段稳定版（如预发布版）
            }
        }

        if (validStableVersions.Count == 0)
        {
            return null;
        }

        validStableVersions.Sort(TemplateValidator.CompareStrictSemVer);
        return validStableVersions[^1];
    }

    private static void ThrowTemplateNotFoundOrWrongType(
        RemotePackageSource remoteSource,
        string packageId,
        string? version,
        string sanitizedUrl)
    {
        // 检查该包是否作为普通代码库存在于仓库中，以给出明确的类型隔离提示
        try
        {
            if (!string.IsNullOrWhiteSpace(version))
            {
                var anyMeta = remoteSource.GetPackageMetadataAsync(packageId, version, packageType: null).GetAwaiter().GetResult();
                if (anyMeta is not null &&
                    !string.Equals(PackageTypes.Normalize(anyMeta.PackageType), PackageTypes.Template,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new TemplateException(
                        $"包 '{packageId}@{version}' 是普通代码库（packageType={anyMeta.PackageType}），不能作为项目模板安装；如需作为项目依赖请使用 'old8lang install {packageId}@{version}'。");
                }
            }
            else
            {
                var libVersions = remoteSource
                    .GetPackageVersionsAsync(packageId, includePrerelease: false, packageType: PackageTypes.Library)
                    .GetAwaiter()
                    .GetResult();
                if (libVersions.Any())
                {
                    throw new TemplateException(
                        $"包 '{packageId}' 是普通代码库（packageType=library），不能作为项目模板安装；如需作为项目依赖请使用 'old8lang install {packageId}'。");
                }
            }
        }
        catch (TemplateException)
        {
            throw;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or HttpRequestException or TemplateException or OperationCanceledException or TimeoutException)
        {
            // 忽略补充探测异常，回退标准未找到提示
        }

        var targetDisplay = string.IsNullOrWhiteSpace(version) ? packageId : $"{packageId}@{version}";
        throw new TemplateException($"在远程模板源 '{sanitizedUrl}' 中未找到模板包 '{targetDisplay}'。");
    }

    private static string ResolveLocalPath(string specifier, string workingDirectory)
    {
        var expanded = specifier;
        if (expanded.StartsWith("~/", StringComparison.Ordinal) || expanded == "~")
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            expanded = expanded == "~" ? home : Path.Combine(home, expanded[2..]);
        }

        return Path.GetFullPath(Path.IsPathRooted(expanded)
            ? expanded
            : Path.Combine(workingDirectory, expanded));
    }
}
