using Old8Lang.App.Services;
using Old8Lang.PackageManager.Core.Interfaces;
using Old8Lang.PackageManager.Core.Models;
using Old8Lang.ProjectManagement;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.App.Commands;

/// <summary>
/// old8lang publish - 打包、签名并推送到 Old8Lang.PackageManager.Server
/// </summary>
public class PublishCommand : ICommand
{
    public string Name => "publish";
    public string Description => "打包、签名并发布包到 Old8Lang 包仓库";

    public string Help => @"
用法: old8lang publish [选项]

选项:
  -o, --output <目录>    本地产物输出目录（默认 ./dist）
  -r, --registry <地址>  指定目标 Old8Lang.PackageManager.Server 地址（覆盖默认/项目配置）
  -k, --api-key <密钥>   指定发布用 API 密钥（也可通过 OLD8LANG_API_KEY 或 registry set-key 设置）
  --local-only           仅本地打包和签名，不上传到远程包仓库
  --prerelease           标记为预发布版本
  -f, --force            覆盖已有本地产物时不提示确认
  -c, --cert <路径>      证书文件路径
  -p, --password <密码>  证书密码
  --auto-cert            自动生成自签名证书（仅用于开发/测试）
  --cert-name <名称>     自动生成证书时的主题名称
  --cert-email <邮箱>    自动生成证书时的电子邮件
  --no-sign              跳过签名步骤
  --skip-validation      跳过发布前验证
  -h, --help             显示帮助信息

发布流程:
  1. 读取项目配置（o8package.json）
  2. 验证包结构和元数据
  3. 打包为 .o8pkg 文件
  4. 签名包文件（可选）
  5. 上传到远程 Old8Lang.PackageManager.Server（除非指定 --local-only）

示例:
  # 打包、签名并推送到当前配置的包仓库
  old8lang publish -c my-cert.pfx -p mypassword

  # 推送到自建私有包仓库（不签名）
  old8lang publish --no-sign --registry http://localhost:5000 --api-key <KEY>

  # 仅本地打包签名，不上传
  old8lang publish --local-only --auto-cert --cert-name ""Dev Publisher""
";

    public int Execute(string[] args)
    {
        if (args.Contains("-h") || args.Contains("--help"))
        {
            ExecutionOutput.WriteLine(Help);
            return 0;
        }

        var outputDir = CommandHelper.GetOptionValue(args, "-o", "--output") ?? "dist";
        var registryOverride = CommandHelper.GetOptionValue(args, "-r", "--registry");
        var apiKeyOverride = CommandHelper.GetOptionValue(args, "-k", "--api-key");
        var localOnly = args.Contains("--local-only");
        var isPrerelease = args.Contains("--prerelease");
        var force = args.Contains("-f") || args.Contains("--force");
        var certPath = CommandHelper.GetOptionValue(args, "-c", "--cert");
        var password = CommandHelper.GetOptionValue(args, "-p", "--password");
        var autoCert = args.Contains("--auto-cert");
        var certName = CommandHelper.GetOptionValue(args, "--cert-name");
        var certEmail = CommandHelper.GetOptionValue(args, "--cert-email");
        var noSign = args.Contains("--no-sign");
        var skipValidation = args.Contains("--skip-validation");

        var totalSteps = localOnly ? 5 : 6;

        try
        {
            var currentDir = Directory.GetCurrentDirectory();
            var templateManifestPath = Path.Combine(currentDir, "o8templates.json");
            var isTemplatePackage = File.Exists(templateManifestPath) &&
                                    !File.Exists(Path.Combine(currentDir, "o8package.json"));

            string packageRoot;
            ProjectConfig? projectConfig = null;
            string? packageId;
            string packageVersion;
            string packageAuthor;
            string packageDescription;
            string packageLicense = string.Empty;
            string packageProjectUrl = string.Empty;
            List<string> packageTags;

            if (isTemplatePackage)
            {
                packageRoot = currentDir;
                var manifest = TemplateValidator.ParseAndValidatePackageManifest(
                    File.ReadAllText(templateManifestPath),
                    templateManifestPath);
                packageId = manifest.PackageId;
                packageVersion = manifest.Version;
                packageAuthor = manifest.Author;
                packageDescription = manifest.Description;
                packageTags = ["template"];
            }
            else
            {
                var foundRoot = CommandHelper.FindProjectRoot();
                if (foundRoot == null)
                {
                    CommandHelper.PrintError("错误: 未找到 Old8Lang 项目（o8package.json）或模板包清单（o8templates.json）");
                    CommandHelper.PrintInfo("请在项目根目录下运行此命令，或先运行 'old8lang init' 初始化项目");
                    return 1;
                }

                packageRoot = foundRoot;
                projectConfig = ProjectConfig.LoadFromDirectory(packageRoot);
                if (projectConfig == null)
                {
                    CommandHelper.PrintError("✗ 无法读取项目配置");
                    return 1;
                }

                packageId = null; // 与 pack 相同，由包元数据决定（见步骤 1）
                packageVersion = projectConfig.Version;
                packageAuthor = projectConfig.Author ?? string.Empty;
                packageDescription = projectConfig.Description ?? string.Empty;
                packageLicense = projectConfig.License ?? string.Empty;
                packageProjectUrl = projectConfig.ProjectUrl ?? string.Empty;
                packageTags = projectConfig.Tags ?? [];
            }

            ExecutionOutput.WriteLine("========================================");
            ExecutionOutput.WriteLine(isTemplatePackage ? "  Old8Lang 模板包发布" : "  Old8Lang 包发布");
            ExecutionOutput.WriteLine("========================================\n");

            CommandHelper.PrintInfo($"包根目录: {packageRoot}");

            // 1. 读取配置
            CommandHelper.PrintInfo($"\n[步骤 1/{totalSteps}] 读取包配置...");
            using var service = new PackageService(packageRoot, projectConfig, registryOverride, apiKeyOverride);
            packageId ??= service.ReadPackageMetadataAsync(packageRoot).GetAwaiter().GetResult()?.Id ?? string.Empty;

            ExecutionOutput.WriteLine($"  包名称: {packageId}");
            ExecutionOutput.WriteLine($"  包版本: {packageVersion}");
            ExecutionOutput.WriteLine($"  包类型: {(isTemplatePackage ? PackageTypes.Template : PackageTypes.Library)}");
            ExecutionOutput.WriteLine($"  作者: {packageAuthor}");
            if (!localOnly)
            {
                ExecutionOutput.WriteLine($"  目标仓库: {service.RegistryUrl}");
            }
            CommandHelper.PrintSuccess("✓ 配置读取完成");

            // 2. 验证包结构；没有包名时无法生成产物，不允许跳过
            if (!skipValidation || string.IsNullOrWhiteSpace(packageId))
            {
                CommandHelper.PrintInfo($"\n[步骤 2/{totalSteps}] 验证包结构...");
                var (isValid, message) = service.ValidatePackageStructureAsync(packageRoot).GetAwaiter().GetResult();

                if (!isValid)
                {
                    CommandHelper.PrintError($"✗ 包结构验证失败: {message}");
                    if (!string.IsNullOrWhiteSpace(packageId))
                    {
                        CommandHelper.PrintInfo("使用 --skip-validation 跳过验证（不推荐）");
                    }

                    return 1;
                }
                CommandHelper.PrintSuccess("✓ 包结构验证通过");
            }
            else
            {
                CommandHelper.PrintWarning($"\n[步骤 2/{totalSteps}] 跳过包结构验证");
            }

            // 3. 准备输出目录
            CommandHelper.PrintInfo($"\n[步骤 3/{totalSteps}] 准备输出目录...");
            var fullOutputDir = Path.GetFullPath(outputDir);
            if (!Directory.Exists(fullOutputDir))
            {
                Directory.CreateDirectory(fullOutputDir);
            }
            ExecutionOutput.WriteLine($"  输出目录: {fullOutputDir}");
            CommandHelper.PrintSuccess("✓ 输出目录准备完成");

            // 4. 打包
            CommandHelper.PrintInfo($"\n[步骤 4/{totalSteps}] 打包{(isTemplatePackage ? "模板包" : "项目")}...");
            var packageFileName = $"{packageId}.{packageVersion}.o8pkg";
            var packagePath = Path.GetFullPath(Path.Combine(fullOutputDir, packageFileName));
            var outputPrefix = Path.EndsInDirectorySeparator(fullOutputDir)
                ? fullOutputDir
                : fullOutputDir + Path.DirectorySeparatorChar;
            if (!packagePath.StartsWith(outputPrefix, StringComparison.Ordinal))
            {
                CommandHelper.PrintError($"✗ 包名无效: {packageId}（产物会写到输出目录之外）");
                return 1;
            }

            if (File.Exists(packagePath))
            {
                if (!force)
                {
                    ExecutionOutput.Write($"  包文件已存在: {packageFileName}\n  是否覆盖？(y/N): ");
                    var response = Console.ReadLine()?.Trim().ToLowerInvariant();
                    if (response is not "y" and not "yes")
                    {
                        CommandHelper.PrintInfo("已取消发布");
                        return 0;
                    }
                }
                File.Delete(packagePath);
            }

            service.PackAsync(packageRoot, packagePath).GetAwaiter().GetResult();
            var packageInfo = new FileInfo(packagePath);
            ExecutionOutput.WriteLine($"  包文件: {packageFileName}");
            ExecutionOutput.WriteLine($"  文件大小: {FormatFileSize(packageInfo.Length)}");
            CommandHelper.PrintSuccess("✓ 打包完成");

            // 5. 签名
            string? signaturePath = null;
            if (noSign)
            {
                CommandHelper.PrintWarning($"\n[步骤 5/{totalSteps}] 跳过签名（不推荐用于生产环境）");
            }
            else
            {
                CommandHelper.PrintInfo($"\n[步骤 5/{totalSteps}] 签名包文件...");

                var certificate = GetOrGenerateCertificate(
                    service,
                    autoCert,
                    certPath,
                    password,
                    certName,
                    certEmail,
                    packageId,
                    packageAuthor
                );

                if (certificate == null)
                {
                    return 1;
                }

                if (certificate.NotAfter < DateTime.UtcNow)
                {
                    CommandHelper.PrintWarning("⚠ 警告: 证书已过期！");
                    ExecutionOutput.Write("是否继续签名？(y/N): ");
                    var response = Console.ReadLine()?.Trim().ToLowerInvariant();
                    if (response is not "y" and not "yes")
                    {
                        CommandHelper.PrintInfo("已取消签名");
                        return 0;
                    }
                }

                var signature = service.SignPackageAsync(packagePath, certificate).GetAwaiter().GetResult();
                signaturePath = packagePath + ".sig";
                service.WriteSignatureAsync(signature, signaturePath).GetAwaiter().GetResult();

                ExecutionOutput.WriteLine($"  签名者: {signature.Signer.Name}");
                ExecutionOutput.WriteLine($"  签名时间: {signature.Timestamp:yyyy-MM-dd HH:mm:ss} UTC");
                ExecutionOutput.WriteLine($"  签名文件: {Path.GetFileName(signaturePath)}");
                CommandHelper.PrintSuccess("✓ 签名完成");
            }

            // 6. 上传到远程 Old8Lang.PackageManager.Server
            if (!localOnly)
            {
                CommandHelper.PrintInfo($"\n[步骤 6/{totalSteps}] 上传包到 {service.RegistryUrl}...");
                var publishOptions = new PackagePublishOptions
                {
                    Language = "old8lang",
                    PackageType = isTemplatePackage ? PackageTypes.Template : PackageTypes.Library,
                    Author = packageAuthor,
                    Description = packageDescription,
                    License = packageLicense,
                    ProjectUrl = packageProjectUrl,
                    Tags = packageTags,
                    IsPrerelease = isPrerelease || packageVersion.Contains('-'),
                    SignatureFilePath = signaturePath
                };

                var publishResult = service.PublishPackageAsync(packagePath, publishOptions).GetAwaiter().GetResult();
                if (!publishResult.Success)
                {
                    CommandHelper.PrintError($"✗ 上传失败 (HTTP {publishResult.StatusCode}): {publishResult.Message}");
                    if (publishResult.StatusCode is 401 or 403)
                    {
                        CommandHelper.PrintInfo("提示: 请检查 API Key 配置（old8lang registry set-key <KEY> 或传入 --api-key <KEY>）");
                    }
                    return 1;
                }

                ExecutionOutput.WriteLine($"  已发布包: {publishResult.PackageId}@{publishResult.Version}");
                if (!string.IsNullOrEmpty(publishResult.Checksum))
                {
                    ExecutionOutput.WriteLine($"  服务端校验和: {publishResult.Checksum}");
                }
                CommandHelper.PrintSuccess("✓ 上传发布完成");
            }

            ExecutionOutput.WriteLine("\n========================================");
            ExecutionOutput.WriteLine(localOnly ? "  本地打包完成！" : "  发布完成！");
            ExecutionOutput.WriteLine("========================================\n");
            ExecutionOutput.WriteLine("产物文件:");
            ExecutionOutput.WriteLine($"  📦 {packagePath}");
            if (signaturePath != null)
            {
                ExecutionOutput.WriteLine($"  ✍️  {signaturePath}");
            }

            if (!localOnly)
            {
                ExecutionOutput.WriteLine(isTemplatePackage
                    ? $"\n开发者现在可以通过以下命令安装模板包:"
                    : $"\n其他项目现在可以通过以下命令安装:");
                ExecutionOutput.WriteLine(isTemplatePackage
                    ? $"  old8lang new install {packageId}@{packageVersion}"
                    : $"  old8lang install {packageId}@{packageVersion}");
            }

            return 0;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            CommandHelper.PrintError($"\n发布失败: {ex.Message}");
#if DEBUG
            ExecutionOutput.WriteLine($"堆栈跟踪: {ex.StackTrace}");
#endif
            return 1;
        }
    }

    private System.Security.Cryptography.X509Certificates.X509Certificate2? GetOrGenerateCertificate(
        PackageService service,
        bool autoCert,
        string? certPath,
        string? password,
        string? certName,
        string? certEmail,
        string packageId,
        string packageAuthor)
    {
        if (autoCert)
        {
            CommandHelper.PrintInfo("  正在生成自签名证书...");

            var name = certName ?? (string.IsNullOrWhiteSpace(packageAuthor) ? "Old8Lang Package Publisher" : packageAuthor);
            var email = certEmail;

            var certificate = service.GenerateSelfSignedCertificate(name, email);
            ExecutionOutput.WriteLine($"  证书主题: {name}");
            CommandHelper.PrintSuccess("  ✓ 证书生成完成");

            ExecutionOutput.Write("\n  是否保存生成的证书以供将来使用？(Y/n): ");
            var response = Console.ReadLine()?.Trim().ToLowerInvariant();
            if (response is not "n" and not "no")
            {
                var defaultPath = $"{packageId}.publisher.pfx";
                ExecutionOutput.Write($"  保存路径（默认 {defaultPath}）: ");
                var savePath = Console.ReadLine()?.Trim();
                if (string.IsNullOrEmpty(savePath))
                {
                    savePath = defaultPath;
                }

                ExecutionOutput.Write("  证书密码（按回车跳过）: ");
                var savePassword = CommandHelper.ReadPassword();

                service.ExportCertificateAsync(certificate, savePath, savePassword).GetAwaiter().GetResult();
                CommandHelper.PrintSuccess($"  ✓ 证书已保存到: {savePath}");
                CommandHelper.PrintInfo($"  下次发布可使用: old8lang publish -c {savePath}");
            }

            return certificate;
        }

        if (!string.IsNullOrEmpty(certPath))
        {
            if (!File.Exists(certPath))
            {
                CommandHelper.PrintError($"  ✗ 证书文件不存在: {certPath}");
                return null;
            }

            if (string.IsNullOrEmpty(password) && certPath.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase))
            {
                ExecutionOutput.Write("  请输入证书密码（按回车跳过）: ");
                password = CommandHelper.ReadPassword();
            }

            CommandHelper.PrintInfo($"  正在加载证书: {certPath}");
            var certificate = service.LoadCertificateAsync(certPath, password).GetAwaiter().GetResult();
            ExecutionOutput.WriteLine($"  证书主题: {certificate.Subject}");
            CommandHelper.PrintSuccess("  ✓ 证书加载完成");
            return certificate;
        }

        CommandHelper.PrintError("  ✗ 错误: 必须指定证书文件（-c）或使用自动生成（--auto-cert）");
        CommandHelper.PrintInfo("  或者使用 --no-sign 跳过签名（不推荐）");
        ExecutionOutput.WriteLine("\n  使用 old8lang publish -h 查看帮助");
        return null;
    }

    private static string FormatFileSize(long bytes)
    {
        string[] sizes = ["B", "KB", "MB", "GB", "TB"];
        double len = bytes;
        int order = 0;

        while (len >= 1024 && order < sizes.Length - 1)
        {
            order++;
            len /= 1024;
        }

        return $"{len:0.##} {sizes[order]}";
    }
}
