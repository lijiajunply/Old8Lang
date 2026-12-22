using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.AST.Statement;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 文档链接处理器 - 提供 import 语句的文件链接
/// </summary>
public class DocumentLinkHandler(DocumentManager documentManager) : IDocumentLinkHandler
{
    private readonly ModuleResolver _moduleResolver = new();
    public DocumentLinkRegistrationOptions GetRegistrationOptions(
        DocumentLinkCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DocumentLinkRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            ResolveProvider = false
        };
    }

    public Task<DocumentLinkContainer?> Handle(DocumentLinkParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);

        if (document?.Ast == null)
        {
            return Task.FromResult<DocumentLinkContainer?>(new DocumentLinkContainer());
        }

        var links = new List<DocumentLink>();

        // 遍历所有 import 语句
        foreach (var statement in document.Ast.ImportStatements)
        {
            if (statement is ImportStatement importStatement)
            {
                var link = CreateDocumentLink(importStatement, uri);
                if (link != null)
                {
                    links.Add(link);
                }
            }
        }

        return Task.FromResult<DocumentLinkContainer?>(new DocumentLinkContainer(links));
    }

    /// <summary>
    /// 创建文档链接
    /// </summary>
    private DocumentLink? CreateDocumentLink(ImportStatement importStatement, string currentUri)
    {
        try
        {
            if (importStatement.IsDynamicImport)
            {
                return null;
            }

            // 直接从 AST 读取模块名（兼容 import "OS"、import OS、import { a } from "OS"）
            var moduleName = importStatement.ImportString;
            if (string.IsNullOrEmpty(moduleName))
            {
                return null;
            }

            // 解析模块文件路径
            var resolvedPath = ResolveModulePath(moduleName, currentUri);
            if (string.IsNullOrEmpty(resolvedPath))
            {
                return null;
            }

            // 直接从 AST 精确位置构建链接范围
            var range = FindImportRange(importStatement, moduleName);
            if (range == null)
            {
                return null;
            }

            // 创建文档链接
            return new DocumentLink
            {
                Range = range,
                Target = DocumentUri.FromFileSystemPath(resolvedPath),
                Tooltip = $"跳转到 {moduleName}"
            };
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            // 如果解析失败，返回 null
            return null;
        }
    }

    /// <summary>
    /// 解析模块路径
    /// </summary>
    private string? ResolveModulePath(string moduleName, string currentUri)
    {
        try
        {
            // 通过 DocumentUri 解码 file:// URI，避免 Windows 下得到 "/C:/..." 这类非法路径
            var currentPath = DocumentUri.From(currentUri).GetFileSystemPath();

            // 使用 ModuleResolver 进行统一解析
            var result = _moduleResolver.ResolveModule(moduleName, currentPath);

            if (!result.IsSuccess)
            {
                return null;
            }

            // 根据不同的模块类型返回不同的路径
            switch (result.ModuleType)
            {
                case ModuleType.StandardLibrary:
                    // 标准库：尝试定位到源代码文件
                    return ResolveStandardLibrarySourcePath(moduleName);

                case ModuleType.ThirdPartyPackage:
                case ModuleType.LocalFile:
                case ModuleType.Submodule:
                    // 第三方包和本地文件：直接返回解析后的路径
                    return result.ResolvedPath;

                default:
                    return null;
            }
        }
        catch (Exception caughtException) when (caughtException is UriFormatException or ArgumentException or InvalidOperationException or NotSupportedException) {
            return null;
        }
    }

    /// <summary>
    /// 解析标准库的源代码路径
    /// </summary>
    private string? ResolveStandardLibrarySourcePath(string libraryName)
    {
        // 源码链接是 LSP 的进程级能力：语言服务器组合根在启动时把官方模块目录安装为默认目录。
        // 这里读取的是该已安装目录，不是执行实例的目录。
        var libInfo = StandardLibraryRegistry.GetLibraryInfo(libraryName);
        if (libInfo == null)
        {
            return null;
        }

        try
        {
            // 尝试定位到标准库项目的源代码文件
            // 1. 从程序集名称推断项目位置
            var assemblyName = libInfo.AssemblyName;

            // 2. 获取运行时目录
            var baseDirectory = AppContext.BaseDirectory;

            // 3. 根据库名称映射到源代码文件
            // Old8LangLib 中的库映射到对应的 .cs 文件
            if (assemblyName == "Old8LangLib")
            {
                var sourceFileMap = new Dictionary<string, string>
                {
                    ["OS"] = "OS.cs",
                    ["File"] = "FileLib.cs",
                    ["Terminal"] = "Terminal.cs",
                    ["Time"] = "Time.cs",
                    ["Math"] = "MathLib.cs",
                    ["Crypto"] = "CryptoLib.cs",
                    ["Json"] = "JsonLib.cs",
                    ["Csv"] = "Csv.cs",
                    ["Vector"] = "VectorLib.cs",
                    ["Regex"] = "RegexLib.cs",
                    ["ColorfulTerminal"] = "ColorfulTerminal.cs",
                    ["TemplateEngine"] = "TemplateEngine.cs",
                    ["AssertLib"] = "AssertLib.cs",
                    ["CollectionLib"] = "CollectionLib.cs",
                    ["MockLib"] = "MockLib.cs",
                    ["TestRunner"] = "TestRunner.cs"
                };

                if (sourceFileMap.TryGetValue(libraryName, out var sourceFileName))
                {
                    // 尝试多种路径策略定位源文件
                    var searchPaths = new[]
                    {
                        // 策略 1: 从运行时目录向上查找项目结构
                        // 例如: /path/to/apps/Old8Lang.App/bin/Debug/net10.0/ -> /path/to/libs/Old8LangLib/
                        Path.Combine(baseDirectory, "..", "..", "..", "..", "libs", "Old8LangLib", sourceFileName),

                        // 策略 2: 从当前工作目录查找
                        Path.Combine(Directory.GetCurrentDirectory(), "..", "libs", "Old8LangLib", sourceFileName),

                        // 策略 3: 直接在 libs/Old8LangLib 目录中查找（如果在解决方案根目录运行）
                        Path.Combine(Directory.GetCurrentDirectory(), "libs", "Old8LangLib", sourceFileName)
                    };

                    foreach (var path in searchPaths)
                    {
                        try
                        {
                            var fullPath = Path.GetFullPath(path);
                            if (File.Exists(fullPath))
                            {
                                return fullPath;
                            }
                        }
                        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                            // 忽略路径解析错误，继续下一个
                        }
                    }
                }
            }
            else if (assemblyName == "Old8Lang.NetLib")
            {
                // Net 库的特殊处理 - 包含多个类
                // 由于无法准确定位到具体类文件，返回项目目录
                var netLibPaths = new[]
                {
                    Path.Combine(baseDirectory, "..", "..", "..", "..", "libs", "Old8Lang.NetLib"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "libs", "Old8Lang.NetLib"),
                    Path.Combine(Directory.GetCurrentDirectory(), "libs", "Old8Lang.NetLib")
                };

                foreach (var path in netLibPaths)
                {
                    try
                    {
                        var fullPath = Path.GetFullPath(path);
                        if (Directory.Exists(fullPath))
                        {
                            // 返回项目根目录或主入口文件
                            var mainFile = Path.Combine(fullPath, "SocketClient.cs");
                            if (File.Exists(mainFile))
                            {
                                return mainFile;
                            }
                        }
                    }
                    catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or System.Net.Sockets.SocketException or System.Net.WebSockets.WebSocketException or System.Net.HttpListenerException or InvalidOperationException) {
                        // 忽略
                    }
                }
            }

            // 其他扩展库暂不支持源码链接
            return null;
        }
        catch (Exception caughtException) when (caughtException is IOException or ObjectDisposedException or OperationCanceledException or System.Net.Sockets.SocketException or System.Net.WebSockets.WebSocketException or System.Net.HttpListenerException or InvalidOperationException) {
            return null;
        }
    }

    /// <summary>
    /// 直接从 AST 的 ModuleNamePosition 计算 import 语句中模块名的精确范围
    /// </summary>
    private static OmniSharp.Extensions.LanguageServer.Protocol.Models.Range? FindImportRange(
        ImportStatement importStatement,
        string moduleName)
    {
        var pos = importStatement.ModuleNamePosition;
        if (pos.Line <= 0)
        {
            return null;
        }

        // SourcePosition 的行号是 1-based、列号是 0-based，LSP Position 两者都是 0-based
        var line = pos.Line - 1;
        var column = Math.Max(0, pos.Column);
        var length = importStatement.IsQuotedModuleName ? moduleName.Length + 2 : moduleName.Length;

        return new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range
        {
            Start = new Position(line, column),
            End = new Position(line, column + length)
        };
    }
}
