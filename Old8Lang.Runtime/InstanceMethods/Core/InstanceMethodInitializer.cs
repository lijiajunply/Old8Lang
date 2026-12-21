using Old8Lang.InstanceMethods.Implementations.String;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// 实例方法初始化器 - 负责注册所有内置的实例方法
/// </summary>
public static class InstanceMethodInitializer
{
    private static bool _initialized;
    private static readonly Lock InitLock = new();

    /// <summary>
    /// 初始化并注册所有内置实例方法
    /// </summary>
    public static void Initialize()
    {
        if (_initialized) return;

        lock (InitLock)
        {
            if (_initialized) return;

            var registry = InstanceMethodRegistry.Instance;

            // 注册 List 基础方法（特有方法）
            registry.Register(new Implementations.List.ListAddMethod());
            registry.Register(new Implementations.List.ListRemoveMethod());
            registry.Register(new Implementations.List.ListClearMethod());
            registry.Register(new Implementations.List.ListRemoveAtMethod());
            registry.Register(new Implementations.List.ListAddListMethod());
            registry.Register(new Implementations.List.ListInsertMethod());

            // 注册 List 基础查询方法
            registry.Register(new Implementations.List.ListPopMethod());
            registry.Register(new Implementations.List.ListSliceMethod());
            registry.Register(new Implementations.List.ListElementAtOrDefaultMethod());
            registry.Register(new Implementations.List.ListSingleMethod());
            registry.Register(new Implementations.List.ListSingleOrDefaultMethod());
            registry.Register(new Implementations.List.ListIsEmptyMethod());

            // 注册 List 高级查询方法
            registry.Register(new Implementations.List.ListTakeLastMethod());
            registry.Register(new Implementations.List.ListSkipLastMethod());
            registry.Register(new Implementations.List.ListTakeWhileMethod());
            registry.Register(new Implementations.List.ListSkipWhileMethod());

            // 注册 List 高级操作方法
            registry.Register(new Implementations.List.ListChunkMethod());
            registry.Register(new Implementations.List.ListPartitionMethod());
            registry.Register(new Implementations.List.ListPairwiseMethod());
            registry.Register(new Implementations.List.ListFlatMapMethod());
            registry.Register(new Implementations.List.ListWindowMethod());
            registry.Register(new Implementations.List.ListFlattenMethod());

            // 注册 List 集合操作方法
            registry.Register(new Implementations.List.ListSymmetricExceptMethod());
            registry.Register(new Implementations.List.ListIsSubsetOfMethod());
            registry.Register(new Implementations.List.ListIsSupersetOfMethod());
            registry.Register(new Implementations.List.ListFindAllMethod());
            registry.Register(new Implementations.List.ListLastIndexOfMethod());

            // 注册 List 高级功能方法
            registry.Register(new Implementations.List.ListWithIndexMethod());
            registry.Register(new Implementations.List.ListFlattenDeepMethod());
            registry.Register(new Implementations.List.ListCartesianProductMethod());
            registry.Register(new Implementations.List.ListCombinationsMethod());
            registry.Register(new Implementations.List.ListTakeWhileIndexedMethod());
            registry.Register(new Implementations.List.ListSkipWhileIndexedMethod());
            registry.Register(new Implementations.List.ListSetEqualsMethod());
            registry.Register(new Implementations.List.ListOverlapsMethod());
            registry.Register(new Implementations.List.ListPermutationsMethod());
            registry.Register(new Implementations.List.ListGroupAdjacentMethod());
            registry.Register(new Implementations.List.ListGroupAdjacentByMethod());

            // 注册 List 通用方法（基于 ILangList，通过包装器）
            registry.Register(new Implementations.List.ListFilterMethod());
            registry.Register(new Implementations.List.ListMapMethod());
            registry.Register(new Implementations.List.ListReduceMethod());
            registry.Register(new Implementations.List.ListReverseMethod());
            registry.Register(new Implementations.List.ListIndexOfMethod());
            registry.Register(new Implementations.List.ListConcatMethod());
            registry.Register(new Implementations.List.ListFindMethod());
            registry.Register(new Implementations.List.ListSkipMethod());
            registry.Register(new Implementations.List.ListTakeMethod());
            registry.Register(new Implementations.List.ListAnyMethod());
            registry.Register(new Implementations.List.ListAllMethod());
            registry.Register(new Implementations.List.ListSortMethod());
            registry.Register(new Implementations.List.ListFirstMethod());
            registry.Register(new Implementations.List.ListLastMethod());
            registry.Register(new Implementations.List.ListSumMethod());
            registry.Register(new Implementations.List.ListAverageMethod());
            registry.Register(new Implementations.List.ListMinMethod());
            registry.Register(new Implementations.List.ListMaxMethod());
            registry.Register(new Implementations.List.ListDistinctMethod());
            registry.Register(new Implementations.List.ListToStrMethod());
            registry.Register(new Implementations.List.ListFirstOrDefaultMethod());
            registry.Register(new Implementations.List.ListLastOrDefaultMethod());
            registry.Register(new Implementations.List.ListElementAtMethod());
            registry.Register(new Implementations.List.ListForEachMethod());
            registry.Register(new Implementations.List.ListJoinMethod());
            registry.Register(new Implementations.List.ListUnionMethod());
            registry.Register(new Implementations.List.ListIntersectMethod());
            registry.Register(new Implementations.List.ListExceptMethod());
            registry.Register(new Implementations.List.ListZipMethod());
            registry.Register(new Implementations.List.ListGroupByMethod());
            registry.Register(new Implementations.List.ListIsSortedMethod());
            registry.Register(new Implementations.List.ListContainsMethod());
            registry.Register(new Implementations.List.ListCountMethod());

            // 注册 List 特殊查询方法（带 predicate 的变体）
            registry.Register(new Implementations.List.ListFirstWithPredicateMethod());
            registry.Register(new Implementations.List.ListLastWithPredicateMethod());

            // 注册 List 聚合方法（Aggregate 是 Reduce 的别名，但支持不同参数）
            registry.Register(new Implementations.List.ListAggregateMethod());
            registry.Register(new Implementations.List.ListAggregateWithSeedMethod());

            // 注册 List 排序算法方法（特有的具体排序实现）
            registry.Register(new Implementations.List.ListSortWithComparerMethod());
            registry.Register(new Implementations.List.ListQuickSortMethod());
            registry.Register(new Implementations.List.ListMergeSortMethod());
            registry.Register(new Implementations.List.ListBubbleSortMethod());
            registry.Register(new Implementations.List.ListSelectionSortMethod());
            registry.Register(new Implementations.List.ListInsertionSortMethod());
            registry.Register(new Implementations.List.ListHeapSortMethod());

            // 注册 List 高级组合方法（基于 Generic ILangList 方法的包装）
            registry.Register(new Implementations.List.ListZip3Method());
            registry.Register(new Implementations.List.ListSelectManyMethod());

            // 注册 List 带选择器的聚合方法（基于 Generic ILangList 方法的包装）
            registry.Register(new Implementations.List.ListSortByMethod());
            registry.Register(new Implementations.List.ListSumWithSelectorMethod());
            registry.Register(new Implementations.List.ListAverageWithSelectorMethod());
            registry.Register(new Implementations.List.ListMinWithSelectorMethod());
            registry.Register(new Implementations.List.ListMaxWithSelectorMethod());

            // 注册 List 转换方法
            registry.Register(new Implementations.List.ListToListMethod());
            registry.Register(new Implementations.List.ListToArrayMethod());
            registry.Register(new Implementations.List.ListToTupleMethod());
            registry.Register(new Implementations.List.ListToDictMethod());
            registry.Register(new Implementations.Generic.ListToImmutableMethod());
            registry.Register(new Implementations.Generic.ListSetItemMethod());
            registry.Register(new Implementations.Generic.DictionaryToImmutableMethod());
            registry.Register(new Implementations.Generic.DictionarySetItemMethod());

            // List 方法注册完成！

            // 注册 String 基础方法
            registry.Register(new Implementations.String.StringLengthMethod());
            registry.Register(new Implementations.String.StringSubstringMethod());
            registry.Register(new Implementations.String.StringSubstringOneParamMethod());
            registry.Register(new Implementations.String.StringReplaceMethod());
            registry.Register(new Implementations.String.StringSplitMethod());
            registry.Register(new Implementations.String.StringToUpperMethod());
            registry.Register(new Implementations.String.StringToLowerMethod());
            registry.Register(new Implementations.String.StringTrimMethod());
            registry.Register(new Implementations.String.StringContainsMethod());

            // 注册 String 高级方法
            registry.Register(new Implementations.String.StringIndexOfMethod());
            registry.Register(new Implementations.String.StringStartsWithMethod());
            registry.Register(new Implementations.String.StringEndsWithMethod());
            registry.Register(new Implementations.String.StringPadLeftMethod());
            registry.Register(new Implementations.String.StringPadRightMethod());
            registry.Register(new Implementations.String.StringReverseMethod());
            registry.Register(new Implementations.String.StringToCharArrayMethod());

            // 注册 String 扩展方法（新增）
            registry.Register(new Implementations.String.StringTrimStartMethod());
            registry.Register(new Implementations.String.StringTrimEndMethod());
            registry.Register(new Implementations.String.StringRepeatMethod());
            registry.Register(new Implementations.String.StringToBase64Method());
            registry.Register(new Implementations.String.StringFromBase64Method());

            // D8/D9 文本安全转换与字符串操作
            registry.Register(new Implementations.String.CommonStringMethod("ToIntOrNull", CommonStringArgKind.None, CommonStringReturnKind.Object));
            registry.Register(new Implementations.String.CommonStringMethod("ToDoubleOrNull", CommonStringArgKind.None, CommonStringReturnKind.Object));
            registry.Register(new Implementations.String.CommonStringMethod("ToBoolOrNull", CommonStringArgKind.None, CommonStringReturnKind.Object));
            registry.Register(new Implementations.String.CommonStringMethod("TryToInt", CommonStringArgKind.None, CommonStringReturnKind.Tuple));
            registry.Register(new Implementations.String.CommonStringMethod("TryToDouble", CommonStringArgKind.None, CommonStringReturnKind.Tuple));
            registry.Register(new Implementations.String.CommonStringMethod("TryToBool", CommonStringArgKind.None, CommonStringReturnKind.Tuple));
            registry.Register(new Implementations.String.CommonStringMethod("IsBlank", CommonStringArgKind.None, CommonStringReturnKind.Bool));
            registry.Register(new Implementations.String.CommonStringMethod("EqualsIgnoreCase", CommonStringArgKind.String, CommonStringReturnKind.Bool));
            registry.Register(new Implementations.String.CommonStringMethod("ContainsIgnoreCase", CommonStringArgKind.String, CommonStringReturnKind.Bool));
            registry.Register(new Implementations.String.CommonStringMethod("RemovePrefix", CommonStringArgKind.String, CommonStringReturnKind.String));
            registry.Register(new Implementations.String.CommonStringMethod("RemoveSuffix", CommonStringArgKind.String, CommonStringReturnKind.String));
            registry.Register(new Implementations.String.CommonStringMethod("SubstringBefore", CommonStringArgKind.String, CommonStringReturnKind.String));
            registry.Register(new Implementations.String.CommonStringMethod("SubstringAfter", CommonStringArgKind.String, CommonStringReturnKind.String));
            registry.Register(new Implementations.String.CommonStringMethod("Lines", CommonStringArgKind.None, CommonStringReturnKind.List));
            registry.Register(new Implementations.String.CommonStringMethod("Indent", CommonStringArgKind.Int, CommonStringReturnKind.String));
            registry.Register(new Implementations.String.CommonStringMethod("Truncate", CommonStringArgKind.Int, CommonStringReturnKind.String));

            // String 方法迁移完成！共 21 个方法

            // 注册 Dictionary 方法
            registry.Register(new Implementations.Dictionary.DictKeysMethod());
            registry.Register(new Implementations.Dictionary.DictValuesMethod());
            registry.Register(new Implementations.Dictionary.DictContainsKeyMethod());
            registry.Register(new Implementations.Dictionary.DictRemoveMethod());
            registry.Register(new Implementations.Dictionary.DictClearMethod());
            registry.Register(new Implementations.Dictionary.DictCountMethod());
            registry.Register(new Implementations.Dictionary.DictGetValueMethod());

            // 注册 Dictionary 高级方法
            registry.Register(new Implementations.Dictionary.DictAddMethod());
            registry.Register(new Implementations.Dictionary.DictContainsValueMethod());
            registry.Register(new Implementations.Dictionary.DictGetOrElseMethod());
            registry.Register(new Implementations.Dictionary.DictMergeMethod());
            registry.Register(new Implementations.Dictionary.DictUpdateMethod());
            registry.Register(new Implementations.Dictionary.DictCloneMethod());
            registry.Register(new Implementations.Dictionary.DictMapMethod());
            registry.Register(new Implementations.Dictionary.DictFilterMethod());
            registry.Register(new Implementations.Dictionary.DictForEachMethod());
            registry.Register(new Implementations.Dictionary.DictToListMethod());
            registry.Register(new Implementations.Dictionary.DictIsEmptyMethod());
            registry.Register(new Implementations.Dictionary.DictGetOrNullMethod());
            registry.Register(new Implementations.Dictionary.DictTryGetValueMethod());
            registry.Register(new Implementations.Dictionary.DictTryAddMethod());
            registry.Register(new Implementations.Dictionary.DictTryRemoveMethod());
            registry.Register(new Implementations.Dictionary.DictGetOrAddMethod());

            // 注册 Dictionary 转换方法
            registry.Register(new Implementations.Dictionary.DictToListMethod());
            registry.Register(new Implementations.Dictionary.DictToArrayMethod());
            registry.Register(new Implementations.Dictionary.DictToTupleMethod());
            registry.Register(new Implementations.Dictionary.DictToDictMethod());

            // Dictionary 方法迁移完成！共 24 个方法

            // 注册 Array 方法
            registry.Register(new Implementations.Array.ArrayCountMethod());
            registry.Register(new Implementations.Array.ArrayGetMethod());
            registry.Register(new Implementations.Array.ArraySetMethod());
            registry.Register(new Implementations.Array.ArraySliceMethod());

            // Array 方法迁移完成！共 5 个方法

            // 注册 Array 通用方法（基于 ILangList）
            registry.Register(new Implementations.Array.ArrayContainsMethod());
            registry.Register(new Implementations.Array.ArrayReverseMethod());
            registry.Register(new Implementations.Array.ArrayFilterMethod());
            registry.Register(new Implementations.Array.ArrayMapMethod());
            registry.Register(new Implementations.Array.ArrayAnyMethod());
            registry.Register(new Implementations.Array.ArrayAllMethod());
            registry.Register(new Implementations.Array.ArrayFirstMethod());
            registry.Register(new Implementations.Array.ArrayFirstOrDefaultMethod());
            registry.Register(new Implementations.Array.ArrayLastMethod());
            registry.Register(new Implementations.Array.ArraySkipMethod());
            registry.Register(new Implementations.Array.ArrayTakeMethod());
            registry.Register(new Implementations.Array.ArrayDistinctMethod());
            registry.Register(new Implementations.Array.ArrayFindMethod());
            registry.Register(new Implementations.Array.ArrayConcatMethod());
            registry.Register(new Implementations.Array.ArrayIndexOfMethod());
            registry.Register(new Implementations.Array.ArraySumMethod());
            registry.Register(new Implementations.Array.ArrayAverageMethod());
            registry.Register(new Implementations.Array.ArrayMinMethod());
            registry.Register(new Implementations.Array.ArrayMaxMethod());
            registry.Register(new Implementations.Array.ArrayReduceMethod());
            registry.Register(new Implementations.Array.ArrayForEachMethod());
            registry.Register(new Implementations.Array.ArrayJoinMethod());
            registry.Register(new Implementations.Array.ArrayUnionMethod());
            registry.Register(new Implementations.Array.ArrayIntersectMethod());
            registry.Register(new Implementations.Array.ArrayExceptMethod());
            registry.Register(new Implementations.Array.ArrayZipMethod());
            registry.Register(new Implementations.Array.ArrayGroupByMethod());
            registry.Register(new Implementations.Array.ArraySortMethod());
            registry.Register(new Implementations.Array.ArrayIsSortedMethod());
            registry.Register(new Implementations.Array.ArrayToStrMethod());
            registry.Register(new Implementations.Array.ArrayElementAtMethod());
            registry.Register(new Implementations.Array.ArrayLastOrDefaultMethod());
            registry.Register(new Implementations.Array.ArraySetEqualsMethod());
            registry.Register(new Implementations.Array.ArrayOverlapsMethod());
            registry.Register(new Implementations.Array.ArrayPermutationsMethod());
            registry.Register(new Implementations.Array.ArrayGroupAdjacentMethod());
            registry.Register(new Implementations.Array.ArrayGroupAdjacentByMethod());

            // 注册 Array 高级组合方法（基于 Generic ILangList 方法的包装）
            registry.Register(new Implementations.Array.ArrayZip3Method());
            registry.Register(new Implementations.Array.ArraySelectManyMethod());

            // 注册 Array 带选择器的聚合方法（基于 Generic ILangList 方法的包装）
            registry.Register(new Implementations.Array.ArraySortByMethod());
            registry.Register(new Implementations.Array.ArraySumWithSelectorMethod());
            registry.Register(new Implementations.Array.ArrayAverageWithSelectorMethod());
            registry.Register(new Implementations.Array.ArrayMinWithSelectorMethod());
            registry.Register(new Implementations.Array.ArrayMaxWithSelectorMethod());

            // 注册 Array 转换方法
            registry.Register(new Implementations.Array.ArrayToListMethod());
            registry.Register(new Implementations.Array.ArrayToArrayMethod());
            registry.Register(new Implementations.Array.ArrayToTupleMethod());
            registry.Register(new Implementations.Array.ArrayToDictMethod());

            // 注册 Array 排序算法方法（新增）
            registry.Register(new Implementations.Array.ArrayQuickSortMethod());
            registry.Register(new Implementations.Array.ArrayMergeSortMethod());
            registry.Register(new Implementations.Array.ArrayBubbleSortMethod());
            registry.Register(new Implementations.Array.ArraySelectionSortMethod());
            registry.Register(new Implementations.Array.ArrayInsertionSortMethod());
            registry.Register(new Implementations.Array.ArrayHeapSortMethod());

            // 注册 Task 方法
            registry.Register(new Implementations.Task.TaskAwaitMethod());
            registry.Register(new Implementations.Task.TaskThenMethod());
            registry.Register(new Implementations.Task.TaskCatchMethod());
            registry.Register(new Implementations.Task.TaskFinallyMethod());
            registry.Register(new Implementations.Task.TaskContinueWithMethod());
            registry.Register(new Implementations.Task.TaskWithTimeoutMethod());

            // 注册 TaskCompletionSource / CancellationTokenSource 的 VM 实现
            // （解释器走各自 LangValueType.Dot，虚拟机没有 VariateManager，见 CompletionSourceVmMethods.cs）
            registry.Register(new Implementations.Task.TaskCompletionSourceSetResultMethod());
            registry.Register(new Implementations.Task.TaskCompletionSourceSetExceptionMethod());
            registry.Register(new Implementations.Task.TaskCompletionSourceSetCanceledMethod());
            registry.Register(new Implementations.Task.TaskCompletionSourceTrySetResultMethod());
            registry.Register(new Implementations.Task.TaskCompletionSourceTrySetExceptionMethod());
            registry.Register(new Implementations.Task.TaskCompletionSourceTrySetCanceledMethod());
            registry.Register(new Implementations.Task.CancellationTokenSourceCancelMethod());
            registry.Register(new Implementations.Task.CancellationTokenSourceCancelAfterMethod());
            registry.Register(new Implementations.Task.CancellationTokenSourceDisposeMethod());

            // Task 方法迁移完成！共 5 个方法
            // 注意：Retry 方法在 Operation.cs 中有特殊处理，不需要注册为实例方法

            // 注册 Thread 方法
            registry.Register(new Implementations.Thread.ThreadJoinMethod());
            registry.Register(new Implementations.Thread.ThreadIsAliveMethod());
            registry.Register(new Implementations.Thread.ThreadStartMethod());
            registry.Register(new Implementations.Thread.ThreadWithTimeoutMethod());
            registry.Register(new Implementations.Thread.ThreadCancelMethod());
            registry.Register(new Implementations.Thread.ThreadThenMethod());
            registry.Register(new Implementations.Thread.ThreadRetryMethod());

            // 注册 VM 专属线程方法（VMThreadLangValue 与 ThreadLangValue 不同构，见 VmThreadMethods.cs）
            registry.Register(new Implementations.Thread.VmThreadThenMethod());
            registry.Register(new Implementations.Thread.VmThreadWithTimeoutMethod());
            registry.Register(new Implementations.Thread.VmThreadRetryMethod());
            registry.Register(new Implementations.Thread.VmThreadCancelMethod());

            // Thread 方法迁移完成！共 7 个 + 4 个 VM 专属
            // 注意：Abort 方法在 .NET Core 中不受支持，已移除

            // 注册 Tuple 方法
            registry.Register(new Implementations.Tuple.TupleCountMethod());
            registry.Register(new Implementations.Tuple.TupleGetMethod());
            registry.Register(new Implementations.Tuple.TupleToListMethod());
            registry.Register(new Implementations.Tuple.TupleSliceMethod());

            // Tuple 方法迁移完成！共 4 个方法

            // 注册 Tuple 通用方法（基于 ILangList）
            registry.Register(new Implementations.Tuple.TupleContainsMethod());
            registry.Register(new Implementations.Tuple.TupleReverseMethod());
            registry.Register(new Implementations.Tuple.TupleFilterMethod());
            registry.Register(new Implementations.Tuple.TupleMapMethod());
            registry.Register(new Implementations.Tuple.TupleAnyMethod());
            registry.Register(new Implementations.Tuple.TupleAllMethod());
            registry.Register(new Implementations.Tuple.TupleFirstMethod());
            registry.Register(new Implementations.Tuple.TupleFirstOrDefaultMethod());
            registry.Register(new Implementations.Tuple.TupleLastMethod());
            registry.Register(new Implementations.Tuple.TupleSkipMethod());
            registry.Register(new Implementations.Tuple.TupleTakeMethod());
            registry.Register(new Implementations.Tuple.TupleDistinctMethod());
            registry.Register(new Implementations.Tuple.TupleFindMethod());
            registry.Register(new Implementations.Tuple.TupleConcatMethod());
            registry.Register(new Implementations.Tuple.TupleIndexOfMethod());
            registry.Register(new Implementations.Tuple.TupleSumMethod());
            registry.Register(new Implementations.Tuple.TupleAverageMethod());
            registry.Register(new Implementations.Tuple.TupleMinMethod());
            registry.Register(new Implementations.Tuple.TupleMaxMethod());
            registry.Register(new Implementations.Tuple.TupleReduceMethod());
            registry.Register(new Implementations.Tuple.TupleForEachMethod());
            registry.Register(new Implementations.Tuple.TupleJoinMethod());
            registry.Register(new Implementations.Tuple.TupleUnionMethod());
            registry.Register(new Implementations.Tuple.TupleIntersectMethod());
            registry.Register(new Implementations.Tuple.TupleExceptMethod());
            registry.Register(new Implementations.Tuple.TupleZipMethod());
            registry.Register(new Implementations.Tuple.TupleGroupByMethod());
            registry.Register(new Implementations.Tuple.TupleSortMethod());
            registry.Register(new Implementations.Tuple.TupleIsSortedMethod());
            registry.Register(new Implementations.Tuple.TupleToStrMethod());
            registry.Register(new Implementations.Tuple.TupleElementAtMethod());
            registry.Register(new Implementations.Tuple.TupleLastOrDefaultMethod());

            // 注册 Tuple 高级组合方法（基于 Generic ILangList 方法的包装）
            registry.Register(new Implementations.Tuple.TupleZip3Method());
            registry.Register(new Implementations.Tuple.TupleSelectManyMethod());

            // 注册 Tuple 带选择器的聚合方法（基于 Generic ILangList 方法的包装）
            registry.Register(new Implementations.Tuple.TupleSortByMethod());
            registry.Register(new Implementations.Tuple.TupleSumWithSelectorMethod());
            registry.Register(new Implementations.Tuple.TupleAverageWithSelectorMethod());
            registry.Register(new Implementations.Tuple.TupleMinWithSelectorMethod());
            registry.Register(new Implementations.Tuple.TupleMaxWithSelectorMethod());

            // 注册 Tuple 转换方法
            registry.Register(new Implementations.Tuple.TupleToListMethod());
            registry.Register(new Implementations.Tuple.TupleToArrayMethod());
            registry.Register(new Implementations.Tuple.TupleToTupleMethod());
            registry.Register(new Implementations.Tuple.TupleToDictMethod());

            // 注册 Char 方法
            registry.Register(new Implementations.Char.CharToUpperMethod());
            registry.Register(new Implementations.Char.CharToLowerMethod());
            registry.Register(new Implementations.Char.CharIsDigitMethod());
            registry.Register(new Implementations.Char.CharIsLetterMethod());

            // 注册 Char 高级方法
            registry.Register(new Implementations.Char.CharIsWhiteSpaceMethod());
            registry.Register(new Implementations.Char.CharIsUpperMethod());
            registry.Register(new Implementations.Char.CharIsLowerMethod());
            registry.Register(new Implementations.Char.CharIsLetterOrDigitMethod());
            registry.Register(new Implementations.Char.CharIsPunctuationMethod());
            registry.Register(new Implementations.Char.CharIsSymbolMethod());
            registry.Register(new Implementations.Char.CharIsControlMethod());
            registry.Register(new Implementations.Char.CharToIntMethod());
            registry.Register(new Implementations.Char.CharGetNumericValueMethod());
            registry.Register(new Implementations.Char.CharCompareToMethod());

            // Char 方法迁移完成！共 14 个方法

            // 注册 TypeLangValue 方法
            // 基础查询方法
            registry.Register(new Implementations.TypeValue.TypeGetMethodNamesMethod());
            registry.Register(new Implementations.TypeValue.TypeGetFieldNamesMethod());
            registry.Register(new Implementations.TypeValue.TypeGetBaseTypeMethod());
            registry.Register(new Implementations.TypeValue.TypeGetInterfacesMethod());

            // 类型判断方法
            registry.Register(new Implementations.TypeValue.TypeIsClassMethod());
            registry.Register(new Implementations.TypeValue.TypeIsInterfaceMethod());
            registry.Register(new Implementations.TypeValue.TypeIsPrimitiveMethod());
            registry.Register(new Implementations.TypeValue.TypeIsGenericMethod());
            registry.Register(new Implementations.TypeValue.TypeIsAssignableFromMethod());

            // ILangList 转换方法注册完成！共 4 个方法

            // 注册 LangValueType 通用转换方法
            registry.Register(new Implementations.ValueType.ValueTypeToIntMethod());
            registry.Register(new Implementations.ValueType.ValueTypeToDoubleMethod());
            registry.Register(new Implementations.ValueType.ValueTypeToBoolMethod());
            registry.Register(new Implementations.ValueType.ValueTypeToCharMethod());
            registry.Register(new Implementations.ValueType.ValueTypeToStrMethod());
            registry.Register(new Implementations.ValueType.ValueTypeToHashMethod());
            registry.Register(new Implementations.ValueType.ValueTypeToTypeMethod());
            registry.Register(new Implementations.ValueType.ValueTypeGetTypeMethod());
            registry.Register(new Implementations.ValueType.ValueTypeEqualMethod());
            registry.Register(new Implementations.ValueType.IntSqrtMethod());
            registry.Register(new Implementations.ValueType.DoubleSqrtMethod());

            // ValueType 方法迁移完成！共 8 个方法

            // 注册惰性序列转换与链式操作（只在明确的惰性序列/允许来源上登记，不覆盖普通列表方法）
            var lazyCatalog = Old8Lang.Runtime.LazySequenceCatalog.All;
            var asLazy = Old8Lang.Runtime.LazySequenceCatalog.AsLazy;
            Type[] asLazyTargets =
            [
                typeof(Old8Lang.AST.Expression.Value.ListLangValue),
                typeof(Old8Lang.AST.Expression.Value.ArrayLangValue),
                typeof(Old8Lang.AST.Expression.Intermediates.RangeLangValue),
                typeof(Old8Lang.AST.Expression.Generators.GeneratorLangValue),
                typeof(Old8Lang.AST.Expression.Value.LazySequenceLangValue),
                typeof(Old8Lang.Runtime.NativeLazySequenceValue),
                typeof(Array),
                typeof(Old8Lang.Runtime.IlSupport.IlSyncGenerator),
                typeof(IEnumerable<Old8Lang.AST.Expression.LangValueType>),
            ];
            foreach (var target in asLazyTargets)
            {
                registry.Register(new Implementations.LazySequence.AsLazyInstanceMethod(asLazy, target));
            }

            foreach (var descriptor in lazyCatalog)
            {
                if (descriptor.Name is "AsLazy" or "OfType") continue;
                registry.Register(new Implementations.LazySequence.LazySequenceOperationInstanceMethod(
                    descriptor, typeof(Old8Lang.AST.Expression.Value.LazySequenceLangValue)));
                registry.Register(new Implementations.LazySequence.LazySequenceOperationInstanceMethod(
                    descriptor, typeof(Old8Lang.Runtime.NativeLazySequenceValue)));
            }

            var asyncCatalog = Old8Lang.Runtime.AsyncSequenceCatalog.All;
            var asAsync = Old8Lang.Runtime.AsyncSequenceCatalog.AsAsync;
            Type[] asAsyncTargets =
            [
                typeof(Old8Lang.AST.Expression.Value.ListLangValue),
                typeof(Old8Lang.AST.Expression.Value.ArrayLangValue),
                typeof(Old8Lang.AST.Expression.Intermediates.RangeLangValue),
                typeof(Old8Lang.AST.Expression.Generators.GeneratorLangValue),
                typeof(Old8Lang.AST.Expression.Value.LazySequenceLangValue),
                typeof(Old8Lang.Runtime.NativeLazySequenceValue),
                typeof(Array),
                typeof(Old8Lang.Runtime.IlSupport.IlSyncGenerator),
                typeof(IEnumerable<Old8Lang.AST.Expression.LangValueType>),
                typeof(Old8Lang.AST.Expression.Value.AsyncSequenceLangValue),
                typeof(Old8Lang.AST.Expression.Generators.AsyncGeneratorLangValue),
                typeof(Old8Lang.AST.Expression.Value.AsyncStreamLangValue),
                typeof(Old8Lang.Runtime.NativeAsyncSequenceValue),
                typeof(Old8Lang.Runtime.IlSupport.IlAsyncGeneratorStream),
                typeof(Old8Lang.Runtime.IAsyncSequenceProvider),
                typeof(IAsyncEnumerable<object?>),
                typeof(IAsyncEnumerable<Old8Lang.AST.Expression.LangValueType>),
            ];
            foreach (var target in asAsyncTargets)
            {
                registry.Register(new Implementations.AsyncSequence.AsAsyncInstanceMethod(asAsync, target));
            }

            Type[] asyncOperationTargets =
            [
                typeof(Old8Lang.AST.Expression.Value.AsyncSequenceLangValue),
                typeof(Old8Lang.AST.Expression.Generators.AsyncGeneratorLangValue),
                typeof(Old8Lang.AST.Expression.Value.AsyncStreamLangValue),
                typeof(Old8Lang.Runtime.NativeAsyncSequenceValue),
                typeof(Old8Lang.Runtime.IlSupport.IlAsyncGeneratorStream),
                typeof(Old8Lang.Runtime.IAsyncSequenceProvider),
                typeof(IAsyncEnumerable<object?>),
                typeof(IAsyncEnumerable<Old8Lang.AST.Expression.LangValueType>),
            ];
            foreach (var descriptor in asyncCatalog)
            {
                if (descriptor.Name == "AsAsync") continue;
                foreach (var target in asyncOperationTargets)
                {
                    registry.Register(new Implementations.AsyncSequence.AsyncSequenceOperationInstanceMethod(
                        descriptor, target));
                }
            }

            _initialized = true;
        }
    }

    /// <summary>
    /// 确保实例方法已初始化（延迟初始化）
    /// </summary>
    public static void EnsureInitialized()
    {
        lock (InitLock)
        {
            if (!_initialized)
            {
                Initialize();
            }
        }
    }

    /// <summary>
    /// 重置初始化状态（主要用于测试）
    /// </summary>
    public static void Reset()
    {
        lock (InitLock)
        {
            _initialized = false;
            InstanceMethodRegistry.Instance.Clear();
        }
    }
}
