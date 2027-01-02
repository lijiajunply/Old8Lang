using Old8Lang.Runtime.Contracts;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// DSL 统一分发服务：解析插件、创建执行实例、包装结果并规范化错误。
/// </summary>
public static class DslRuntime
{
    /// <summary>执行一次 DSL 求值。</summary>
    /// <param name="directory">当前宿主的插件目录。</param>
    /// <param name="request">请求。</param>
    /// <returns>包装了插件结果的语言值。</returns>
    /// <exception cref="DslError">插件缺失或执行失败。</exception>
    public static DslValue Execute(DslPluginDirectory directory, DslPluginRequest request)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(request);

        var factory = directory.FindFactory(request.DslId);
        if (factory is null)
        {
            throw new DslError(new DslDiagnostic(
                DslError.PluginNotFound,
                $"未找到 DSL '{request.DslId}' 对应的插件；请确认宿主已注册该插件，或在项目配置 o8package.json 的 plugins 中启用。",
                CreateBodyPosition(request)));
        }

        var descriptor = factory.Descriptor;
        try
        {
            var execution = factory.CreateExecution()
                            ?? throw new DslPluginException(
                                DslError.InvalidResult,
                                "插件工厂返回了空的执行实例。");
            var result = execution.Execute(request)
                         ?? throw new DslPluginException(
                             DslError.InvalidResult,
                             $"DSL '{request.DslId}' 插件返回了空结果。");

            return new DslValue(descriptor.PluginId, directory.OwnerKey, request.DslId, result.Payload);
        }
        catch (DslPluginException ex)
        {
            throw CreatePluginError(request, descriptor, ex);
        }
        catch (DslError)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DslError(new DslDiagnostic(
                DslError.ExecutionFailed,
                $"DSL '{request.DslId}' 插件 '{descriptor.PluginId}' 执行失败：{ex.Message}",
                CreateBodyPosition(request),
                originalException: ex));
        }
    }

    private static DslError CreatePluginError(
        DslPluginRequest request,
        DslPluginDescriptor descriptor,
        DslPluginException exception)
    {
        var position = MapBodyPosition(request, exception.BodyLine, exception.BodyColumn);
        var related = exception.RelatedFile is null
            ? (SourcePosition?)null
            : new SourcePosition(
                exception.RelatedLine ?? 1,
                exception.RelatedColumn ?? 0,
                exception.RelatedFile);

        var message = $"DSL '{request.DslId}' 插件 '{descriptor.PluginId}' 执行失败：{exception.Message}";
        return new DslError(new DslDiagnostic(
            exception.Code,
            message,
            position,
            relatedPosition: related,
            originalException: exception));
    }

    private static SourcePosition MapBodyPosition(DslPluginRequest request, int? bodyLine, int? bodyColumn)
    {
        var origin = request.BodyPosition;
        var line = origin.Line + (bodyLine ?? 1) - 1;
        var column = bodyLine is null or 1
            ? origin.Column + (bodyColumn ?? 0)
            : bodyColumn ?? 0;
        return new SourcePosition(line, column, GetEffectiveFileName(request), request.DslId);
    }

    private static SourcePosition CreateBodyPosition(DslPluginRequest request)
    {
        var origin = request.BodyPosition;
        return new SourcePosition(origin.Line, origin.Column, GetEffectiveFileName(request), request.DslId);
    }

    private static string? GetEffectiveFileName(DslPluginRequest request) =>
        request.BodyPosition.FileName ?? (request.HasSourceFile ? request.SourceFile : null);
}

/// <summary>
/// 三个后端共用的 DSL 请求构造与宿主上下文桥接。
/// </summary>
public static class DslRuntimeBridge
{
    /// <summary>
    /// 在当前 IL 运行时上下文中执行 DSL。
    /// </summary>
    /// <remarks>
    /// 上下文由宿主在编译执行前显式安装（<c>RuntimeGlobalWriter.InstallContext</c>）。
    /// 没有上下文时直接报错，不会退回解释器或进程全局插件表。
    /// </remarks>
    public static DslValue ExecuteForCurrentHost(
        string dslId,
        string body,
        string sourceFile,
        int bodyLine,
        int bodyColumn)
    {
        var manager = RuntimeGlobalWriter.CurrentManager;
        if (manager is null)
        {
            throw new DslError(new DslDiagnostic(
                DslError.HostContextMissing,
                "当前 IL 执行缺少宿主上下文，无法执行 DSL 原文块；请通过 Old8Host 创建编译执行入口。",
                new SourcePosition(
                    bodyLine,
                    bodyColumn,
                    sourceFile.Length > 0 ? sourceFile : null,
                    dslId)));
        }

        return ExecuteForManager(manager, dslId, body, sourceFile, bodyLine, bodyColumn);
    }

    /// <summary>使用指定执行状态的插件目录执行 DSL。</summary>
    public static DslValue ExecuteForManager(
        Interpreter.VariateManager manager,
        string dslId,
        string body,
        string sourceFile,
        int bodyLine,
        int bodyColumn)
    {
        ArgumentNullException.ThrowIfNull(manager);
        return ExecuteCore(manager, dslId, body, sourceFile, bodyLine, bodyColumn);
    }

    /// <summary>使用统一运行上下文契约执行 DSL（IL 生成代码入口，内部桥接到兼容管理器）。</summary>
    public static DslValue ExecuteForContext(
        IRuntimeContext context,
        string dslId,
        string body,
        string sourceFile,
        int bodyLine,
        int bodyColumn)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ExecuteCore(context.ToLegacyManager(), dslId, body, sourceFile, bodyLine, bodyColumn);
    }

    private static DslValue ExecuteCore(
        Interpreter.VariateManager manager,
        string dslId,
        string body,
        string sourceFile,
        int bodyLine,
        int bodyColumn)
    {

        var effectiveFile = sourceFile.Length > 0 ? sourceFile : manager.Path;
        var directory = ResolveSourceDirectory(effectiveFile);
        var position = new SourcePosition(
            bodyLine,
            bodyColumn,
            effectiveFile.Length > 0 ? effectiveFile : null,
            dslId);

        return DslRuntime.Execute(
            manager.DslPlugins,
            new DslPluginRequest(dslId, body, effectiveFile, position, directory));
    }

    /// <summary>按包含源文件的目录计算相对导入基准目录。</summary>
    public static string ResolveSourceDirectory(string sourceFile)
    {
        if (string.IsNullOrEmpty(sourceFile))
        {
            return Environment.CurrentDirectory;
        }

        try
        {
            var fullPath = Path.GetFullPath(sourceFile);
            return Path.GetDirectoryName(fullPath) ?? Environment.CurrentDirectory;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return Environment.CurrentDirectory;
        }
    }
}
