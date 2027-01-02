namespace Old8Lang.LangParser;

public enum LangTokenType
{
    /// <summary>
    /// +
    /// </summary>
    Plus,

    /// <summary>
    /// -
    /// </summary>
    Minus,

    /// <summary>
    /// *
    /// </summary>
    Star,

    /// <summary>
    /// /
    /// </summary>
    Slash,

    /// <summary>
    /// %
    /// </summary>
    Percent,

    /// <summary>
    /// ^
    /// </summary>
    Caret,

    /// <summary>
    /// &amp;
    /// </summary>
    Ampersand,

    /// <summary>
    /// |
    /// </summary>
    Pipe,

    /// <summary>
    /// 占位：保留既有枚举序号，避免遗留字节码/缓存中的 token 编号漂移；不可用于语法
    /// </summary>
    ReservedToken,

    /// <summary>
    /// "~"
    /// </summary>
    String,

    /// <summary>
    /// '~'
    /// </summary>
    Char,

    /// <summary>
    /// dsl 原文块正文（值为块内原文，不含开启/关闭行）
    /// </summary>
    RawDslBlock,

    /// <summary>
    /// 0-9
    /// </summary>
    Number,

    /// <summary>
    /// a-zA-Z_
    /// </summary>
    Identifier,

    /// <summary>
    /// (
    /// </summary>
    LeftParen,

    /// <summary>
    /// )
    /// </summary>
    RightParen,

    /// <summary>
    /// {
    /// </summary>
    LeftBrace,

    /// <summary>
    /// }
    /// </summary>
    RightBrace,

    /// <summary>
    /// [
    /// </summary>
    LeftBracket,

    /// ]
    RightBracket,

    /// <summary>
    ///  ,
    /// </summary>
    Comma,

    /// <summary>
    /// ;
    /// </summary>
    Semicolon,

    /// <summary>
    /// :
    /// </summary>
    Colon,

    /// <summary>
    /// .
    /// </summary>
    Dot,

    /// <summary>
    /// ..
    /// </summary>
    DotDot,

    /// <summary>
    /// ...
    /// </summary>
    Ellipsis,

    /// <summary>
    /// ?
    /// </summary>
    Question,

    /// <summary>
    /// ?.
    /// </summary>
    QuestionDot,

    /// <summary>
    /// !
    /// </summary>
    Exclamation,

    /// <summary>
    /// &lt;-
    /// </summary>
    Assignment,

    /// <summary>
    /// ==
    /// </summary>
    Equals,

    /// <summary>
    /// &lt;
    /// </summary>
    LessThan,

    /// <summary>
    /// &gt;
    /// </summary>
    GreaterThan,

    /// <summary>
    /// &lt;=
    /// </summary>
    LessThanEquals,

    /// <summary>
    /// &gt;=
    /// </summary>
    GreaterThanEquals,

    /// <summary>
    /// !=
    /// </summary>
    NotEquals,

    /// <summary>
    /// &amp;&amp;
    /// </summary>
    And,

    /// <summary>
    /// ||
    /// </summary>
    Or,

    /// <summary>
    /// ??
    /// </summary>
    NullishCoalescing,

    Xor,

    /// <summary>
    /// ->
    /// </summary>
    Arrow,

    /// <summary>
    /// $
    /// </summary>
    Dollar,

    /// <summary>
    /// ~
    /// </summary>
    Wavy,

    /// <summary>
    /// ~&lt; (范围表达式排除右边界)
    /// </summary>
    WavyLessThan,

    /// <summary>
    /// >~ (范围表达式排除左边界)
    /// </summary>
    GreaterThanWavy,

    /// <summary>
    /// &gt;~&lt; (范围表达式排除两边边界)
    /// </summary>
    GreaterThanWavyLessThan,

    /// <summary>
    /// not
    /// </summary>
    Not,
    Null,
    True,
    False,
    If,
    For,
    While,
    Switch,
    Func,
    Class,
    Import,
    From,
    Try,
    Catch,
    Finally,

    /// <summary>
    /// using
    /// </summary>
    Using,

    /// <summary>
    /// defer
    /// </summary>
    Defer,

    /// <summary>
    /// del
    /// </summary>
    Del,

    PlusPlus,
    MinusMinus,
    EndOfFile,
    In,
    Elif,
    Else,
    Then,
    Case,
    Default,
    Return,
    As,
    Is,

    /// <summary>
    /// is not
    /// </summary>
    IsNot,
    Break,
    Continue,
    This,
    Extends,
    Throw,

    /// <summary>
    /// where
    /// </summary>
    Where,

    /// <summary>
    /// mixin
    /// </summary>
    Mixin,

    /// <summary>
    /// with
    /// </summary>
    With,

    /// <summary>
    /// static
    /// </summary>
    Static,

    /// <summary>
    /// public
    /// </summary>
    Public,

    /// <summary>
    /// private
    /// </summary>
    Private,

    /// <summary>
    /// extern
    /// </summary>
    Extern,

    /// <summary>
    /// protected
    /// </summary>
    Protected,

    /// <summary>
    /// async
    /// </summary>
    Async,

    /// <summary>
    /// await
    /// </summary>
    Await,

    /// <summary>
    /// yield
    /// </summary>
    Yield,
    /// <summary>
    /// interface
    /// </summary>
    Interface,
    /// <summary>
    /// implements
    /// </summary>
    Implements,

    /// <summary>
    /// super
    /// </summary>
    Super,

    /// <summary>
    /// abstract
    /// </summary>
    Abstract,

    /// <summary>
    /// lazy
    /// </summary>
    Lazy,

    /// <summary>
    /// dynamic
    /// </summary>
    Dynamic,

    /// <summary>
    /// match
    /// </summary>
    Match,

    /// <summary>
    /// enum
    /// </summary>
    Enum,

    /// <summary>
    /// select (LINQ 查询关键字)
    /// </summary>
    Select,

    /// <summary>
    /// orderby (LINQ 排序关键字)
    /// </summary>
    OrderBy,

    /// <summary>
    /// ascending (LINQ 升序关键字)
    /// </summary>
    Ascending,

    /// <summary>
    /// descending (LINQ 降序关键字)
    /// </summary>
    Descending,

    /// <summary>
    /// group (LINQ 分组关键字)
    /// </summary>
    Group,

    /// <summary>
    /// by (LINQ by 关键字)
    /// </summary>
    By,

    /// <summary>
    /// join (LINQ 连接关键字)
    /// </summary>
    Join,

    /// <summary>
    /// on (LINQ 连接条件关键字)
    /// </summary>
    On,

    /// <summary>
    /// into (LINQ 延续关键字)
    /// </summary>
    Into,

    /// <summary>
    /// let (LINQ 赋值关键字)
    /// </summary>
    Let,

    /// <summary>
    /// params (可变参数关键字)
    /// </summary>
    Params,

    /// <summary>
    /// new (泛型约束关键字 - 要求无参构造函数)
    /// </summary>
    New,

    /// <summary>
    /// struct (泛型约束关键字 - 要求值类型)
    /// </summary>
    Struct,

    /// <summary>
    /// extension (扩展方法关键字)
    /// </summary>
    Extension,

    /// <summary>
    /// @ (装饰器符号)
    /// </summary>
    At,

    /// <summary>
    /// 文件头指令 (#!...)
    /// </summary>
    FileHeaderDirective,

    /// <summary>
    /// 文档注释 (///...)
    /// </summary>
    DocComment,

    /// <summary>
    /// 预编译指令 - #define
    /// </summary>
    PreprocessorDefine,

    /// <summary>
    /// 预编译指令 - #undef
    /// </summary>
    PreprocessorUndef,

    /// <summary>
    /// 预编译指令 - #if
    /// </summary>
    PreprocessorIf,

    /// <summary>
    /// 预编译指令 - #elif
    /// </summary>
    PreprocessorElif,

    /// <summary>
    /// 预编译指令 - #else
    /// </summary>
    PreprocessorElse,

    /// <summary>
    /// 预编译指令 - #endif
    /// </summary>
    PreprocessorEndif,

    /// <summary>
    /// 内部运算符：按语言 null 身份判定（仅由异步 await 降级器生成，源码不产生该 token）
    /// </summary>
    NullIdentityCheck,

    /// <summary>
    /// 多行原始字符串字面量（"""..."""），末尾追加以保持既有 token 编号稳定
    /// </summary>
    RawString,

    /// <summary>
    /// ?[（安全索引，仅相邻 ASCII 字符）
    /// </summary>
    QuestionLeftBracket,

    /// <summary>
    /// ??&lt;（空值合并赋值）
    /// </summary>
    NullishCoalescingAssignment,

    /// <summary>
    /// +&lt;（复合加法赋值）
    /// </summary>
    PlusAssignment,

    /// <summary>
    /// -&lt;（复合减法赋值）
    /// </summary>
    MinusAssignment,

    /// <summary>
    /// *&lt;（复合乘法赋值）
    /// </summary>
    StarAssignment,

    /// <summary>
    /// /&lt;（复合除法赋值）
    /// </summary>
    SlashAssignment,

    /// <summary>
    /// %&lt;（复合取模赋值）
    /// </summary>
    PercentAssignment,
    FatArrow,

    /// <summary>
    /// record（正式保留关键字，末尾追加以保持既有 token 编号稳定）
    /// </summary>
    Record,

    /// <summary>
    /// required（正式保留关键字，末尾追加以保持既有 token 编号稳定）
    /// </summary>
    Required,

    /// <summary>
    /// &lt;-?（Result 传播赋值，末尾追加以保持既有 token 编号稳定）
    /// </summary>
    ResultPropagationAssignment
}

public enum KeywordType
{
    Not,
    Null,
    True,
    False,
    If,
    For,
    While,
    Switch,
    Func,
    Class,
    Import,
    From,
    In,
    Elif,
    Else,
    Then,
    Case,
    Default,
    Return,
    As,
    Is,
    IsNot,
    Break,
    Continue,
    Try,
    Catch,
    Finally,
    Using,
    Defer,
    Del,
    And,
    Or,
    Xor,
    This,
    Extends,
    Where,
    Mixin,
    With,
    Static,
    Public,
    Private,
    Throw,
    Extern,
    Protected,
    Async,
    Await,
    Yield,
    Interface,
    Implements,
    Abstract,
    Lazy,
    Dynamic,
    Super,
    Match,
    Enum,
    Select,
    OrderBy,
    Ascending,
    Descending,
    Group,
    By,
    Join,
    On,
    Into,
    Let,
    Params,
    New,
    Struct,
    Extension,
    Record,
    Required
}

/// <summary>
/// 上下文关键字身份。这些词只在特定语法位置生效，Token 仍保持 Identifier 类型以兼容同名绑定。
/// 拼写、触发语境与兼容规则统一登记在 ContextualKeywordRegistry。
/// </summary>
public enum ContextualKeywordType
{
    // 0/1 原为 Record/Required 的上下文身份占位，现已迁移为正式保留关键字；
    // 空位保留，不重排其余已有枚举数值。
    Get = 2,
    Set = 3,
    Init = 4,
    Nameof = 5,
    Dsl = 6,
    Cdecl = 8,
    StdCall = 9,
    WinApi = 10,
    Union = 11,
    Requires = 12,
    Ensures = 13,
    Invariant = 14,
    Result = 15,
    Type = 16,
    Distinct = 17,
    Old = 18,
    Value = 19,
    Scope = 20,
    Comptime = 21
}