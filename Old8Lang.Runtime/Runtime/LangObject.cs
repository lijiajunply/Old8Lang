using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Runtime;

/// <summary>
/// Old8Lang IL 模式下所有自定义类的基类
/// 提供运算符重载的基础支持
/// </summary>
public abstract class LangObject
{
    #region 算术运算符重载

    /// <summary>
    /// 加法运算符重载 (_add)
    /// </summary>
    public virtual object _add(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持加法操作（未定义 _add 方法）");
    }

    /// <summary>
    /// 减法运算符重载 (_sub)
    /// </summary>
    public virtual object _sub(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持减法操作（未定义 _sub 方法）");
    }

    /// <summary>
    /// 乘法运算符重载 (_mul)
    /// </summary>
    public virtual object _mul(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持乘法操作（未定义 _mul 方法）");
    }

    /// <summary>
    /// 除法运算符重载 (_div)
    /// </summary>
    public virtual object _div(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持除法操作（未定义 _div 方法）");
    }

    /// <summary>
    /// 取模运算符重载 (_mod)
    /// </summary>
    public virtual object _mod(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持取模操作（未定义 _mod 方法）");
    }

    /// <summary>
    /// 幂运算符重载 (_pow)
    /// </summary>
    public virtual object _pow(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持幂运算（未定义 _pow 方法）");
    }

    #endregion

    #region 一元运算符重载

    /// <summary>
    /// 一元负号运算符重载 (_neg)
    /// </summary>
    public virtual object _neg()
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持一元负号操作（未定义 _neg 方法）");
    }

    /// <summary>
    /// 逻辑非运算符重载 (_not)
    /// </summary>
    public virtual bool _not()
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持逻辑非操作（未定义 _not 方法）");
    }

    #endregion

    #region 比较运算符重载

    /// <summary>
    /// 相等比较运算符重载 (_eq)
    /// 未定义时回退到引用相等，与解释器及 VM 语义一致
    /// </summary>
    public virtual bool _eq(object? other)
    {
        if (RecordRuntime.TryGetIlRecord(GetType(), out _) && other is LangObject right)
            return RecordRuntime.LangObjectEquals(this, right);
        return ReferenceEquals(this, other);
    }

    /// <summary>
    /// 小于比较运算符重载 (_lt)
    /// </summary>
    public virtual bool _lt(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持小于比较（未定义 _lt 方法）");
    }

    /// <summary>
    /// 大于比较运算符重载 (_gt)
    /// </summary>
    public virtual bool _gt(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持大于比较（未定义 _gt 方法）");
    }

    /// <summary>
    /// 小于等于比较运算符重载 (_le)
    /// </summary>
    public virtual bool _le(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持小于等于比较（未定义 _le 方法）");
    }

    /// <summary>
    /// 大于等于比较运算符重载 (_ge)
    /// </summary>
    public virtual bool _ge(object? other)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持大于等于比较（未定义 _ge 方法）");
    }

    #endregion

    #region 索引运算符重载

    /// <summary>
    /// 获取索引运算符重载 (_getitem)
    /// </summary>
    public virtual object _getitem(object? index)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持索引访问（未定义 _getitem 方法）");
    }

    /// <summary>
    /// 设置索引运算符重载 (_setitem)
    /// </summary>
    public virtual void _setitem(object? index, object? value)
    {
        throw new InvalidOperationError(new SourcePosition(), $"类型 '{GetType().Name}' 不支持索引赋值（未定义 _setitem 方法）");
    }

    #endregion

    #region CLR 互操作与辅助

    /// <summary>
    /// 重写 object.Equals 使动态 object 比较与集合查找自动走 _eq
    /// </summary>
    public override bool Equals(object? obj)
    {
        return obj is not null && _eq(obj);
    }

    public override int GetHashCode()
    {
        return RecordRuntime.TryGetIlRecord(GetType(), out _)
            ? RecordRuntime.LangObjectHash(this)
            : base.GetHashCode();
    }

    public override string ToString()
    {
        return RecordRuntime.TryGetIlRecord(GetType(), out _) ||
               Old8Lang.Execution.UnionRuntime.TryGetIlUnion(GetType(), out _)
            ? RecordRuntime.LangObjectToString(this)
            : base.ToString() ?? GetType().Name;
    }

    /// <summary>
    /// 空安全的相等比较入口，与解释器/VM 的 null 比较语义保持一致
    /// </summary>
    public static bool SafeEquals(LangObject? left, object? right)
    {
        if (left is null)
            return right is null;
        if (right is null)
            return false;
        return left._eq(right);
    }

    /// <summary>
    /// 校验运算符重载方法的动态返回值必须为 bool
    /// </summary>
    public static bool EnsureBoolResult(object? value, string methodName)
    {
        if (value is bool b)
            return b;
        if (value is BoolLangValue bv)
            return bv.Value;
        throw new TypeError(new SourcePosition(), "Bool", value?.GetType().Name ?? "Null",
            $"运算符重载方法 '{methodName}' 必须返回 bool 类型，但实际返回了 '{value?.GetType().Name ?? "null"}'");
    }

    /// <summary>
    /// 动态操作数的一元逻辑非入口（支持 bool / BoolLangValue / LangObject._not）
    /// </summary>
    public static bool DynamicLogicalNot(object? operand)
    {
        return operand switch
        {
            LangObject langObj => langObj._not(),
            bool b => !b,
            BoolLangValue bv => !bv.Value,
            _ => throw new InvalidOperationError(new SourcePosition(), "NOT运算符只支持布尔类型或定义了 _not 方法的类")
        };
    }

    #endregion
}
