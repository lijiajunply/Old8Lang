using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Instructions.Main.</summary>
public partial class VirtualMachine
{

    /// <summary>
    /// 检查函数类型匹配
    /// 规则：
    /// - 基本 function 类型兼容任何函数类型
    /// - 泛型函数类型 function<...> 需要检查参数数量和类型匹配
    /// - 最后一个泛型参数是返回类型，前面的是参数类型
    /// </summary>
    private bool CheckFunctionTypeMatch(string expectedType, object? val)
    {
        // 值必须是函数类型
        if (val is not FunctionMetadata and not ClosureValue)
        {
            return false;
        }

        // 获取实际的函数元数据
        var func = val is ClosureValue closure ? closure.Function : (FunctionMetadata)val;

        // 如果期望类型是基本 function（无泛型参数），兼容任何函数
        if (!expectedType.Contains('<'))
        {
            return true;
        }

        // 获取实际函数的类型字符串
        var actualType = GetFunctionTypeString(func);

        // 如果实际类型是基本 function（无泛型参数），在宽松模式下允许
        // 因为实际函数可能没有完整的类型注解
        if (!actualType.Contains('<'))
        {
            return true;
        }

        // 解析期望类型的泛型参数
        var expectedParams = ParseFunctionTypeParams(expectedType);
        var actualParams = ParseFunctionTypeParams(actualType);

        if (expectedParams == null || actualParams == null)
        {
            return false;
        }

        // 检查参数数量是否匹配
        if (expectedParams.Length != actualParams.Length)
        {
            return false;
        }

        // 检查每个类型参数是否兼容
        for (int i = 0; i < expectedParams.Length; i++)
        {
            var expectedParam = expectedParams[i].Trim();
            var actualParam = actualParams[i].Trim();

            // 比较类型名称是否相同（忽略大小写）
            if (!AreTypeNamesCompatible(expectedParam, actualParam))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 检查两个类型名称是否兼容
    /// </summary>
    private bool AreTypeNamesCompatible(string expectedType, string actualType)
    {
        // 完全匹配（忽略大小写）
        if (expectedType.Equals(actualType, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // any 类型兼容任何类型
        if (expectedType.Equals("any", StringComparison.OrdinalIgnoreCase) ||
            expectedType.Equals("object", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // int 可以隐式转换为 double
        if (expectedType.Equals("double", StringComparison.OrdinalIgnoreCase) &&
            actualType.Equals("int", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 处理可空类型
        if (expectedType.EndsWith("?"))
        {
            var baseExpected = expectedType.Substring(0, expectedType.Length - 1);
            if (actualType.Equals("null", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return AreTypeNamesCompatible(baseExpected, actualType);
        }

        // 处理泛型类型（递归检查）
        if (expectedType.Contains('<') && actualType.Contains('<'))
        {
            var expectedBase = expectedType.Substring(0, expectedType.IndexOf('<'));
            var actualBase = actualType.Substring(0, actualType.IndexOf('<'));

            if (!expectedBase.Equals(actualBase, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var expectedArgs = ParseFunctionTypeParams(expectedType);
            var actualArgs = ParseFunctionTypeParams(actualType);

            if (expectedArgs == null || actualArgs == null || expectedArgs.Length != actualArgs.Length)
            {
                return false;
            }

            for (int i = 0; i < expectedArgs.Length; i++)
            {
                if (!AreTypeNamesCompatible(expectedArgs[i].Trim(), actualArgs[i].Trim()))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// 解析函数类型的泛型参数
    /// 例如: "function<int, string, bool>" -> ["int", "string", "bool"]
    /// </summary>
    private string[]? ParseFunctionTypeParams(string functionType)
    {
        var genericStart = functionType.IndexOf('<');
        if (genericStart < 0)
        {
            return null;
        }

        var genericEnd = FindMatchingBracket(functionType, genericStart);
        if (genericEnd < 0)
        {
            return null;
        }

        var paramsPart = functionType.Substring(genericStart + 1, genericEnd - genericStart - 1);
        return SplitGenericArgs(paramsPart);
    }

    /// <summary>
    /// 查找匹配的右尖括号
    /// </summary>
    private int FindMatchingBracket(string text, int startIndex)
    {
        int depth = 0;
        for (int i = startIndex; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>') depth--;
            if (depth == 0) return i;
        }
        return -1;
    }

    private string[] SplitGenericArgs(string args)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == '<') depth++;
            else if (args[i] == '>') depth--;
            else if (args[i] == ',' && depth == 0)
            {
                result.Add(args.Substring(start, i - start));
                start = i + 1;
            }
        }

        result.Add(args.Substring(start));
        return [.. result];
    }

    /// <summary>
    /// 分割特化类型参数（使用下划线分隔，但要考虑嵌套的 <> 括号）
    /// 例如：Wrapper<T>_int -> ["Wrapper<T>", "int"]
    /// </summary>
    private string[] SplitSpecializedTypeArgs(string args)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == '<') depth++;
            else if (args[i] == '>') depth--;
            else if (args[i] == '_' && depth == 0)
            {
                result.Add(args.Substring(start, i - start));
                start = i + 1;
            }
        }

        result.Add(args.Substring(start));
        return [.. result];
    }

    /// <summary>
    /// 检查字符串中是否包含顶层的指定字符（不在尖括号内）
    /// </summary>
    private bool ContainsTopLevelChar(string str, char c)
    {
        int depth = 0;
        foreach (var ch in str)
        {
            if (ch == '<') depth++;
            else if (ch == '>') depth--;
            else if (ch == c && depth == 0) return true;
        }
        return false;
    }

    /// <summary>
    /// 按顶层的指定字符分割字符串（不分割尖括号内的字符）
    /// </summary>
    private string[] SplitTopLevel(string str, char separator)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < str.Length; i++)
        {
            if (str[i] == '<') depth++;
            else if (str[i] == '>') depth--;
            else if (str[i] == separator && depth == 0)
            {
                result.Add(str.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        result.Add(str.Substring(start).Trim());
        return [.. result];
    }

    private bool CheckCustomType(string typeName, object? val, string? sourceFile = null,
        BytecodeFile? definingFile = null)
    {
        // 类型化 catch：catch 块按语言错误类型名匹配（如 catch (ZeroDivisionError e)），
        // 与解释器的 IsMatch 一致，按异常类型自身的继承链比较。
        if (val is AST.Expression.Intermediates.ErrorLangValue errorValue)
        {
            val = errorValue.Exception;
        }

        if (val is Old8Exception languageError)
        {
            var normalizedErrorType = typeName.TrimEnd('?');
            for (var t = languageError.GetType(); t is not null; t = t.BaseType)
            {
                if (t.Name == normalizedErrorType || t.FullName == normalizedErrorType)
                    return true;
            }

            return false;
        }

        if (val is BytecodeObjectInstance instance)
        {
            var visibleClassMatch = TryMatchVisibleUserClass(instance, typeName, sourceFile, definingFile);
            if (visibleClassMatch.HasValue)
                return visibleClassMatch.Value;

            // 规范化类型名称：去掉可空标记进行比较
            // 例如：Container$int? 和 Container$int 应该匹配
            var normalizedTypeName = typeName.TrimEnd('?');
            var normalizedInstanceName = instance.ClassName.TrimEnd('?');

            // 直接比较类名（忽略可空标记）
            if (normalizedInstanceName == normalizedTypeName) return true;

            // 预计算的可赋值类型集合（类自身、父类链、实现的接口、递归父 Mixin）。
            // CheckTypeMatch(VmValue) 已经走这条快路径，参数校验走 object 重载时也必须一致，
            // 否则父 Mixin 的方法、父接口的默认方法都拿不到 this（误报「期望 Mixin，但得到类」）。
            if (instance.Layout is { } layout &&
                (layout.IsAssignableTo(normalizedTypeName) || layout.IsAssignableTo(typeName)))
            {
                return true;
            }

            // 处理泛型类型：将 ClassName<T1, T2> 格式转换为 ClassName$T1_T2 格式进行比较
            var normalizedGenericTypeName = NormalizeGenericTypeName(typeName).TrimEnd('?');
            var normalizedGenericInstanceName = NormalizeGenericTypeName(instance.ClassName).TrimEnd('?');
            if (normalizedGenericInstanceName == normalizedGenericTypeName) return true;

            // Check inheritance
            var classMetadata = instance.Metadata ?? _bytecodeFile.Classes
                .FirstOrDefault(m => m.Name == instance.ClassName || m.Name == normalizedInstanceName);
            if (classMetadata == null)
                return false;

            var classFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
            foreach (var metadata in GetClassHierarchy(classMetadata, classFile))
            {
                var metadataName = metadata.Name.TrimEnd('?');
                if (metadataName == normalizedTypeName) return true;
                if (metadataName == normalizedGenericTypeName) return true;
                if (metadata.InterfaceNames.Contains(typeName)) return true; // Check interfaces
                if (metadata.Mixins.Contains(typeName)) return true; // Check mixins
                if (metadata.BaseClassName != null && metadata.BaseClassName.TrimEnd('?') == normalizedTypeName) return true;
            }
        }

        // 检查枚举类型
        if (val is AST.Expression.Value.EnumLangValue enumValue)
        {
            return enumValue.EnumTypeName == typeName;
        }

        return false;
    }

    /// <summary>
    /// 将泛型类型名称从 ClassName<T1, T2> 格式转换为 ClassName$T1_T2 格式
    /// </summary>
    private string NormalizeGenericTypeName(string typeName)
    {
        if (!typeName.Contains('<'))
            return typeName;

        var genericStart = typeName.IndexOf('<');
        var genericEnd = typeName.LastIndexOf('>');

        if (genericStart > 0 && genericEnd > genericStart)
        {
            var baseName = typeName.Substring(0, genericStart);
            var typeArgs = typeName.Substring(genericStart + 1, genericEnd - genericStart - 1);

            // 分割类型参数（考虑嵌套泛型）
            var typeArgList = SplitGenericArgs(typeArgs);
            var normalizedTypeArgs = typeArgList.Select(arg => NormalizeGenericTypeName(arg.Trim())).ToArray();

            return $"{baseName}${string.Join("_", normalizedTypeArgs)}";
        }

        return typeName;
    }

    private List<object?> ConvertToList(object? value)
    {
        if (value == null) return [];
        if (value is List<object?> list) return list;
        if (value is IEnumerable enumerable and not string)
        {
            return [.. enumerable.Cast<object?>()];
        }

        return [value];
    }

    private object?[] ConvertToArray(object? value)
    {
        if (value == null) return [];
        if (value is object?[] arr) return arr;
        if (value is List<object?> listObj) return [.. listObj];
        return value is IEnumerable enumerable and not string ? [.. enumerable.Cast<object?>()] : ([value]);
    }
}
