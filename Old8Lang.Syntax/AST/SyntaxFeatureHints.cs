using Old8Lang.LangParser;

namespace Old8Lang.AST;

/// <summary>
/// 解析器对源码所做的保守语法特征预扫描结果。
/// </summary>
/// <remarks>
/// 只用于跳过「确认没有相关节点」的编译前全 AST 扫描（例如 <c>del</c>/<c>const</c> 分析、
/// 顶层 <c>lock</c> 分析）。默认 <see cref="Unknown"/> 表示 AST 未经解析器扫描
/// （例如测试里手工构造），调用方必须执行完整分析。
/// 扫描允许误报（字符串/注释/标识符里含关键字）：多扫一遍无副作用。
/// </remarks>
[Flags]
public enum SyntaxFeatureHints
{
    /// <summary>未经解析器扫描，必须按原逻辑完整分析。</summary>
    Unknown = 0,

    /// <summary>已由解析器扫描过全部源码标记。</summary>
    Scanned = 1,

    /// <summary>源码中可能出现 <c>del</c> 语句（<see cref="LangTokenType.Del"/> 标记）。</summary>
    DeleteStatement = 2,

    /// <summary>源码中可能出现 <c>const</c> 声明注解。</summary>
    ConstDeclaration = 4,

    /// <summary>源码中可能出现 <c>lock</c>/<c>Lock</c> 调用。</summary>
    LockCall = 8,

    /// <summary>
    /// 源码中可能出现独立的函数/方法/字段初始化执行单元：
    /// <c>func</c>/<c>class</c>/<c>mixin</c>/<c>interface</c>/<c>async</c>/<c>extension</c> 标记、
    /// lambda 的 <c>-&gt;</c>，以及省略 <c>func</c> 且无返回类型注解的 <c>name(params) { ... }</c>。
    /// </summary>
    FunctionLikeDeclaration = 16,
}

/// <summary>
/// 由解析器写入、编译期分析读取的语法特征提示。
/// 用显式接口实现挂到 <see cref="Old8Lang.AST.Statement.BlockStatement"/> 上，
/// 不改变 AST 节点的公共成员集合（解析器差分金标准依赖公共成员转储）。
/// </summary>
public interface ISyntaxFeatureHints
{
    SyntaxFeatureHints SyntaxHints { get; set; }
}

/// <summary>
/// <see cref="ISyntaxFeatureHints"/> 的便捷访问入口。
/// </summary>
public static class SyntaxFeatureHintExtensions
{
    extension(Old8Lang.AST.Statement.BlockStatement block)
    {
        /// <summary>读取语法特征提示；未实现接口的块按 <see cref="SyntaxFeatureHints.Unknown"/> 处理。</summary>
        public SyntaxFeatureHints GetSyntaxHints() =>
            block is ISyntaxFeatureHints provider ? provider.SyntaxHints : SyntaxFeatureHints.Unknown;

        /// <summary>写入语法特征提示。</summary>
        public void SetSyntaxHints(SyntaxFeatureHints hints)
        {
            if (block is ISyntaxFeatureHints provider)
            {
                provider.SyntaxHints = hints;
            }
        }
    }
}
