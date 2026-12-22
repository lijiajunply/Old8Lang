using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Old8Lang.PackageManager.Core.Models;
using Old8Lang.PackageManager.Core.Services;

namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 已安装模板包索引记录
/// </summary>
public sealed record InstalledTemplatePackageRecord
{
    [JsonPropertyName("packageId")]
    public required string PackageId { get; init; }

    [JsonPropertyName("version")]
    public required string Version { get; init; }

    [JsonPropertyName("sourceType")]
    public required string SourceType { get; init; }

    [JsonPropertyName("source")]
    public required string Source { get; init; }

    [JsonPropertyName("sha256")]
    public required string Sha256 { get; init; }

    [JsonPropertyName("shortNames")]
    public required List<string> ShortNames { get; init; }

    [JsonPropertyName("installedAt")]
    public DateTime InstalledAt { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// 用户模板索引文件（~/.old8lang/templates/registry.json）
/// </summary>
public sealed class TemplateRegistryDocument
{
    public const int SupportedSchemaVersion = 1;

    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = SupportedSchemaVersion;

    [JsonPropertyName("packages")]
    public List<InstalledTemplatePackageRecord> Packages { get; set; } = [];
}

/// <summary>
/// 模板包安装结果
/// </summary>
public sealed record TemplateInstallResult
{
    public required string PackageId { get; init; }
    public required string Version { get; init; }
    public required IReadOnlyList<string> ShortNames { get; init; }
    public bool AlreadyInstalled { get; init; }
    public string? UpgradedFromVersion { get; init; }
    public bool IsDowngrade { get; init; }
}

/// <summary>
/// 远程模板包归档安装请求（下载到隔离文件后由 TemplateStore 在激活前统一校验并受限解包）
/// </summary>
public sealed record RemoteTemplateArchiveInstallRequest
{
    public required string ExpectedPackageId { get; init; }
    public required string ExpectedVersion { get; init; }
    public required string ArchiveFilePath { get; init; }
    public required string SourceUrl { get; init; }
    public string? DeclaredPackageType { get; init; }
    public string? ExpectedChecksum { get; init; }
    public PackageSignature? Signature { get; init; }
    public IReadOnlyCollection<string> TrustedThumbprints { get; init; } = [];
    public bool AllowCertificateChainTrust { get; init; } = true;
    public bool AllowDowngrade { get; init; }
}

/// <summary>
/// 用户级模板快照存储与索引管理
/// </summary>
public sealed class TemplateStore
{
    public const string StoreHomeEnvVar = "OLD8LANG_TEMPLATES_HOME";
    public const int MaxFilesPerPackage = 1000;
    public const long MaxSingleFileBytes = 5L * 1024 * 1024;
    public const long MaxTotalPackageBytes = 25L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string RootDirectory { get; }
    public string RegistryFilePath => Path.Combine(RootDirectory, "registry.json");
    public string PackagesDirectory => Path.Combine(RootDirectory, "packages");
    public string StagingDirectory => Path.Combine(RootDirectory, "staging");
    public string LockFilePath => Path.Combine(RootDirectory, "store.lock");

    public TemplateStore(string? rootDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(rootDirectory))
        {
            RootDirectory = Path.GetFullPath(rootDirectory);
        }
        else
        {
            var envHome = Environment.GetEnvironmentVariable(StoreHomeEnvVar);
            if (!string.IsNullOrWhiteSpace(envHome))
            {
                RootDirectory = Path.GetFullPath(envHome);
            }
            else
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                RootDirectory = Path.Combine(home, ".old8lang", "templates");
            }
        }
    }

    /// <summary>
    /// 加载当前活动索引；若索引损坏则保留原件并返回警告，不影响内置模板使用
    /// </summary>
    public (TemplateRegistryDocument Registry, string? Warning) TryLoadRegistry()
    {
        if (!File.Exists(RegistryFilePath))
        {
            return (new TemplateRegistryDocument(), null);
        }

        try
        {
            var json = File.ReadAllText(RegistryFilePath);
            var doc = JsonSerializer.Deserialize<TemplateRegistryDocument>(json, JsonOptions);
            if (doc is null)
            {
                return (new TemplateRegistryDocument(), $"模板索引文件 '{RegistryFilePath}' 内容为空，已保留原件并仅加载内置模板。");
            }

            if (doc.SchemaVersion != TemplateRegistryDocument.SupportedSchemaVersion)
            {
                return (new TemplateRegistryDocument(),
                    $"模板索引版本 {doc.SchemaVersion} 高于当前 CLI 支持版本 {TemplateRegistryDocument.SupportedSchemaVersion}，已保留原件并仅加载内置模板。");
            }

            doc.Packages ??= [];
            return (doc, null);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return (new TemplateRegistryDocument(),
                $"模板索引文件 '{RegistryFilePath}' 已损坏（{ex.Message}），已保留原件，请检查或重新安装模板包。");
        }
    }

    /// <summary>
    /// 列出所有已安装且快照完好的用户模板条目
    /// </summary>
    public (IReadOnlyList<TemplateEntry> Entries, IReadOnlyList<string> Warnings) LoadInstalledTemplates()
    {
        var warnings = new List<string>();
        var (registry, warning) = TryLoadRegistry();
        if (!string.IsNullOrEmpty(warning))
        {
            warnings.Add(warning);
            return ([], warnings);
        }

        var entries = new List<TemplateEntry>();
        foreach (var pkg in registry.Packages)
        {
            var snapshotDir = GetPackageSnapshotDirectory(pkg.PackageId, pkg.Version);
            var manifestPath = Path.Combine(snapshotDir, "o8templates.json");
            if (!File.Exists(manifestPath))
            {
                warnings.Add($"已安装模板包 '{pkg.PackageId}@{pkg.Version}' 快照缺失，请重新安装。");
                continue;
            }

            try
            {
                var manifestJson = File.ReadAllText(manifestPath);
                var manifest = TemplateValidator.ParseAndValidatePackageManifest(manifestJson, manifestPath);
                var sourceKind = pkg.SourceType switch
                {
                    "remote" => TemplateSourceKind.Remote,
                    _ => TemplateSourceKind.LocalDirectory
                };

                foreach (var templateRelDir in manifest.Templates)
                {
                    var templateDir = Path.Combine(snapshotDir, templateRelDir.Replace('/', Path.DirectorySeparatorChar));
                    var descriptorPath = Path.Combine(templateDir, "o8template.json");
                    var contentDir = Path.Combine(templateDir, "content");
                    var provider = new DirectoryTemplateContentProvider(contentDir);
                    var descriptor = TemplateValidator.ParseAndValidateDescriptor(
                        File.ReadAllText(descriptorPath),
                        provider,
                        descriptorPath);

                    entries.Add(new TemplateEntry
                    {
                        Descriptor = descriptor,
                        SourceKind = sourceKind,
                        PackageId = pkg.PackageId,
                        Version = pkg.Version,
                        SourceLocation = pkg.Source,
                        ContentProvider = provider
                    });
                }
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                warnings.Add($"加载模板包 '{pkg.PackageId}@{pkg.Version}' 失败: {ex.Message}");
            }
        }

        return (entries, warnings);
    }

    /// <summary>
    /// 从本地目录安装模板包（快照复制、整包校验、短名冲突检测、锁与原子索引切换）
    /// </summary>
    public TemplateInstallResult InstallLocalDirectory(
        string sourceDirectory,
        IReadOnlySet<string> builtInShortNames)
    {
        var fullSourceDir = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(fullSourceDir))
        {
            throw new TemplateException($"本地模板目录不存在: '{sourceDirectory}'。");
        }

        if (TemplateValidator.IsSymlinkOrReparsePoint(fullSourceDir))
        {
            throw new TemplateException($"本地模板目录禁止为符号链接: '{sourceDirectory}'。");
        }

        var manifestPath = Path.Combine(fullSourceDir, "o8templates.json");
        if (!File.Exists(manifestPath))
        {
            throw new TemplateException($"目录 '{sourceDirectory}' 中缺少模板包清单文件 'o8templates.json'。");
        }

        var manifest = TemplateValidator.ParseAndValidatePackageManifest(
            File.ReadAllText(manifestPath),
            manifestPath);

        // 1. 枚举并检查全部文件（禁止符号链接、校验上限、跨平台重名）
        var filesToCopy = EnumerateAndValidatePackageFiles(fullSourceDir);

        // 2. 校验包内每一个模板（任一无效则整包拒绝）
        var packageShortNames = new List<string>();
        var packageShortNameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var templateRelDir in manifest.Templates)
        {
            var templateDir = Path.Combine(fullSourceDir, templateRelDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(templateDir))
            {
                throw new TemplateException($"模板包 '{manifest.PackageId}': 声明的模板目录不存在: '{templateRelDir}'。");
            }

            var descriptorPath = Path.Combine(templateDir, "o8template.json");
            if (!File.Exists(descriptorPath))
            {
                throw new TemplateException($"模板包 '{manifest.PackageId}': 目录 '{templateRelDir}' 缺少 'o8template.json'。");
            }

            var contentDir = Path.Combine(templateDir, "content");
            if (!Directory.Exists(contentDir))
            {
                throw new TemplateException($"模板包 '{manifest.PackageId}': 目录 '{templateRelDir}' 缺少 'content/' 目录。");
            }

            var provider = new DirectoryTemplateContentProvider(contentDir);
            var descriptor = TemplateValidator.ParseAndValidateDescriptor(
                File.ReadAllText(descriptorPath),
                provider,
                $"{manifest.PackageId}/{templateRelDir}/o8template.json");

            if (builtInShortNames.Contains(descriptor.ShortName))
            {
                throw new TemplateException(
                    $"模板短名 '{descriptor.ShortName}' 与内置模板重名，整包 '{manifest.PackageId}' 已拒绝安装。");
            }

            if (!packageShortNameSet.Add(descriptor.ShortName))
            {
                throw new TemplateException(
                    $"模板包 '{manifest.PackageId}' 内部存在重复的模板短名 '{descriptor.ShortName}'。");
            }

            packageShortNames.Add(descriptor.ShortName);
        }

        var sha256 = ComputePackageSha256(fullSourceDir, filesToCopy);

        // 3. 持写锁校验活动索引、写入暂存快照并原子提交
        Directory.CreateDirectory(RootDirectory);
        using var storeLock = AcquireWriteLock();

        var registry = LoadRegistryStrictForWrite();
        var existingPkg = registry.Packages.FirstOrDefault(p =>
            p.PackageId.Equals(manifest.PackageId, StringComparison.OrdinalIgnoreCase));

        // 幂等或同版本不同内容检查
        if (existingPkg is not null)
        {
            if (!string.Equals(existingPkg.SourceType, "local", StringComparison.OrdinalIgnoreCase))
            {
                throw new TemplateException(
                    $"模板包 '{manifest.PackageId}' 已从其他来源（{existingPkg.SourceType}）安装，请先执行 'old8lang new uninstall {manifest.PackageId}' 后再从本地安装。");
            }

            if (string.Equals(existingPkg.Version, manifest.Version, StringComparison.Ordinal))
            {
                var existingSnapshot = GetPackageSnapshotDirectory(existingPkg.PackageId, existingPkg.Version);
                if (string.Equals(existingPkg.Sha256, sha256, StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(existingSnapshot))
                {
                    return new TemplateInstallResult
                    {
                        PackageId = existingPkg.PackageId,
                        Version = existingPkg.Version,
                        ShortNames = existingPkg.ShortNames,
                        AlreadyInstalled = true
                    };
                }

                throw new TemplateException(
                    $"模板包 '{manifest.PackageId}@{manifest.Version}' 已存在但内容摘要不同，请提高版本号后重新安装。");
            }
        }

        // 检查与其他已安装包的短名冲突
        foreach (var other in registry.Packages)
        {
            if (other.PackageId.Equals(manifest.PackageId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var sn in packageShortNames)
            {
                if (other.ShortNames.Contains(sn, StringComparer.OrdinalIgnoreCase))
                {
                    throw new TemplateException(
                        $"模板短名 '{sn}' 与已安装模板包 '{other.PackageId}@{other.Version}' 冲突，整包 '{manifest.PackageId}' 已拒绝安装。");
                }
            }
        }

        // 4. 复制快照到 staging -> 提交到 packages/<id>/<version>
        Directory.CreateDirectory(StagingDirectory);
        var stagingDir = Path.Combine(StagingDirectory, $"{manifest.PackageId.ToLowerInvariant()}-{Guid.NewGuid():N}");
        var targetSnapshotDir = GetPackageSnapshotDirectory(manifest.PackageId, manifest.Version);
        var targetPkgParent = Path.GetDirectoryName(targetSnapshotDir)!;

        try
        {
            CopySnapshotFiles(fullSourceDir, stagingDir, filesToCopy);
            Directory.CreateDirectory(targetPkgParent);
            if (Directory.Exists(targetSnapshotDir))
            {
                Directory.Delete(targetSnapshotDir, recursive: true);
            }

            Directory.Move(stagingDir, targetSnapshotDir);

            // 更新索引
            string? oldVersion = existingPkg?.Version;
            if (existingPkg is not null)
            {
                registry.Packages.Remove(existingPkg);
            }

            registry.Packages.Add(new InstalledTemplatePackageRecord
            {
                PackageId = manifest.PackageId,
                Version = manifest.Version,
                SourceType = "local",
                Source = fullSourceDir,
                Sha256 = sha256,
                ShortNames = packageShortNames,
                InstalledAt = DateTime.UtcNow
            });

            SaveRegistryAtomic(registry);

            // 清理旧版本快照
            if (!string.IsNullOrEmpty(oldVersion) &&
                !string.Equals(oldVersion, manifest.Version, StringComparison.Ordinal))
            {
                TryDeleteDirectory(GetPackageSnapshotDirectory(manifest.PackageId, oldVersion));
            }

            return new TemplateInstallResult
            {
                PackageId = manifest.PackageId,
                Version = manifest.Version,
                ShortNames = packageShortNames,
                AlreadyInstalled = false,
                UpgradedFromVersion = oldVersion
            };
        }
        catch
        {
            TryDeleteDirectory(stagingDir);
            throw;
        }
    }

    /// <summary>
    /// 从已下载到隔离路径的远程模板包归档执行激活前校验、受限解包与原子提交
    /// </summary>
    public TemplateInstallResult InstallRemoteArchive(
        RemoteTemplateArchiveInstallRequest request,
        IReadOnlySet<string> builtInShortNames)
    {
        TemplateValidator.ValidatePackageId(request.ExpectedPackageId, "remote-template");
        TemplateValidator.ValidateStrictSemVer(request.ExpectedVersion, "remote-template");

        if (string.IsNullOrWhiteSpace(request.ArchiveFilePath) || !File.Exists(request.ArchiveFilePath))
        {
            throw new TemplateException($"远程模板归档文件不存在: '{request.ArchiveFilePath}'。");
        }

        // 1. 类型隔离检查（远程声明必须是 template）
        if (!string.IsNullOrWhiteSpace(request.DeclaredPackageType) &&
            !string.Equals(PackageTypes.Normalize(request.DeclaredPackageType), PackageTypes.Template,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new TemplateException(
                $"包 '{request.ExpectedPackageId}@{request.ExpectedVersion}' 的类型为 '{request.DeclaredPackageType}'，不是项目模板包（template），已拒绝作为模板安装。");
        }

        // 2. 完整性校验（比对下载原始字节的 SHA-256 与服务端声明的校验和）
        if (!string.IsNullOrWhiteSpace(request.ExpectedChecksum))
        {
            VerifyArchiveChecksum(request.ArchiveFilePath, request.ExpectedChecksum, request.ExpectedPackageId, request.ExpectedVersion);
        }

        // 3. 签名与发布者信任校验（解包前验证原始归档字节，不以包自带自签名证书本身作为信任依据）
        if (request.Signature is null)
        {
            throw new TemplateException(
                $"远程模板包 '{request.ExpectedPackageId}@{request.ExpectedVersion}' 缺少有效签名文件（.sig），已拒绝激活。");
        }

        var signatureService = new PackageSignatureService();
        var sigResult = signatureService.VerifySignatureWithTrustAsync(
            request.ArchiveFilePath,
            request.Signature,
            request.TrustedThumbprints,
            allowCertificateChainTrust: request.AllowCertificateChainTrust).GetAwaiter().GetResult();

        if (!sigResult.IsValid || !sigResult.IsTrusted)
        {
            throw new TemplateException(
                $"远程模板包 '{request.ExpectedPackageId}@{request.ExpectedVersion}' 签名或发布者信任校验失败: {sigResult.Message}");
        }

        // 4. 在隔离暂存目录执行受限解包（防 ZIP 炸弹、防路径遍历、防符号链接、防跨平台重名）
        Directory.CreateDirectory(StagingDirectory);
        var extractDir = Path.Combine(
            StagingDirectory,
            $"remote-extract-{request.ExpectedPackageId.ToLowerInvariant()}-{Guid.NewGuid():N}");

        try
        {
            ExtractRestrictedTemplateArchive(request.ArchiveFilePath, extractDir);

            // 5. 校验解包后的清单（必须含 o8templates.json 且不含根 o8package.json）
            var rootLibraryManifest = Path.Combine(extractDir, "o8package.json");
            if (File.Exists(rootLibraryManifest))
            {
                throw new TemplateException(
                    $"远程包 '{request.ExpectedPackageId}@{request.ExpectedVersion}' 包含普通项目配置 'o8package.json'，不允许作为模板包安装。");
            }

            var manifestPath = Path.Combine(extractDir, "o8templates.json");
            if (!File.Exists(manifestPath))
            {
                throw new TemplateException(
                    $"远程包 '{request.ExpectedPackageId}@{request.ExpectedVersion}' 缺少模板包清单 'o8templates.json'，不是合法的模板包。");
            }

            var manifest = TemplateValidator.ParseAndValidatePackageManifest(
                File.ReadAllText(manifestPath),
                manifestPath);

            // 外层包与内部 o8templates.json 的 ID 和版本必须一致
            if (!string.Equals(manifest.PackageId, request.ExpectedPackageId, StringComparison.OrdinalIgnoreCase))
            {
                throw new TemplateException(
                    $"远程模板包 ID 不一致：请求 '{request.ExpectedPackageId}'，但归档内 o8templates.json 声明为 '{manifest.PackageId}'。");
            }

            if (!string.Equals(manifest.Version, request.ExpectedVersion, StringComparison.Ordinal))
            {
                throw new TemplateException(
                    $"远程模板包版本不一致：请求 '{request.ExpectedVersion}'，但归档内 o8templates.json 声明为 '{manifest.Version}'。");
            }

            var filesToCopy = EnumerateAndValidatePackageFiles(extractDir);
            var packageShortNames = ValidateTemplatesInDirectory(extractDir, manifest, builtInShortNames);
            var sha256 = ComputePackageSha256(extractDir, filesToCopy);
            var sanitizedSource = GlobalPackageConfig.SanitizeRegistryUrl(request.SourceUrl);

            // 6. 持写锁校验索引并原子提交
            Directory.CreateDirectory(RootDirectory);
            using var storeLock = AcquireWriteLock();

            var registry = LoadRegistryStrictForWrite();
            var existingPkg = registry.Packages.FirstOrDefault(p =>
                p.PackageId.Equals(manifest.PackageId, StringComparison.OrdinalIgnoreCase));

            var isDowngrade = false;
            if (existingPkg is not null)
            {
                if (!string.Equals(existingPkg.SourceType, "remote", StringComparison.OrdinalIgnoreCase))
                {
                    throw new TemplateException(
                        $"模板包 '{manifest.PackageId}' 已从本地来源（{existingPkg.Source}）安装，请先执行 'old8lang new uninstall {manifest.PackageId}' 后再从远程仓库安装。");
                }

                var existingSanitized = GlobalPackageConfig.SanitizeRegistryUrl(existingPkg.Source);
                if (!string.Equals(existingSanitized, sanitizedSource, StringComparison.OrdinalIgnoreCase))
                {
                    throw new TemplateException(
                        $"模板包 '{manifest.PackageId}' 已绑定到其他远程源 '{existingSanitized}'，拒绝切换至 '{sanitizedSource}'。如需更换源，请先执行 'old8lang new uninstall {manifest.PackageId}'。");
                }

                if (string.Equals(existingPkg.Version, manifest.Version, StringComparison.Ordinal))
                {
                    var existingSnapshot = GetPackageSnapshotDirectory(existingPkg.PackageId, existingPkg.Version);
                    if (string.Equals(existingPkg.Sha256, sha256, StringComparison.OrdinalIgnoreCase) &&
                        Directory.Exists(existingSnapshot))
                    {
                        return new TemplateInstallResult
                        {
                            PackageId = existingPkg.PackageId,
                            Version = existingPkg.Version,
                            ShortNames = existingPkg.ShortNames,
                            AlreadyInstalled = true
                        };
                    }

                    throw new TemplateException(
                        $"模板包 '{manifest.PackageId}@{manifest.Version}' 已存在但内容摘要不同，已拒绝覆盖。");
                }

                var cmp = TemplateValidator.CompareStrictSemVer(manifest.Version, existingPkg.Version);
                if (cmp < 0)
                {
                    if (!request.AllowDowngrade)
                    {
                        throw new TemplateException(
                            $"模板包 '{manifest.PackageId}' 已安装更新版本 {existingPkg.Version}，无法自动降级到 {manifest.Version}；如需显式回退，请执行 'old8lang new install {manifest.PackageId}@{manifest.Version}'。");
                    }

                    isDowngrade = true;
                }
            }

            // 检查与其他已安装包的短名冲突
            foreach (var other in registry.Packages)
            {
                if (other.PackageId.Equals(manifest.PackageId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var sn in packageShortNames)
                {
                    if (other.ShortNames.Contains(sn, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new TemplateException(
                            $"模板短名 '{sn}' 与已安装模板包 '{other.PackageId}@{other.Version}' 冲突，整包 '{manifest.PackageId}' 已拒绝安装。");
                    }
                }
            }

            // 提交快照目录
            var targetSnapshotDir = GetPackageSnapshotDirectory(manifest.PackageId, manifest.Version);
            var targetPkgParent = Path.GetDirectoryName(targetSnapshotDir)!;
            Directory.CreateDirectory(targetPkgParent);
            if (Directory.Exists(targetSnapshotDir))
            {
                Directory.Delete(targetSnapshotDir, recursive: true);
            }

            Directory.Move(extractDir, targetSnapshotDir);

            string? oldVersion = existingPkg?.Version;
            if (existingPkg is not null)
            {
                registry.Packages.Remove(existingPkg);
            }

            registry.Packages.Add(new InstalledTemplatePackageRecord
            {
                PackageId = manifest.PackageId,
                Version = manifest.Version,
                SourceType = "remote",
                Source = sanitizedSource,
                Sha256 = sha256,
                ShortNames = packageShortNames,
                InstalledAt = DateTime.UtcNow
            });

            SaveRegistryAtomic(registry);

            if (!string.IsNullOrEmpty(oldVersion) &&
                !string.Equals(oldVersion, manifest.Version, StringComparison.Ordinal))
            {
                TryDeleteDirectory(GetPackageSnapshotDirectory(manifest.PackageId, oldVersion));
            }

            return new TemplateInstallResult
            {
                PackageId = manifest.PackageId,
                Version = manifest.Version,
                ShortNames = packageShortNames,
                AlreadyInstalled = false,
                UpgradedFromVersion = oldVersion,
                IsDowngrade = isDowngrade
            };
        }
        finally
        {
            TryDeleteDirectory(extractDir);
        }
    }

    private static List<string> ValidateTemplatesInDirectory(
        string packageRootDir,
        TemplatePackageManifest manifest,
        IReadOnlySet<string> builtInShortNames)
    {
        var packageShortNames = new List<string>();
        var packageShortNameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var templateRelDir in manifest.Templates)
        {
            var templateDir = Path.Combine(packageRootDir, templateRelDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(templateDir))
            {
                throw new TemplateException($"模板包 '{manifest.PackageId}': 声明的模板目录不存在: '{templateRelDir}'。");
            }

            var descriptorPath = Path.Combine(templateDir, "o8template.json");
            if (!File.Exists(descriptorPath))
            {
                throw new TemplateException($"模板包 '{manifest.PackageId}': 目录 '{templateRelDir}' 缺少 'o8template.json'。");
            }

            var contentDir = Path.Combine(templateDir, "content");
            if (!Directory.Exists(contentDir))
            {
                throw new TemplateException($"模板包 '{manifest.PackageId}': 目录 '{templateRelDir}' 缺少 'content/' 目录。");
            }

            var provider = new DirectoryTemplateContentProvider(contentDir);
            var descriptor = TemplateValidator.ParseAndValidateDescriptor(
                File.ReadAllText(descriptorPath),
                provider,
                $"{manifest.PackageId}/{templateRelDir}/o8template.json");

            if (builtInShortNames.Contains(descriptor.ShortName))
            {
                throw new TemplateException(
                    $"模板短名 '{descriptor.ShortName}' 与内置模板重名，整包 '{manifest.PackageId}' 已拒绝安装。");
            }

            if (!packageShortNameSet.Add(descriptor.ShortName))
            {
                throw new TemplateException(
                    $"模板包 '{manifest.PackageId}' 内部存在重复的模板短名 '{descriptor.ShortName}'。");
            }

            packageShortNames.Add(descriptor.ShortName);
        }

        return packageShortNames;
    }

    private static void VerifyArchiveChecksum(
        string archiveFilePath,
        string expectedChecksum,
        string packageId,
        string version)
    {
        using var stream = File.OpenRead(archiveFilePath);
        var hashBytes = SHA256.HashData(stream);
        var actualHex = Convert.ToHexString(hashBytes).ToLowerInvariant();
        var actualBase64 = Convert.ToBase64String(hashBytes);
        var trimmed = expectedChecksum.Trim();

        var matches = string.Equals(trimmed, actualHex, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(trimmed, actualBase64, StringComparison.Ordinal);

        if (!matches)
        {
            throw new TemplateException(
                $"远程模板包 '{packageId}@{version}' 完整性校验失败：下载内容 SHA-256 与仓库声明摘要不匹配。");
        }
    }

    private static void ExtractRestrictedTemplateArchive(string archiveFilePath, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);
        var fullDestDir = Path.GetFullPath(destinationDirectory);

        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(archiveFilePath);
        }
        catch (InvalidDataException ex)
        {
            throw new TemplateException($"远程模板归档损坏或不是有效的 ZIP 格式: {ex.Message}", ex);
        }

        using (archive)
        {
            var fileCount = 0;
            long totalExtractedBytes = 0;
            var crossPlatformKeys = new HashSet<string>(StringComparer.Ordinal);
            var buffer = new byte[81920];

            foreach (var entry in archive.Entries)
            {
                // 跳过目录条目，但仍检查路径与符号链接属性
                var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
                if (unixMode == 0xA000) // S_IFLNK
                {
                    throw new TemplateException($"远程模板归档禁止包含符号链接条目: '{entry.FullName}'。");
                }

                if (string.IsNullOrEmpty(entry.Name) &&
                    (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')))
                {
                    continue;
                }

                var normalizedRel = entry.FullName.Replace('\\', '/');
                if (normalizedRel.StartsWith("./", StringComparison.Ordinal))
                {
                    normalizedRel = normalizedRel[2..];
                }

                TemplateValidator.ValidateRelativePath(normalizedRel, "remote-template-archive");

                var normKey = TemplateValidator.NormalizeCrossPlatformKey(normalizedRel);
                if (!crossPlatformKeys.Add(normKey))
                {
                    throw new TemplateException($"远程模板归档内存在跨平台大小写/Unicode 重名文件: '{normalizedRel}'。");
                }

                fileCount++;
                if (fileCount > MaxFilesPerPackage)
                {
                    throw new TemplateException($"远程模板归档文件数量超过上限 {MaxFilesPerPackage}。");
                }

                if (entry.Length > MaxSingleFileBytes)
                {
                    throw new TemplateException(
                        $"远程模板归档文件 '{normalizedRel}' 声明大小超过单文件上限 {MaxSingleFileBytes / (1024 * 1024)} MiB。");
                }

                var destFilePath = Path.GetFullPath(Path.Combine(fullDestDir, normalizedRel.Replace('/', Path.DirectorySeparatorChar)));
                if (!destFilePath.StartsWith(fullDestDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new TemplateException($"远程模板归档包含越界路径条目: '{entry.FullName}'。");
                }

                var destParent = Path.GetDirectoryName(destFilePath);
                if (!string.IsNullOrEmpty(destParent))
                {
                    Directory.CreateDirectory(destParent);
                }

                // 实时计数写入，防范伪造 entry.Length 的 ZIP 炸弹
                long entryWritten = 0;
                using var entryStream = entry.Open();
                using var outStream = new FileStream(destFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                int bytesRead;
                while ((bytesRead = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    entryWritten += bytesRead;
                    if (entryWritten > MaxSingleFileBytes)
                    {
                        throw new TemplateException(
                            $"远程模板归档文件 '{normalizedRel}' 实际解压大小超过单文件上限 {MaxSingleFileBytes / (1024 * 1024)} MiB。");
                    }

                    totalExtractedBytes += bytesRead;
                    if (totalExtractedBytes > MaxTotalPackageBytes)
                    {
                        throw new TemplateException(
                            $"远程模板归档解压总大小超过上限 {MaxTotalPackageBytes / (1024 * 1024)} MiB。");
                    }

                    outStream.Write(buffer, 0, bytesRead);
                }
            }
        }
    }

    /// <summary>
    /// 按包 ID 卸载用户安装的模板包
    /// </summary>
    public InstalledTemplatePackageRecord Uninstall(string packageId)
    {
        if (string.IsNullOrWhiteSpace(packageId))
        {
            throw new TemplateException("请提供要卸载的模板包 ID。");
        }

        if (packageId.Equals("Old8Lang.Templates.BuiltIn", StringComparison.OrdinalIgnoreCase))
        {
            throw new TemplateException("内置模板不可卸载。");
        }

        Directory.CreateDirectory(RootDirectory);
        using var storeLock = AcquireWriteLock();

        var registry = LoadRegistryStrictForWrite();
        var record = registry.Packages.FirstOrDefault(p =>
            p.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase));

        if (record is null)
        {
            throw new TemplateException($"未找到已安装的模板包 '{packageId}'。使用 'old8lang new list' 查看已安装模板。");
        }

        registry.Packages.Remove(record);
        SaveRegistryAtomic(registry);

        TryDeleteDirectory(Path.Combine(PackagesDirectory, record.PackageId.ToLowerInvariant()));
        return record;
    }

    public string GetPackageSnapshotDirectory(string packageId, string version) =>
        Path.Combine(PackagesDirectory, packageId.ToLowerInvariant(), version);

    private TemplateRegistryDocument LoadRegistryStrictForWrite()
    {
        if (!File.Exists(RegistryFilePath))
        {
            return new TemplateRegistryDocument();
        }

        var (registry, warning) = TryLoadRegistry();
        if (!string.IsNullOrEmpty(warning))
        {
            throw new TemplateException(warning);
        }

        return registry;
    }

    private void SaveRegistryAtomic(TemplateRegistryDocument registry)
    {
        Directory.CreateDirectory(RootDirectory);
        var tempFile = Path.Combine(RootDirectory, $"registry.{Guid.NewGuid():N}.tmp");
        try
        {
            var json = JsonSerializer.Serialize(registry, JsonOptions) + "\n";
            File.WriteAllText(tempFile, json, new UTF8Encoding(false));
            File.Move(tempFile, RegistryFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                try { File.Delete(tempFile); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            }
        }
    }

    private FileStream AcquireWriteLock()
    {
        Directory.CreateDirectory(RootDirectory);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            try
            {
                return new FileStream(LockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(50);
            }
            catch (IOException ex)
            {
                throw new TemplateException($"无法获取模板仓库写锁 '{LockFilePath}'（可能有其他进程正在操作）: {ex.Message}", ex);
            }
        }
    }

    private static List<string> EnumerateAndValidatePackageFiles(string rootDir)
    {
        var files = new List<string>();
        var crossPlatformKeys = new HashSet<string>(StringComparer.Ordinal);
        long totalBytes = 0;

        var pendingDirs = new Queue<string>();
        pendingDirs.Enqueue(rootDir);

        while (pendingDirs.Count > 0)
        {
            var currentDir = pendingDirs.Dequeue();
            foreach (var subDir in Directory.EnumerateDirectories(currentDir))
            {
                if (TemplateValidator.IsSymlinkOrReparsePoint(subDir))
                {
                    var rel = Path.GetRelativePath(rootDir, subDir);
                    throw new TemplateException($"模板包禁止包含符号链接目录: '{rel}'。");
                }
                pendingDirs.Enqueue(subDir);
            }

            foreach (var filePath in Directory.EnumerateFiles(currentDir))
            {
                if (TemplateValidator.IsSymlinkOrReparsePoint(filePath))
                {
                    var rel = Path.GetRelativePath(rootDir, filePath);
                    throw new TemplateException($"模板包禁止包含符号链接文件: '{rel}'。");
                }

                var relPath = Path.GetRelativePath(rootDir, filePath).Replace('\\', '/');
                TemplateValidator.ValidateRelativePath(relPath, "template-package");

                var normKey = TemplateValidator.NormalizeCrossPlatformKey(relPath);
                if (!crossPlatformKeys.Add(normKey))
                {
                    throw new TemplateException($"模板包内存在跨平台大小写/Unicode 重名文件: '{relPath}'。");
                }

                var fileInfo = new FileInfo(filePath);
                if (fileInfo.Length > MaxSingleFileBytes)
                {
                    throw new TemplateException(
                        $"模板包文件 '{relPath}' 大小（{fileInfo.Length} 字节）超过单文件上限 {MaxSingleFileBytes / (1024 * 1024)} MiB。");
                }

                totalBytes += fileInfo.Length;
                if (totalBytes > MaxTotalPackageBytes)
                {
                    throw new TemplateException(
                        $"模板包总大小超过上限 {MaxTotalPackageBytes / (1024 * 1024)} MiB。");
                }

                files.Add(relPath);
                if (files.Count > MaxFilesPerPackage)
                {
                    throw new TemplateException($"模板包文件数量超过上限 {MaxFilesPerPackage}。");
                }
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    private static string ComputePackageSha256(string rootDir, IReadOnlyList<string> sortedRelativeFiles)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var relPath in sortedRelativeFiles)
        {
            var pathBytes = Encoding.UTF8.GetBytes(relPath + "\n");
            sha.AppendData(pathBytes);
            var fullPath = Path.Combine(rootDir, relPath.Replace('/', Path.DirectorySeparatorChar));
            var contentBytes = File.ReadAllBytes(fullPath);
            sha.AppendData(contentBytes);
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    private static void CopySnapshotFiles(string sourceRoot, string stagingRoot, IReadOnlyList<string> relativeFiles)
    {
        Directory.CreateDirectory(stagingRoot);
        foreach (var relPath in relativeFiles)
        {
            var src = Path.Combine(sourceRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            var dst = Path.Combine(stagingRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
            var dstDir = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(dstDir))
            {
                Directory.CreateDirectory(dstDir);
            }

            File.Copy(src, dst, overwrite: false);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理异常
        }
    }
}
