using Old8Lang.DatabaseLib;

namespace Old8Lang.Modules.Official;

/// <summary>
/// Database 模块中需要读取语言值的入口，与 <see cref="DatabaseLibBinding"/> 一起导出
/// </summary>
public static class DatabaseTableModule
{
    /// <summary>
    /// 创建单表操作对象，不访问数据库
    /// </summary>
    /// <param name="connection">数据库连接。</param>
    /// <param name="name">表名。</param>
    /// <param name="key">主键列名。</param>
    public static DatabaseTable Table(object connection, string name, string key = "Id") => new(connection, name, key);
}
