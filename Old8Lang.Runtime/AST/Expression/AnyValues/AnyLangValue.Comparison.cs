using System.Text;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Expression.AnyValues;

public partial class AnyLangValue
{
    #region 比较运算符重载

    public override int GetHashCode()
    {
        if (Metadata.IsRecord)
            return RecordRuntime.Hash(this);
        return base.GetHashCode();
    }

    /// <summary>
    /// 相等比较运算符重载
    /// 查找 _eq 方法，如果不存在则使用引用相等比较
    /// </summary>
    public override bool Equal(LangValueType? otherValueType)
    {
        if (Metadata.IsRecord)
            return RecordRuntime.Equals(this, otherValueType);
        if (otherValueType is null or NullLangValue)
            return false;

        var result = CallOperatorOverloadMethod("_eq", otherValueType);
        if (result is not null)
        {
            // 将结果转换为布尔值
            if (result is BoolLangValue boolValue)
                return boolValue.Value;

            throw new TypeError(this, "Bool", result.GetType().Name,
                $"运算符重载方法 '_eq' 必须返回 bool 类型，但实际返回了 '{result.GetType().Name}'");
        }

        // 如果没有重载方法，使用引用相等比较
        return ReferenceEquals(this, otherValueType);
    }

    /// <summary>
    /// 小于比较运算符重载
    /// 查找 _lt 方法，如果不存在则抛出错误
    /// </summary>
    public override bool Less(LangValueType? otherValue)
    {
        if (otherValue is null)
            throw new InvalidOperationError(this, "无法与 null 进行小于比较");

        var result = CallOperatorOverloadMethod("_lt", otherValue);
        if (result is not null)
        {
            if (result is BoolLangValue boolValue)
                return boolValue.Value;

            throw new TypeError(this, "Bool", result.GetType().Name,
                $"运算符重载方法 '_lt' 必须返回 bool 类型，但实际返回了 '{result.GetType().Name}'");
        }

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持小于比较操作（未定义 _lt 方法）");
    }

    /// <summary>
    /// 大于比较运算符重载
    /// 查找 _gt 方法，如果不存在则抛出错误
    /// </summary>
    public override bool Greater(LangValueType? otherValue)
    {
        if (otherValue is null)
            throw new InvalidOperationError(this, "无法与 null 进行大于比较");

        var result = CallOperatorOverloadMethod("_gt", otherValue);
        if (result is not null)
        {
            if (result is BoolLangValue boolValue)
                return boolValue.Value;

            throw new TypeError(this, "Bool", result.GetType().Name,
                $"运算符重载方法 '_gt' 必须返回 bool 类型，但实际返回了 '{result.GetType().Name}'");
        }

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持大于比较操作（未定义 _gt 方法）");
    }

    /// <summary>
    /// 小于等于比较运算符重载
    /// 查找 _le 方法，如果不存在则抛出错误
    /// </summary>
    public override bool LessEqual(LangValueType? otherValue)
    {
        if (otherValue is null)
            throw new InvalidOperationError(this, "无法与 null 进行小于等于比较");

        var result = CallOperatorOverloadMethod("_le", otherValue);
        if (result is not null)
        {
            if (result is BoolLangValue boolValue)
                return boolValue.Value;

            throw new TypeError(this, "Bool", result.GetType().Name,
                $"运算符重载方法 '_le' 必须返回 bool 类型，但实际返回了 '{result.GetType().Name}'");
        }

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持小于等于比较操作（未定义 _le 方法）");
    }

    /// <summary>
    /// 大于等于比较运算符重载
    /// 查找 _ge 方法，如果不存在则抛出错误
    /// </summary>
    public override bool GreaterEqual(LangValueType? otherValue)
    {
        if (otherValue is null)
            throw new InvalidOperationError(this, "无法与 null 进行大于等于比较");

        var result = CallOperatorOverloadMethod("_ge", otherValue);
        if (result is not null)
        {
            if (result is BoolLangValue boolValue)
                return boolValue.Value;

            throw new TypeError(this, "Bool", result.GetType().Name,
                $"运算符重载方法 '_ge' 必须返回 bool 类型，但实际返回了 '{result.GetType().Name}'");
        }

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持大于等于比较操作（未定义 _ge 方法）");
    }
    #endregion
}
