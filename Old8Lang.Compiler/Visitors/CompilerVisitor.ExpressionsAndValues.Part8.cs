using System.Collections;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from CompilerVisitor.ExpressionsAndValues.Part4.</summary>
partial class CompilerVisitor
{

    private Type EmitLangListItemCore(LangListItem node)
    {

        var listType = node.ListId.Accept(new TypeInferenceVisitor(local));

        if (listType == typeof(string))
        {
            // 处理字符串索引访问。负索引由 IlIndexHelper 归一化（-1 表示最后一个字符）。
            node.ListId.Accept(this); // 加载字符串
            node.EmitIntIndex(ilGenerator, local); // 加载索引
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetStringChar))!);
            return typeof(char);
        }
        else if (listType!.IsGenericType && listType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            // 处理Dictionary<TKey, TValue>类型的字典索引访问
            node.ListId.Accept(this); // 加载字典
            node.Key.Accept(this); // 加载键

            // 获取字典的泛型参数
            var genericArgs = listType.GetGenericArguments();
            var dictKeyType = genericArgs[0];

            // 确保键类型匹配
            var keyType = node.Key.Accept(new TypeInferenceVisitor(local));
            if (keyType != dictKeyType)
            {
                if (dictKeyType.IsValueType && !keyType!.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, dictKeyType);
                }
                else if (!dictKeyType.IsValueType && keyType!.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, keyType);
                }
            }

            // 原生字典读取：缺失键要抛语言 KEY_ERROR（而不是 CLR KeyNotFoundException）。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDictionaryItem))!);
            var dictValueType = genericArgs[1];
            if (dictValueType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, dictValueType);
                return dictValueType;
            }

            return typeof(object);
        }
        else if (listType == typeof(Dictionary<string, object>))
        {
            // 处理Dictionary<string, object>类型的字典索引访问
            node.ListId.Accept(this); // 加载字典

            // 处理键
            if (node.Key is StringLangValue stringKey)
            {
                // 键是字符串字面量，直接加载字符串值
                ilGenerator.Emit(OpCodes.Ldstr, stringKey.Value);
            }
            else
            {
                // 键不是字符串字面量，加载并转换为字符串
                node.Key.Accept(this);
                var keyType = node.Key.Accept(new TypeInferenceVisitor(local));
                if (keyType != typeof(string))
                {
                    // 如果键不是字符串类型，转换为字符串
                    ilGenerator.Emit(OpCodes.Call, typeof(Convert).GetMethod("ToString", [typeof(object)])!);
                }
            }

            // 原生字典读取：缺失键统一抛语言 KEY_ERROR。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDictionaryItem))!);
            return typeof(object);
        }
        else if (listType.IsArray)
        {
            // 处理数组索引访问（负索引 -1 表示最后一个元素）
            node.ListId.Accept(this); // 加载数组
            node.EmitIntIndex(ilGenerator, local); // 加载索引
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetArrayItem))!);
            var arrayElementType = listType.GetElementType() ?? typeof(object);
            if (arrayElementType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, arrayElementType);
            }
            else if (arrayElementType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, arrayElementType);
            }

            return arrayElementType;
        }
        else if (listType.IsGenericType && listType.GetGenericTypeDefinition() == typeof(List<>))
        {
            // 处理List<T>索引访问。索引器经非泛型 IList 调用，负索引由 IlIndexHelper 归一化，
            // 避免 List<int> / List<object> 的泛型实例与静态类型不一致时解析错误。
            node.ListId.Accept(this); // 加载List
            node.EmitIntIndex(ilGenerator, local); // 加载索引
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetListItem))!);

            var elementType = listType.GetGenericArguments()[0];
            if (elementType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, elementType);
            }
            else if (elementType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, elementType);
            }

            return elementType;
        }
        else if (listType.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // ValueTuple 索引访问
            node.ListId.Accept(this);

            if (node.Key is ILiteralSyntax { Kind: LiteralKind.Int, LiteralValue: int intLiteral })
            {
                // 常量索引：编译期能确认下标范围。范围内优化为字段访问；
                // 越界时改为运行期发越界检查，抛可被 try/catch 捕获的 INDEX_ERROR，
                // 而不是在编译期抛宿主 InvalidOperationException。
                var tupleLength = Old8Lang.Runtime.IlSupport.IlIndexHelper.GetValueTupleLength(listType);
                var normalized = intLiteral < 0 ? intLiteral + tupleLength : intLiteral;
                if (normalized >= 0 && normalized < tupleLength)
                {
                    Old8Lang.AST.Expression.OperationHelpers.DotOperatorILHelper.GenerateValueTupleItemAccess(
                        ilGenerator, listType, normalized);
                    return node.GetValueTupleElementType(listType, normalized) ?? typeof(object);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Box, listType);
                    ilGenerator.Emit(OpCodes.Ldc_I4, intLiteral);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.IlSupport.IlIndexHelper).GetMethod(
                            nameof(Old8Lang.Runtime.IlSupport.IlIndexHelper.GetTupleItem))!);
                    return typeof(object);
                }
            }
            else
            {
                // 变量索引，装箱为 ITuple 并经 IlIndexHelper 归一化下标
                ilGenerator.Emit(OpCodes.Box, listType);
                node.EmitIntIndex(ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetTupleItem))!);
                return typeof(object);
            }
        }
        else if (typeof(ILangList).IsAssignableFrom(listType) && listType != typeof(DictionaryLangValue))
        {
            node.ListId.Accept(this);
            node.EmitIntIndex(ilGenerator, local);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetObjectItem))!);
            return typeof(object);
        }
        else if (listType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(listType))
        {
            node.ListId.Accept(this);
            node.Key.Accept(this);
            var keyType = node.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (keyType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, keyType);
            }

            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._getitem))!);

            var itemReturnType = TypeInferenceVisitor.ResolveOperatorReturnType(listType, "_getitem", local);
            if (itemReturnType != typeof(object))
            {
                ilGenerator.Emit(itemReturnType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, itemReturnType);
            }

            return itemReturnType;
        }
        else if (listType == typeof(object) || listType == typeof(LangValueType))
        {
            // 静态类型为 object：运行期按字典 / 列表 / 数组 / 元组 / 字符串分派。
            node.ListId.Accept(this);
            node.Key.Accept(this);
            var keyType = node.Key.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (keyType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, keyType);
            }
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDynamicObjectItem))!);
            return typeof(object);
        }
        else if (listType == typeof(DictionaryLangValue))
        {
            // 处理 DictionaryLangValue 类型的索引访问。
            // 键必须在语言值层面传递（Get 的形参是 LangValueType），
            // 结果再还原成原生对象，才能与索引读取的静态类型 object 保持一致；
            // 之前直接把原始 string/int 当作 LangValueType 传入，会生成无效 IL。
            node.ListId.Accept(this); // 加载字典
            IlValueBridge.EmitLoadWrapped(node.Key, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(DictionaryLangValue).GetMethod(nameof(DictionaryLangValue.Get))!);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Unwrap))!);
            return typeof(object);
        }
        else
        {
            throw new InvalidOperationError(node, "不支持的集合类型: " + (listType?.Name ?? "null"));
        }
    }
}
