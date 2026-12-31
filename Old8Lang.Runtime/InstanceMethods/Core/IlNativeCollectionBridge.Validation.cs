namespace Old8Lang.InstanceMethods.Core;

public static partial class IlNativeCollectionBridge
{
    private static object? ValidateElementForList(object? value, object? receiver)
    {
        if (Old8Lang.Execution.NativeListElementAnnotationStore.GetElementAnnotation(receiver) is not { } annotation)
            return value;
        return Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(
            value, annotation, "列表元素", new Old8Lang.SourcePosition());
    }

    private static List<object?> ValidateElementsForList(System.Collections.IList items, object? receiver)
    {
        var annotation = Old8Lang.Execution.NativeListElementAnnotationStore.GetElementAnnotation(receiver);
        var result = new List<object?>(items.Count);
        foreach (var item in items)
        {
            result.Add(annotation is null
                ? item
                : Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(
                    item, annotation, "列表元素", new Old8Lang.SourcePosition()));
        }

        return result;
    }
}
