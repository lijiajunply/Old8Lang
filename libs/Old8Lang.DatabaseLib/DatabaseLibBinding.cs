namespace Old8Lang.DatabaseLib;

using System.Collections;
using System.Reflection;

/// <summary>
/// Old8Lang 数据库库绑定类
/// 提供给 Old8Lang 语言使用的数据库功能
/// </summary>
public static class DatabaseLibBinding
{
    /// <summary>
    /// 创建 SQLite 数据库连接
    /// </summary>
    public static object CreateSqliteConnection(string connectionString)
    {
        return new SqliteConnectionWrapper(connectionString);
    }

    /// <summary>
    /// 创建 MySQL 数据库连接
    /// </summary>
    public static object CreateMySqlConnection(string connectionString)
    {
        return new MySqlConnectionWrapper(connectionString);
    }

    /// <summary>
    /// 创建 PostgreSQL 数据库连接
    /// </summary>
    public static object CreatePostgresConnection(string connectionString)
    {
        return new PostgresConnectionWrapper(connectionString);
    }

    /// <summary>
    /// 创建内存数据库连接
    /// </summary>
    /// <param name="databaseName">数据库名称，用于区分不同的内存数据库实例</param>
    public static object CreateInMemoryConnection(string databaseName = "default")
    {
        return new InMemoryConnectionWrapper(databaseName);
    }

    /// <summary>
    /// 创建 ORM 实例
    /// </summary>
    public static object CreateOrm(object connection)
    {
        return new OrmWrapper(connection);
    }

    /// <summary>
    /// 执行 SQL 查询并返回结果。语言侧字典会按命名参数绑定（键转字符串、值递归规范化）。
    /// </summary>
    public static object ExecuteQuery(object connection, string sql, object? parameters = null)
    {
        var normalized = NormalizeParameters(parameters, nameof(ExecuteQuery));
        return connection switch
        {
            SqliteConnectionWrapper sqlite => sqlite.Query(sql, normalized),
            MySqlConnectionWrapper mysql => mysql.Query(sql, normalized),
            PostgresConnectionWrapper postgres => postgres.Query(sql, normalized),
            InMemoryConnectionWrapper memory => memory.Query(sql, normalized),
            _ => throw new InvalidOperationException("不支持的数据库连接类型")
        };
    }

    /// <summary>
    /// 执行非查询 SQL 语句。语言侧字典会按命名参数绑定。
    /// </summary>
    public static int ExecuteNonQuery(object connection, string sql, object? parameters = null)
    {
        var normalized = NormalizeParameters(parameters, nameof(ExecuteNonQuery));
        return connection switch
        {
            SqliteConnectionWrapper sqlite => sqlite.Execute(sql, normalized),
            MySqlConnectionWrapper mysql => mysql.Execute(sql, normalized),
            PostgresConnectionWrapper postgres => postgres.Execute(sql, normalized),
            InMemoryConnectionWrapper memory => memory.Execute(sql, normalized),
            _ => throw new InvalidOperationException("不支持的数据库连接类型")
        };
    }

    /// <summary>
    /// 执行 SQL 查询并返回单个结果。语言侧字典会按命名参数绑定。
    /// </summary>
    public static object ExecuteScalar(object connection, string sql, object? parameters = null)
    {
        var normalized = NormalizeParameters(parameters, nameof(ExecuteScalar));
        return connection switch
        {
            SqliteConnectionWrapper sqlite => sqlite.ExecuteScalar(sql, normalized),
            MySqlConnectionWrapper mysql => mysql.ExecuteScalar(sql, normalized),
            PostgresConnectionWrapper postgres => postgres.ExecuteScalar(sql, normalized),
            InMemoryConnectionWrapper memory => memory.ExecuteScalar(sql, normalized),
            _ => throw new InvalidOperationException("不支持的数据库连接类型")
        };
    }

    /// <summary>
    /// 开始事务
    /// </summary>
    public static object BeginTransaction(object connection)
    {
        return connection switch
        {
            SqliteConnectionWrapper sqlite => sqlite.BeginTransaction(),
            MySqlConnectionWrapper mysql => mysql.BeginTransaction(),
            PostgresConnectionWrapper postgres => postgres.BeginTransaction(),
            InMemoryConnectionWrapper memory => memory.BeginTransaction(),
            _ => throw new InvalidOperationException("不支持的数据库连接类型")
        };
    }

    /// <summary>
    /// 提交事务
    /// </summary>
    public static void CommitTransaction(object transaction)
    {
        switch (transaction)
        {
            case SqliteTransactionWrapper sqlite:
                sqlite.Commit();
                break;
            case MySqlTransactionWrapper mysql:
                mysql.Commit();
                break;
            case PostgresTransactionWrapper postgres:
                postgres.Commit();
                break;
            case InMemoryTransactionWrapper memory:
                memory.Commit();
                break;
            default:
                throw new InvalidOperationException("不支持的事务类型");
        }
    }

    /// <summary>
    /// 回滚事务
    /// </summary>
    public static void RollbackTransaction(object transaction)
    {
        switch (transaction)
        {
            case SqliteTransactionWrapper sqlite:
                sqlite.Rollback();
                break;
            case MySqlTransactionWrapper mysql:
                mysql.Rollback();
                break;
            case PostgresTransactionWrapper postgres:
                postgres.Rollback();
                break;
            case InMemoryTransactionWrapper memory:
                memory.Rollback();
                break;
            default:
                throw new InvalidOperationException("不支持的事务类型");
        }
    }

    /// <summary>
    /// ORM 插入操作。entity 必须是宿主 CLR 实体（带 [Table]/[Key] 标注的 C# 类实例）。
    /// </summary>
    public static int Insert(object orm, object entity)
    {
        if (orm is OrmWrapper ormWrapper)
        {
            ValidateOrmEntity(entity, nameof(Insert));
            return ormWrapper.Insert(entity);
        }
        throw new InvalidOperationException("ORM 实例无效");
    }

    /// <summary>
    /// ORM 更新操作。entity 必须是宿主 CLR 实体。
    /// </summary>
    public static int Update(object orm, object entity)
    {
        if (orm is OrmWrapper ormWrapper)
        {
            ValidateOrmEntity(entity, nameof(Update));
            return ormWrapper.Update(entity);
        }
        throw new InvalidOperationException("ORM 实例无效");
    }

    /// <summary>
    /// ORM 删除操作。entity 必须是宿主 CLR 实体。
    /// </summary>
    public static int Delete(object orm, object entity)
    {
        if (orm is OrmWrapper ormWrapper)
        {
            ValidateOrmEntity(entity, nameof(Delete));
            return ormWrapper.Delete(entity);
        }
        throw new InvalidOperationException("ORM 实例无效");
    }

    /// <summary>
    /// ORM 查询操作。entityType 必须是宿主 System.Type，入口仅供宿主 C# 调用。
    /// </summary>
    public static object QueryById(object orm, object entityType, object id)
    {
        if (orm is OrmWrapper ormWrapper)
        {
            var type = RequireEntityType(entityType, nameof(QueryById));
            var method = typeof(OrmWrapper)
                .GetMethod(nameof(OrmWrapper.QueryById))!
                .MakeGenericMethod(type);
            return method.Invoke(ormWrapper, [id])!;
        }
        throw new InvalidOperationException("ORM 实例无效");
    }

    /// <summary>
    /// ORM 查询所有记录。entityType 必须是宿主 System.Type，入口仅供宿主 C# 调用。
    /// </summary>
    public static object QueryAll(object orm, object entityType)
    {
        if (orm is OrmWrapper ormWrapper)
        {
            var type = RequireEntityType(entityType, nameof(QueryAll));
            var method = typeof(OrmWrapper)
                .GetMethod(nameof(OrmWrapper.QueryAll))!
                .MakeGenericMethod(type);
            return method.Invoke(ormWrapper, [])!;
        }
        throw new InvalidOperationException("ORM 实例无效");
    }

    /// <summary>
    /// 打开数据库连接
    /// </summary>
    public static void OpenConnection(object connection)
    {
        switch (connection)
        {
            case SqliteConnectionWrapper sqlite:
                sqlite.Open();
                break;
            case MySqlConnectionWrapper mysql:
                mysql.Open();
                break;
            case PostgresConnectionWrapper postgres:
                postgres.Open();
                break;
            case InMemoryConnectionWrapper memory:
                memory.Open();
                break;
            default:
                throw new InvalidOperationException("不支持的数据库连接类型");
        }
    }

    /// <summary>
    /// 关闭数据库连接
    /// </summary>
    public static void CloseConnection(object connection)
    {
        switch (connection)
        {
            case SqliteConnectionWrapper sqlite:
                sqlite.Close();
                break;
            case MySqlConnectionWrapper mysql:
                mysql.Close();
                break;
            case PostgresConnectionWrapper postgres:
                postgres.Close();
                break;
            case InMemoryConnectionWrapper memory:
                memory.Close();
                break;
            default:
                throw new InvalidOperationException("不支持的数据库连接类型");
        }
    }

    /// <summary>
    /// 清空内存数据库所有表数据（保留表结构）
    /// </summary>
    /// <param name="connection">内存数据库连接</param>
    public static void ClearMemoryDatabase(object connection)
    {
        if (connection is InMemoryConnectionWrapper memory)
        {
            memory.ClearAllTables();
        }
        else
        {
            throw new InvalidOperationException("只支持内存数据库的清空操作");
        }
    }

    /// <summary>
    /// 重置内存数据库（删除所有表）
    /// </summary>
    /// <param name="connection">内存数据库连接</param>
    public static void ResetMemoryDatabase(object connection)
    {
        if (connection is InMemoryConnectionWrapper memory)
        {
            memory.ResetDatabase();
        }
        else
        {
            throw new InvalidOperationException("只支持内存数据库的重置操作");
        }
    }

    /// <summary>
    /// 获取内存数据库统计信息
    /// </summary>
    /// <param name="connection">内存数据库连接</param>
    /// <returns>统计信息</returns>
    public static DatabaseStatistics GetMemoryDatabaseStatistics(object connection)
    {
        if (connection is InMemoryConnectionWrapper memory)
        {
            return memory.GetStatistics();
        }
        else
        {
            throw new InvalidOperationException("只支持内存数据库的统计操作");
        }
    }

    /// <summary>
    /// 把语言侧字典实参规范化为 Dapper 能识别的命名参数表。
    /// </summary>
    /// <remarks>
    /// 语言字典在宿主侧是 <c>Dictionary&lt;object, object?&gt;</c>，Dapper 只认
    /// <c>IDictionary&lt;string, object&gt;</c> 或匿名对象的公共属性；直接透传会被当成
    /// "属性是 Key/Value/Count 的对象"，报 <c>Must add values for the following parameters</c>。
    /// 这里统一键为字符串，并对嵌套字典/列表递归规范化。非字典实参（宿主匿名对象等）保持原样。
    /// </remarks>
    private static object? NormalizeParameters(object? parameters, string methodName)
    {
        if (parameters is null)
            return null;

        if (parameters is not IDictionary dictionary)
            return parameters;

        var result = new Dictionary<string, object?>();
        foreach (var key in dictionary.Keys)
        {
            if (key is null)
                throw new ArgumentException($"{methodName} 的 parameters 键不能为 null", nameof(parameters));
            result[key.ToString() ?? string.Empty] = NormalizeParameterValue(dictionary[key]);
        }

        return result;
    }

    private static object? NormalizeParameterValue(object? value)
    {
        return value switch
        {
            null => null,
            IDictionary dictionary => NormalizeParameters(dictionary, "parameters"),
            IList list => list.Cast<object?>().Select(NormalizeParameterValue).ToList(),
            _ => value
        };
    }

    /// <summary>
    /// 校验 ORM 实体实参：只接受宿主 CLR 实体，语言侧的字典/列表/类实例给出可捕获的参数错误。
    /// </summary>
    private static void ValidateOrmEntity(object? entity, string methodName)
    {
        if (entity is null)
            throw new ArgumentException($"{methodName} 的 entity 不能为 null", nameof(entity));

        var type = entity.GetType();
        var isLanguageValue = type == typeof(object) || IsLanguageCarriedType(type);

        if (isLanguageValue || entity is IDictionary || (entity is IEnumerable && entity is not string))
        {
            throw new ArgumentException(
                $"{methodName} 的 entity 必须是宿主 CLR 实体对象（带 [Table]/[Key] 标注的 C# 类实例）；" +
                "语言侧的字典、列表与类实例没有 CLR 属性映射，请改用 ExecuteNonQuery 配合 SQL",
                nameof(entity));
        }

        if (type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Length == 0)
        {
            throw new ArgumentException(
                $"{methodName} 的实体类型 {type.FullName} 没有公共实例属性，ORM 无法映射列",
                nameof(entity));
        }
    }

    /// <summary>
    /// 判断类型是否由语言运行时承载。解释器/VM 的语言值来自这几个程序集，
    /// IL 编译出的类继承其中的运行时基类，因此要沿继承链检查；它们都没有 ORM 需要的 CLR 属性标注。
    /// 注意不能用命名空间前缀判断——宿主测试工程也叫 <c>Old8Lang.Tests.*</c>。
    /// </summary>
    private static bool IsLanguageCarriedType(Type type)
    {
        if (type.Assembly.IsDynamic)
            return true;

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Assembly.GetName().Name is "Old8Lang.Runtime" or "Old8Lang.Syntax"
                or "Old8Lang.Interpreter" or "Old8Lang.Compiler" or "Old8Lang.VirtualMachine")
                return true;
        }

        return false;
    }

    /// <summary>
    /// 校验 ORM 查询的类型实参：只接受宿主 System.Type。
    /// </summary>
    private static Type RequireEntityType(object? entityType, string methodName)
    {
        if (entityType is Type type)
            return type;

        throw new ArgumentException(
            $"{methodName} 的 entityType 必须是宿主 System.Type（C# 的 typeof(Entity)）；" +
            "语言侧的字符串类型名与 TypeLangValue 都不是 CLR 类型，无法映射带 [Table]/[Key] 标注的实体，" +
            "该入口仅供宿主 C# 调用",
            nameof(entityType));
    }
}