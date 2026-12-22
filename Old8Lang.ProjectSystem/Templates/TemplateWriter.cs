namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 模板写入结果
/// </summary>
public sealed record TemplateWriteResult
{
    public required string TargetDirectory { get; init; }
    public required IReadOnlyList<string> CreatedFiles { get; init; }
    public required IReadOnlyList<string> SkippedExistingFiles { get; init; }
    public required IReadOnlyList<string> CreatedDirectories { get; init; }
}

/// <summary>
/// 模板事务写入器：新目录使用同文件系统暂存+移动，已有目录按独占创建并支持错误回滚
/// </summary>
public static class TemplateWriter
{
    public static TemplateWriteResult Write(TemplateGenerationPlan plan)
    {
        var targetDir = Path.GetFullPath(plan.TargetDirectory);
        ValidateTargetBeforeWrite(targetDir, plan);

        if (!Directory.Exists(targetDir))
        {
            return WriteNewDirectoryWithStaging(targetDir, plan);
        }

        return WriteIntoExistingDirectory(targetDir, plan);
    }

    private static void ValidateTargetBeforeWrite(string targetDir, TemplateGenerationPlan plan)
    {
        if (File.Exists(targetDir))
        {
            throw new TemplateException($"目标路径已存在且为文件: '{targetDir}'。");
        }

        EnsureNoSymlinkInExistingAncestors(targetDir);

        if (Directory.Exists(targetDir))
        {
            if (TemplateValidator.IsSymlinkOrReparsePoint(targetDir))
            {
                throw new TemplateException($"目标路径是符号链接，拒绝写入: '{targetDir}'。");
            }

            if (!plan.AllowExistingNonEmptyDirectory)
            {
                if (Directory.EnumerateFileSystemEntries(targetDir).Any())
                {
                    throw new TemplateException(
                        $"目标目录 '{targetDir}' 不为空。new 命令仅写入新目录或已有空目录，请指定空目录或新路径。");
                }
            }
        }
    }

    private static TemplateWriteResult WriteNewDirectoryWithStaging(string targetDir, TemplateGenerationPlan plan)
    {
        var parentDir = Path.GetDirectoryName(targetDir)
            ?? throw new TemplateException($"无法确定目标目录 '{targetDir}' 的父目录。");

        var createdParentDirs = CreateMissingParentDirectories(parentDir);
        var stagingDir = Path.Combine(parentDir, $".old8-template-stage-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(stagingDir);

            var createdDirs = new List<string>();
            foreach (var relDir in plan.Directories)
            {
                var fullDir = Path.Combine(stagingDir, relDir.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(fullDir);
                createdDirs.Add(relDir);
            }

            var createdFiles = new List<string>();
            foreach (var file in plan.Files)
            {
                var fullPath = Path.Combine(stagingDir, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                var fileDir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(fileDir))
                {
                    Directory.CreateDirectory(fileDir);
                }

                using var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                fs.Write(file.Content, 0, file.Content.Length);
                createdFiles.Add(file.RelativePath);
            }

            // 提交前复查冲突与符号链接
            EnsureNoSymlinkInExistingAncestors(targetDir);
            if (Directory.Exists(targetDir) || File.Exists(targetDir))
            {
                throw new TemplateException($"提交失败：目标路径 '{targetDir}' 已被占用。");
            }

            Directory.Move(stagingDir, targetDir);

            return new TemplateWriteResult
            {
                TargetDirectory = targetDir,
                CreatedFiles = createdFiles,
                SkippedExistingFiles = [],
                CreatedDirectories = createdDirs
            };
        }
        catch (Exception ex) when (ex is not TemplateException)
        {
            CleanupStagingAndEmptyParents(stagingDir, createdParentDirs);
            throw new TemplateException($"写入项目目录 '{targetDir}' 失败: {ex.Message}", ex);
        }
        catch
        {
            CleanupStagingAndEmptyParents(stagingDir, createdParentDirs);
            throw;
        }
    }

    private static TemplateWriteResult WriteIntoExistingDirectory(string targetDir, TemplateGenerationPlan plan)
    {
        var createdFiles = new List<string>();
        var createdFileFullPaths = new List<string>();
        var skippedExistingFiles = new List<string>();
        var createdDirs = new List<string>();
        var createdDirFullPaths = new List<string>();

        try
        {
            // 先预检所有目标路径是否存在符号链接或类型冲突
            foreach (var relDir in plan.Directories)
            {
                var fullDir = Path.Combine(targetDir, relDir.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullDir))
                {
                    throw new TemplateException($"目标路径冲突：'{relDir}' 已作为文件存在，无法创建目录。");
                }
                if (TemplateValidator.IsSymlinkOrReparsePoint(fullDir))
                {
                    throw new TemplateException($"目标路径 '{relDir}' 是符号链接，拒绝写入。");
                }
            }

            foreach (var file in plan.Files)
            {
                var fullPath = Path.Combine(targetDir, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(fullPath))
                {
                    throw new TemplateException($"目标路径冲突：'{file.RelativePath}' 已作为目录存在，无法写入文件。");
                }
                if (TemplateValidator.IsSymlinkOrReparsePoint(fullPath))
                {
                    throw new TemplateException($"目标路径 '{file.RelativePath}' 是符号链接，拒绝写入。");
                }
                if (File.Exists(fullPath) && !plan.PreserveExistingFiles)
                {
                    throw new TemplateException($"目标文件已存在，拒绝覆盖: '{file.RelativePath}'。");
                }
            }

            // 创建目录
            foreach (var relDir in plan.Directories)
            {
                var fullDir = Path.Combine(targetDir, relDir.Replace('/', Path.DirectorySeparatorChar));
                if (!Directory.Exists(fullDir))
                {
                    CreateDirectoryChainTracked(targetDir, fullDir, createdDirFullPaths);
                    createdDirs.Add(relDir);
                }
            }

            // 独占创建文件
            foreach (var file in plan.Files)
            {
                var fullPath = Path.Combine(targetDir, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullPath))
                {
                    skippedExistingFiles.Add(file.RelativePath);
                    continue;
                }

                var fileDir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(fileDir) && !Directory.Exists(fileDir))
                {
                    CreateDirectoryChainTracked(targetDir, fileDir, createdDirFullPaths);
                }

                using var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                fs.Write(file.Content, 0, file.Content.Length);
                createdFileFullPaths.Add(fullPath);
                createdFiles.Add(file.RelativePath);
            }

            return new TemplateWriteResult
            {
                TargetDirectory = targetDir,
                CreatedFiles = createdFiles,
                SkippedExistingFiles = skippedExistingFiles,
                CreatedDirectories = createdDirs
            };
        }
        catch (Exception ex)
        {
            // 仅回滚本次新建的文件和空目录，不破坏原有文件
            for (int i = createdFileFullPaths.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (File.Exists(createdFileFullPaths[i]))
                    {
                        File.Delete(createdFileFullPaths[i]);
                    }
                }
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    // 尽力清理
                }
            }

            for (int i = createdDirFullPaths.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (Directory.Exists(createdDirFullPaths[i]) &&
                        !Directory.EnumerateFileSystemEntries(createdDirFullPaths[i]).Any())
                    {
                        Directory.Delete(createdDirFullPaths[i]);
                    }
                }
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                    // 尽力清理
                }
            }

            if (ex is TemplateException)
            {
                throw;
            }

            throw new TemplateException($"写入已有目录 '{targetDir}' 失败，已撤销本次新建文件: {ex.Message}", ex);
        }
    }

    private static List<string> CreateMissingParentDirectories(string parentDir)
    {
        var missing = new Stack<string>();
        var current = Path.GetFullPath(parentDir);
        while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
        {
            if (File.Exists(current))
            {
                throw new TemplateException($"父路径 '{current}' 是文件而不是目录。");
            }
            missing.Push(current);
            var next = Path.GetDirectoryName(current);
            if (next == current) break;
            current = next;
        }

        if (!string.IsNullOrEmpty(current) && TemplateValidator.IsSymlinkOrReparsePoint(current))
        {
            throw new TemplateException($"父路径 '{current}' 是符号链接，拒绝在其下创建项目。");
        }

        var created = new List<string>();
        while (missing.Count > 0)
        {
            var dir = missing.Pop();
            Directory.CreateDirectory(dir);
            created.Add(dir);
        }

        return created;
    }

    private static void CreateDirectoryChainTracked(string rootDir, string targetDir, List<string> createdDirs)
    {
        var missing = new Stack<string>();
        var current = Path.GetFullPath(targetDir);
        var rootFull = Path.GetFullPath(rootDir);

        while (!string.IsNullOrEmpty(current) &&
               !Directory.Exists(current) &&
               !string.Equals(current, rootFull, StringComparison.Ordinal))
        {
            missing.Push(current);
            var next = Path.GetDirectoryName(current);
            if (next == current) break;
            current = next;
        }

        while (missing.Count > 0)
        {
            var dir = missing.Pop();
            Directory.CreateDirectory(dir);
            createdDirs.Add(dir);
        }
    }

    private static void CleanupStagingAndEmptyParents(string stagingDir, List<string> createdParents)
    {
        try
        {
            if (Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略清理异常
        }

        for (int i = createdParents.Count - 1; i >= 0; i--)
        {
            try
            {
                if (Directory.Exists(createdParents[i]) &&
                    !Directory.EnumerateFileSystemEntries(createdParents[i]).Any())
                {
                    Directory.Delete(createdParents[i]);
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略清理异常
            }
        }
    }

    private static void EnsureNoSymlinkInExistingAncestors(string path)
    {
        var current = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(current) || Directory.Exists(current))
            {
                if (TemplateValidator.IsSymlinkOrReparsePoint(current))
                {
                    // 在 macOS 上 /var 和 /tmp 是系统级符号链接，允许系统根级 /var -> /private/var、/tmp -> /private/tmp
                    if (!IsOsSystemRootSymlink(current))
                    {
                        throw new TemplateException($"路径包含符号链接或重解析点，拒绝写入: '{current}'。");
                    }
                }
            }

            var parent = Path.GetDirectoryName(current);
            if (parent == current) break;
            current = parent;
        }
    }

    private static bool IsOsSystemRootSymlink(string path)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        var trimmed = Path.TrimEndingDirectorySeparator(path);
        return trimmed is "/var" or "/tmp" or "/etc";
    }
}
