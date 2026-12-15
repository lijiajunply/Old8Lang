using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 跳转定义处理器
/// </summary>
public class DefinitionHandler(DocumentManager documentManager, WorkspaceIndex? workspaceIndex = null) : IDefinitionHandler
{
    public DefinitionRegistrationOptions GetRegistrationOptions(
        DefinitionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DefinitionRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang")
        };
    }

    public Task<LocationOrLocationLinks?> Handle(DefinitionParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);

        if (document?.SymbolTable == null || document.Tokens == null)
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks());
        }

        var line = (int)request.Position.Line;
        var column = (int)request.Position.Character;
        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;

        // 与补全、引用、诊断、重命名共用同一套绑定解析（词法作用域 → 实际导入 → 模块导出 → 推测候选）
        var resolver = BindingResolver.ForDocument(document, effectiveWorkspace);
        var currentFile = resolver.FindFileByUri(uri);
        if (currentFile == null)
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks());
        }

        var binding = resolver.ResolveAt(currentFile, line, column);
        if (binding == null)
        {
            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks());
        }

        var locationSource = binding.Symbol.Location;

        // 模块别名的定义跳转到被导入的模块文件
        if (binding.Kind == BindingKind.ModuleAlias && binding.Import != null)
        {
            var target = resolver.ResolveImport(currentFile, binding.Import);
            if (target.TargetFile != null)
            {
                locationSource = new SourceLocation
                {
                    Uri = target.TargetFile.Uri,
                    Line = 0,
                    Column = 0
                };
            }
        }

        var location = new Location
        {
            Uri = locationSource.Uri,
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range
            {
                Start = new Position(locationSource.Line, locationSource.Column),
                End = new Position(locationSource.EndLine, locationSource.EndColumn)
            }
        };

        return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks(location));
    }
}

/// <summary>
/// 查找引用处理器 - 顶层符号支持跨文件查找
/// </summary>
public class ReferencesHandler(DocumentManager documentManager, WorkspaceIndex? workspaceIndex = null) : IReferencesHandler
{
    public ReferenceRegistrationOptions GetRegistrationOptions(
        ReferenceCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new ReferenceRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang")
        };
    }

    public Task<LocationContainer?> Handle(ReferenceParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);

        if (document?.SymbolTable == null || document.Tokens == null)
        {
            return Task.FromResult<LocationContainer?>(null);
        }

        var line = (int)request.Position.Line;
        var column = (int)request.Position.Character;
        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;

        var resolver = BindingResolver.ForDocument(document, effectiveWorkspace);
        var currentFile = resolver.FindFileByUri(uri);
        var binding = currentFile == null ? null : resolver.ResolveAt(currentFile, line, column);
        if (binding == null)
        {
            return Task.FromResult<LocationContainer?>(new LocationContainer());
        }

        var references = resolver.FindReferences(binding, includeDeclaration: true);
        return Task.FromResult<LocationContainer?>(
            new LocationContainer(BuildLocations(references, binding.Symbol.Location,
                request.Context.IncludeDeclaration)));
    }

    private static IEnumerable<Location> BuildLocations(
        IEnumerable<SourceLocation> references,
        SourceLocation definition,
        bool includeDeclaration)
    {
        foreach (var reference in references)
        {
            var isDefinition = IsSameLocation(reference, definition);
            if (isDefinition && !includeDeclaration)
            {
                continue;
            }

            yield return new Location
            {
                Uri = reference.Uri,
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range
                {
                    Start = new Position(reference.Line, reference.Column),
                    End = new Position(reference.EndLine, reference.EndColumn)
                }
            };
        }
    }

    internal static bool IsSameDefinition(SymbolInfo left, SymbolInfo right)
    {
        return IsSameLocation(left.Location, right.Location);
    }

    internal static bool IsSameLocation(SourceLocation left, SourceLocation right)
    {
        return left.Uri == right.Uri && left.Line == right.Line && left.Column == right.Column;
    }
}
