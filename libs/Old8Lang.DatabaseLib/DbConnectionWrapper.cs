using System.Data;
using System.Data.Common;
using Dapper;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// 数据库连接包装器基类：各提供程序共享连接、查询、事务与资源释放规则。
/// </summary>
public abstract class DbConnectionWrapper<TConnection>(TConnection connection) : IDisposable
    where TConnection : DbConnection
{
    private readonly TConnection _connection = connection;
    private bool _disposed;

    /// <summary>
    /// 打开连接
    /// </summary>
    public void Open()
    {
        EnsureConnectionOpen();
    }

    /// <summary>
    /// 关闭连接
    /// </summary>
    public void Close()
    {
        _connection.Close();
    }

    /// <summary>
    /// 执行查询并返回结果
    /// </summary>
    public IEnumerable<dynamic> Query(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.Query(sql, parameters);
    }

    /// <summary>
    /// 执行查询并返回强类型结果
    /// </summary>
    public IEnumerable<T> Query<T>(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.Query<T>(sql, parameters);
    }

    /// <summary>
    /// 执行非查询 SQL 语句
    /// </summary>
    public int Execute(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.Execute(sql, parameters);
    }

    /// <summary>
    /// 执行查询并返回单个结果
    /// </summary>
    public object ExecuteScalar(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.ExecuteScalar(sql, parameters)!;
    }

    /// <summary>
    /// 执行查询并返回强类型单个结果
    /// </summary>
    public T ExecuteScalar<T>(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.ExecuteScalar<T>(sql, parameters)!;
    }

    /// <summary>
    /// 查询单个记录
    /// </summary>
    public dynamic? QueryFirst(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.QueryFirst(sql, parameters);
    }

    /// <summary>
    /// 查询单个强类型记录
    /// </summary>
    public T? QueryFirst<T>(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.QueryFirst<T>(sql, parameters);
    }

    /// <summary>
    /// 查询单个记录或返回默认值
    /// </summary>
    public dynamic? QueryFirstOrDefault(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.QueryFirstOrDefault(sql, parameters);
    }

    /// <summary>
    /// 查询单个强类型记录或返回默认值
    /// </summary>
    public T? QueryFirstOrDefault<T>(string sql, object? parameters = null)
    {
        EnsureConnectionOpen();
        return _connection.QueryFirstOrDefault<T>(sql, parameters);
    }

    /// <summary>
    /// 开始事务，返回提供程序无关的事务对象
    /// </summary>
    protected DbTransaction BeginTransactionCore()
    {
        EnsureConnectionOpen();
        return _connection.BeginTransaction();
    }

    /// <summary>
    /// 批量插入
    /// </summary>
    public int BulkInsert<T>(IEnumerable<T> entities, string tableName)
    {
        EnsureConnectionOpen();
        return _connection.Execute($"INSERT INTO {tableName} VALUES (@Value)", entities);
    }

    private void EnsureConnectionOpen()
    {
        if (_connection.State != ConnectionState.Open)
        {
            _connection.Open();
        }
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _connection?.Dispose();
            _disposed = true;
        }
    }
}