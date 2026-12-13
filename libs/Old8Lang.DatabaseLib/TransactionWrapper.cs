using System.Data.Common;

namespace Old8Lang.DatabaseLib;

/// <summary>
/// 事务包装器基类：各提供程序共享提交、回滚与资源释放规则。
/// </summary>
public abstract class TransactionWrapper(DbTransaction transaction) : IDisposable
{
    private readonly DbTransaction _transaction = transaction;
    private bool _disposed;

    /// <summary>
    /// 提交事务
    /// </summary>
    public void Commit()
    {
        _transaction.Commit();
    }

    /// <summary>
    /// 回滚事务
    /// </summary>
    public void Rollback()
    {
        _transaction.Rollback();
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _transaction?.Dispose();
            _disposed = true;
        }
    }
}