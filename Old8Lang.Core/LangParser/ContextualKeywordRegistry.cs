namespace Old8Lang.LangParser;

/// <summary>上下文关键字的统一登记项：拼写、身份、触发语境与同名兼容规则。</summary>
public sealed record ContextualKeywordDefinition(
    string Spelling,
    ContextualKeywordType Identity,
    string Context,
    string Compatibility,
    bool IgnoreCase = false);

/// <summary>
/// 上下文关键字唯一登记与词法识别入口。关键字拼写到身份的映射只在此维护。
/// </summary>
public static class ContextualKeywordRegistry
{
    public static IReadOnlyList<ContextualKeywordDefinition> Definitions { get; } =
    [
        new("get", ContextualKeywordType.Get,
            "仅当位于属性访问器块内引导访问器时生效",
            "其余位置保留普通名称绑定"),
        new("set", ContextualKeywordType.Set,
            "仅当位于属性访问器块内引导访问器时生效",
            "其余位置保留普通名称绑定"),
        new("init", ContextualKeywordType.Init,
            "仅当位于属性访问器块内引导初始化访问器时生效；类成员声明中的 init 构造方法仍按既有构造协议名称绑定",
            "普通变量、成员、函数及构造协议同名用法保持不变"),
        new("nameof", ContextualKeywordType.Nameof,
            "仅当 `nameof(` 且不存在同名用户函数声明时生效",
            "存在用户函数 nameof 时回退普通调用"),
        new("dsl", ContextualKeywordType.Dsl,
            "仅当完整匹配 `dsl <id> \"\"\"...\"\"\"` 原始块前缀时生效",
            "其余位置保留普通名称绑定"),
        new("cdecl", ContextualKeywordType.Cdecl,
            "仅用于 extern/native 声明中的调用约定选项",
            "其余位置保留普通名称绑定", IgnoreCase: true),
        new("stdcall", ContextualKeywordType.StdCall,
            "仅用于 extern/native 声明中的调用约定选项",
            "其余位置保留普通名称绑定", IgnoreCase: true),
        new("winapi", ContextualKeywordType.WinApi,
            "仅用于 extern/native 声明中的调用约定选项",
            "其余位置保留普通名称绑定", IgnoreCase: true),
        new("union", ContextualKeywordType.Union,
            "仅当顶层语句以 `union <类型名> [<...>] {` 形式声明闭合可辨识联合类型时生效",
            "其余位置（包括同名变量、函数参数与成员调用）保留普通名称绑定"),
        new("requires", ContextualKeywordType.Requires,
            "仅在函数签名尾部（返回类型与 where 之后、块体之前）引导前置条件子句时生效",
            "其余位置（含同名函数、字段、变量与成员访问）保留普通名称绑定"),
        new("ensures", ContextualKeywordType.Ensures,
            "仅在函数签名尾部（返回类型与 where 之后、块体之前）引导后置条件子句时生效",
            "其余位置（含同名函数、字段、变量与成员访问）保留普通名称绑定"),
        new("invariant", ContextualKeywordType.Invariant,
            "仅在类成员位置且紧跟左花括号 `{` 时引导类型不变量子句",
            "其余位置（含同名字段、方法、变量）保留普通名称绑定"),
        new("result", ContextualKeywordType.Result,
            "仅在 ensures 子句表达式内作为上下文返回值引用生效",
            "其余位置（含变量、字段、函数与实参名）保留普通名称绑定"),
        new("type", ContextualKeywordType.Type,
            "仅在模块级语句以 `type Name... <- 类型` 声明透明类型别名或字面量类型时生效",
            "其余位置（含同名变量、形参、函数与成员）保留普通名称绑定"),
        new("distinct", ContextualKeywordType.Distinct,
            "仅在模块级语句以 `distinct Name <- 标量底层类型` 声明强类型别名时生效",
            "其余位置（含同名变量、形参、函数与成员）保留普通名称绑定"),
        new("old", ContextualKeywordType.Old,
            "仅在同步实例方法的 ensures 子句中以 `old(this.field)` 读取入口快照时生效",
            "其余位置（含同名函数、变量与成员调用）保留普通名称绑定"),
        new("value", ContextualKeywordType.Value,
            "仅在精化类型 where 谓词内作为当前值的隐式只读绑定",
            "其余位置（含同名变量、形参、函数与成员）保留普通名称绑定"),
        new("scope", ContextualKeywordType.Scope,
            "仅在 `async scope {` 结构化并发块前生效",
            "其余位置（含同名变量、函数与成员）保留普通名称绑定"),
        new("comptime", ContextualKeywordType.Comptime,
            "仅作为分隔前缀 `comptime <表达式>` 时生效；`comptime(...)` 保留普通函数调用",
            "其余位置（含同名变量、函数与成员调用）保留普通名称绑定")
    ];

    private static readonly Dictionary<string, ContextualKeywordType> BySpelling =
        Definitions.ToDictionary(definition => definition.Spelling, definition => definition.Identity,
            StringComparer.Ordinal);

    private static readonly Dictionary<string, ContextualKeywordType> BySpellingIgnoreCase =
        Definitions.Where(definition => definition.IgnoreCase)
            .ToDictionary(definition => definition.Spelling, definition => definition.Identity,
                StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string spelling, out ContextualKeywordType identity) =>
        BySpelling.TryGetValue(spelling, out identity) ||
        BySpellingIgnoreCase.TryGetValue(spelling, out identity);

    public static string GetSpelling(ContextualKeywordType identity) =>
        Definitions.First(definition => definition.Identity == identity).Spelling;

    public static bool HasIdentity(LangToken token, ContextualKeywordType identity) =>
        token.Type == LangTokenType.Identifier && token.ContextualKeyword == identity;

    public static bool IsCallingConvention(LangToken token) =>
        token.Type == LangTokenType.Identifier &&
        token.ContextualKeyword is ContextualKeywordType.Cdecl or ContextualKeywordType.StdCall or ContextualKeywordType.WinApi;

    public static LangToken CreateIdentifier(string value, int line, int column)
    {
        var token = new LangToken(value, LangTokenType.Identifier, line, column);
        return TryGet(value, out var identity)
            ? token with { ContextualKeyword = identity }
            : token;
    }

    public static LangToken CreateIdentifier(ContextualKeywordType identity, int line, int column) =>
        new(GetSpelling(identity), LangTokenType.Identifier, line, column) { ContextualKeyword = identity };
}
