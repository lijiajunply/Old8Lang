using Old8Lang.LangParser;

namespace Old8Lang.Playground.Core;

/// <summary>编辑器高亮用的关键字，直接取自词法登记，不另行维护。</summary>
/// <param name="Reserved">保留关键字，任何位置都是关键字。</param>
/// <param name="Contextual">上下文关键字，只在特定位置生效，其余位置是普通标识符。</param>
public sealed record PlaygroundKeywords(IReadOnlyList<string> Reserved, IReadOnlyList<string> Contextual)
{
    public static PlaygroundKeywords Current { get; } = new(
        // IsNot 是 “is not” 的复合 token，不是单独的保留词 isnot；高亮分由 is/not 处理。
        [.. Enum.GetValues<KeywordType>()
            .Where(keyword => keyword != KeywordType.IsNot)
            .Select(keyword => keyword.ToString().ToLowerInvariant())],
        [.. ContextualKeywordRegistry.Definitions.Select(definition => definition.Spelling)]);
}
