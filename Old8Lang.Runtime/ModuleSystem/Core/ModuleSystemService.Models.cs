using Old8Lang.ModuleSystem.Loading;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.Symbols;
using Old8Lang.Interpreter;
using Old8Lang.Error;
using Old8Lang.AST.Statement;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.AnyValues;

namespace Old8Lang.ModuleSystem.Core;

/// <summary>
/// 导入选项
/// </summary>
[Serializable]
public class ImportOptions
{
    /// <summary>
    /// 是否使用 from 子句
    /// </summary>
    public bool IsFromClause { get; set; }

    /// <summary>
    /// 模块别名
    /// </summary>
    public string? ModuleAlias { get; set; }

    /// <summary>
    /// 导入指定符（命名导入）- 原始名称列表
    /// </summary>
    public List<string>? ImportSpecifiers { get; set; }

    /// <summary>
    /// 符号别名映射（原始名称 -> 别名）
    /// </summary>
    public Dictionary<string, string>? SymbolAliases { get; set; }

    /// <summary>
    /// 是否懒���载
    /// </summary>
    public bool IsLazy { get; set; }

    /// <summary>
    /// 是否选择性导入
    /// </summary>
    public bool IsSelective { get; set; }
}

/// <summary>
/// 模块导入结果
/// </summary>
[Serializable]
public class ModuleImportResult
{
    /// <summary>
    /// 模块名称
    /// </summary>
    public string ModuleName { get; set; } = string.Empty;

    /// <summary>
    /// 是否成功
    /// </summary>
    public bool IsSuccess { get; set; }

    /// <summary>
    /// 错误信息
    /// </summary>
    public Exception? Error { get; set; }

    /// <summary>
    /// 解析结果
    /// </summary>
    public ModuleResolutionResult? ResolutionResult { get; set; }

    /// <summary>
    /// 加载的代码块
    /// </summary>
    public BlockStatement? Block { get; set; }

    /// <summary>
    /// 是否来自缓存
    /// </summary>
    public bool IsFromCache { get; set; }

    /// <summary>
    /// 提取的符号
    /// </summary>
    public Dictionary<string, LangValueType>? ExtractedSymbols { get; set; }

    /// <summary>
    /// 模块对象
    /// </summary>
    public LangValueType? ModuleObject { get; set; }
}
