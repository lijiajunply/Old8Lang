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

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    private static Type InferGenericSpreadArgumentType(LangExpression argument, LocalManager local)
    {
        if (argument is SpreadElementExpression spread)
        {
            argument = spread.Expression;
            IReadOnlyList<LangExpression>? elements = argument switch
            {
                ArrayLiteralExpression array => array.Elements,
                ListLiteralExpression list => list.Elements,
                ArrayLangValue array => array.Values,
                ListLangValue list => list.Value,
                _ => null
            };
            if (elements is { Count: > 0 })
            {
                Type? common = null;
                foreach (var element in elements)
                {
                    var elementType = element.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (common is null)
                        common = elementType;
                    else
                    {
                        common = TypeUnifier.FindCommonType(common, elementType);
                        if (common == typeof(object))
                            break;
                    }
                }
                return common ?? typeof(object);
            }

            var collectionType = argument.Accept(new TypeInferenceVisitor(local));
            if (collectionType is { IsArray: true })
                return collectionType.GetElementType() ?? typeof(object);
            return typeof(object);
        }

        return argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
    }

    private void EmitGenericSpreadCall(IReadOnlyList<LangExpression> arguments, IReadOnlyList<NamedArgument>? namedArgs,
        SourcePosition position, string funcName, Dictionary<string, Type> typeMapping)
    {
        var genericFunc = local.GenericFunctions[funcName];
        var specializedMethod = GenericMethodSpecializer.CreateSpecialization(genericFunc, typeMapping, local);
        var parameterIds = genericFunc.Ids ?? [];
        var methodParameters = specializedMethod.GetParameters();
        if (methodParameters.Length != parameterIds.Count)
        {
            throw new InvalidOperationError(position,
                $"泛型函数 '{funcName}' 特化后的形参与声明不一致");
        }

        var parameterTypes = methodParameters.Select(parameter => parameter.ParameterType).ToArray();
        var parameterNames = parameterIds.Select(parameter => parameter.IdName).ToArray();
        var paramsIndex = parameterIds.FindIndex(parameter => parameter.IsParams);
        var hasDefault = new bool[parameterIds.Count];
        var defaults = new object?[parameterIds.Count];
        for (var i = 0; i < parameterIds.Count; i++)
        {
            if (parameterIds[i].IsParams)
                continue;
            if (parameterIds[i].DefaultValue is null)
                continue;
            if (!TryEvaluateSpreadDefault(parameterIds[i].DefaultValue!, out var value))
            {
                throw new InvalidOperationError(parameterIds[i].Position,
                    $"IL 模式实参展开暂不支持非常量默认参数 '{parameterIds[i].IdName}'");
            }
            hasDefault[i] = true;
            defaults[i] = value;
        }

        var candidate = new IlSpreadCallRuntime.Candidate(
            funcName, specializedMethod, parameterTypes, parameterNames, hasDefault, defaults, paramsIndex);

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(CallSpreadRuntime).GetMethod(nameof(CallSpreadRuntime.AddArgument))!;
        foreach (var argument in arguments)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var named = namedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, named.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);

        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, named.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < named.Count; i++)
        {
            var namedArg = named[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, namedArg.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitBoxedArgument(namedArg.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet([candidate]);
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.Invoke))!);

        var returnType = specializedMethod.ReturnType;
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            EmitVoidValueInstance(ilGenerator);
        }
        else if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
    }

    private static List<IlSpreadCallRuntime.Candidate> BuildSpreadCandidates(string name, LocalManager local)
    {
        var candidates = new List<IlSpreadCallRuntime.Candidate>();
        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (key != name && !key.StartsWith($"{name}$", StringComparison.Ordinal))
                continue;
            if (!local.DelegateVar.TryGetValue(key, out var method))
                continue;

            var methodParameters = method.GetParameters();
            if (methodParameters.Length != parameters.Count)
                continue;

            var parameterTypes = methodParameters.Select(parameter => parameter.ParameterType).ToArray();
            var parameterNames = parameters.Select(parameter => parameter.IdName).ToArray();
            var paramsIndex = parameters.FindIndex(parameter => parameter.IsParams);
            var hasDefault = new bool[parameters.Count];
            var defaults = new object?[parameters.Count];

            for (var i = 0; i < parameters.Count; i++)
            {
                if (parameters[i].IsParams)
                    continue;
                if (parameters[i].DefaultValue is null)
                    continue;
                if (!TryEvaluateSpreadDefault(parameters[i].DefaultValue!, out var value))
                {
                    throw new InvalidOperationError(parameters[i].Position,
                        $"IL 模式实参展开暂不支持非常量默认参数 '{parameters[i].IdName}'");
                }
                hasDefault[i] = true;
                defaults[i] = value;
            }

            candidates.Add(new IlSpreadCallRuntime.Candidate(
                name, method, parameterTypes, parameterNames, hasDefault, defaults, paramsIndex));
        }

        return candidates;
    }

    internal static bool TryEvaluateSpreadDefault(LangExpression expression, out object? value)
    {
        switch (expression)
        {
            case IntLangValue intValue:
                value = intValue.Value;
                return true;
            case DoubleLangValue doubleValue:
                value = doubleValue.Value;
                return true;
            case StringLangValue stringValue:
                value = stringValue.Value;
                return true;
            case BoolLangValue boolValue:
                value = boolValue.Value;
                return true;
            case NullLangValue:
                value = null;
                return true;
            case CharLangValue charValue:
                value = charValue.Value;
                return true;
            case Old8Lang.Syntax.ILiteralSyntax literal:
                value = literal.LiteralValue;
                return true;
            default:
                value = null;
                return false;
        }
    }

    private void EmitSpreadFunctionCall(Instance node, List<IlSpreadCallRuntime.Candidate> candidates,
        ILGenerator ilGenerator, LocalManager local)
    {
        var position = node.Position;

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(CallSpreadRuntime).GetMethod(nameof(CallSpreadRuntime.AddArgument))!;
        foreach (var argument in node.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var namedArgs = node.NamedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);

        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < namedArgs.Count; i++)
        {
            var named = namedArgs[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, named.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitBoxedArgument(named.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet(candidates.ToArray());
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.Invoke))!);

        var returnTypes = candidates.Select(candidate => candidate.ReturnType).Distinct().ToArray();
        var returnType = returnTypes.Length == 1 ? returnTypes[0] : typeof(object);
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            EmitVoidValueInstance(ilGenerator);
        }
        else if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
    }

    internal static void EmitVoidValueIfMethodReturnsVoid(ILGenerator ilGenerator, MethodInfo method)
    {
        if (method.ReturnType == typeof(void))
        {
            EmitVoidValueInstance(ilGenerator);
        }
    }

    internal static void EmitVoidValueInstance(ILGenerator ilGenerator)
    {
        ilGenerator.Emit(OpCodes.Ldsfld,
            typeof(VoidLangValue).GetField(nameof(VoidLangValue.Instance))!);
    }

    internal static void EmitBoxedArgument(LangExpression argument, ILGenerator ilGenerator, LocalManager local)
    {
        argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argumentType = argument.Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }
    }

    private static Type EmitInvokeFunctionValueCallTyped(
        ILGenerator ilGenerator,
        LocalManager local,
        Instance node)
    {
        EmitInvokeFunctionValueCall(ilGenerator, local, node.Ids);
        if (!new TypeInferenceVisitor(local).TryGetDeclaredFunctionReturnType(node, out var returnType) ||
            returnType == typeof(object) ||
            returnType == typeof(void) ||
            returnType == typeof(VoidLangValue))
        {
            return typeof(object);
        }

        if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }

        return returnType;
    }

    private static void EmitInvokeFunctionValueCall(ILGenerator ilGenerator, LocalManager local, List<LangExpression> args)
    {
        switch (args.Count)
        {
            case 0:
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue0))!);
                return;
            case 1:
                EmitBoxedArgument(args[0], ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue1))!);
                return;
            case 2:
                EmitBoxedArgument(args[0], ilGenerator, local);
                EmitBoxedArgument(args[1], ilGenerator, local);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue2))!);
                return;
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, args.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < args.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            EmitBoxedArgument(args[index], ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue))!);
    }

    public object? VisitLangListItem(LangListItem node)
    {
        if (node.IsSafe)
        {
            EmitSafeListItem(node);
            return null;
        }

        EmitLangListItemCore(node);
        return null;
    }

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
                var tupleLength = Old8Lang.Compiler.CodeGeneration.IlIndexHelper.GetValueTupleLength(listType);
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
                        typeof(Old8Lang.Compiler.CodeGeneration.IlIndexHelper).GetMethod(
                            nameof(Old8Lang.Compiler.CodeGeneration.IlIndexHelper.GetTupleItem))!);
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
