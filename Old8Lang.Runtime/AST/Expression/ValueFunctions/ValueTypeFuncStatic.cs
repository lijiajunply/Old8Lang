using Old8Lang.AST.Expression.Value;

namespace Old8Lang.AST.Expression.ValueFunctions;

/// <summary>
/// LangValueType类型的扩展方法类，提供类型转换和基本操作功能
/// </summary>
[Serializable]
public static class ValueTypeFuncStatic
{
    extension(LangValueType type)
    {
        /// <summary>
        /// 将值转换为整数类型
        /// </summary>
        /// <returns>转换后的整数类型值</returns>
        public IntLangValue ToInt() => LangValueConversion.ToInt(type);

        /// <summary>
        /// 将值转换为浮点数类型
        /// </summary>
        /// <returns>转换后的浮点数类型值</returns>
        public DoubleLangValue ToDouble() => LangValueConversion.ToDouble(type);

        /// <summary>
        /// 将值转换为布尔类型
        /// </summary>
        /// <returns>转换后的布尔类型值</returns>
        public BoolLangValue ToBool() => LangValueConversion.ToBool(type);

        /// <summary>
        /// 将值转换为字符类型
        /// </summary>
        /// <returns>转换后的字符类型值</returns>
        public CharLangValue ToChar() => LangValueConversion.ToChar(type);

        /// <summary>
        /// 将值转换为列表类型
        /// </summary>
        /// <returns>转换后的列表类型值</returns>
        public ListLangValue ToList()
        {
            if (type is ListLangValue listValue)
            {
                return listValue;
            }

            if (type is NullLangValue)
            {
                return new ListLangValue(new List<LangExpression>());
            }

            throw new FormatException($"Cannot convert {type.GetType().Name} to list");
        }

        /// <summary>
        /// 将值转换为数组类型
        /// </summary>
        /// <returns>转换后的数组类型值</returns>
        public ArrayLangValue ToArray()
        {
            if (type is ArrayLangValue arrayValue)
            {
                return arrayValue;
            }

            if (type is NullLangValue)
            {
                return new ArrayLangValue(new List<LangValueType>());
            }

            if (type is ListLangValue listValue)
            {
                return new ArrayLangValue(listValue.GetItems());
            }

            throw new FormatException($"Cannot convert {type.GetType().Name} to array");
        }

        /// <summary>
        /// 将值转换为元组类型
        /// </summary>
        /// <returns>转换后的元组类型值</returns>
        public TupleLangValue ToTuple()
        {
            if (type is TupleLangValue tupleValue)
            {
                return tupleValue;
            }

            if (type is NullLangValue)
            {
                return new TupleLangValue(new LangId("null"), new LangId("null"));
            }

            throw new FormatException($"Cannot convert {type.GetType().Name} to tuple");
        }

        /// <summary>
        /// 将值转换为类型对象
        /// </summary>
        /// <returns>表示当前值类型的TypeLangValue</returns>
        public TypeLangValue ToType()
        {
            return new TypeLangValue(type.TypeToString());
        }

        /// <summary>
        /// 将值转换为字符串表示
        /// </summary>
        /// <returns>值的字符串表示</returns>
        public StringLangValue ToStr()
        {
            return new StringLangValue(type.ToDisplayString());
        }

        /// <summary>
        /// 获取值的哈希码
        /// </summary>
        /// <returns>值的哈希码</returns>
        public IntLangValue ToHash()
        {
            return new IntLangValue(type.GetHashCode());
        }

        /// <summary>
        /// 比较当前值与另一个值是否相等
        /// </summary>
        /// <param name="otherValue">要比较的另一个值</param>
        /// <returns>比较结果，相等返回true，否则返回false</returns>
        public BoolLangValue Equal(LangValueType otherValue)
        {
            return new BoolLangValue(type.Equal(otherValue));
        }

        public BoolLangValue EqualsTo(LangValueType otherValue)
        {
            return new BoolLangValue(type.Equal(otherValue));
        }
    }
}