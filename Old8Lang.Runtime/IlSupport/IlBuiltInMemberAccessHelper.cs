using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

internal static class IlBuiltInMemberAccessHelper
{
    public static object? GetMember(
        object? receiver,
        string memberName,
        SourcePosition position,
        IRuntimeContext? manager = null)
    {
        if (receiver is null)
        {
            throw new NullReferenceError(position, $"无法读取 null 的成员 '{memberName}'");
        }

        if (LangErrorBridge.TryReadMember(receiver, memberName, position, out var errorMember))
        {
            return errorMember;
        }

        if (receiver is Old8Lang.AST.Expression.Value.DistinctValueLangValue distinctReceiver)
        {
            if (memberName == "Value")
                return IlValueBridge.Unwrap(distinctReceiver.BaseValue);
            throw new AttributeError(position, memberName, distinctReceiver.TypeName);
        }

        if (receiver is Old8Lang.AST.Expression.Value.ThreadLangValue threadReceiver)
        {
            switch (memberName)
            {
                case "Name":
                    return threadReceiver.Name;
                case "IsBackground":
                    return threadReceiver.IsBackground;
                case "Priority":
                    return threadReceiver.Priority;
            }
        }

        if (receiver is Old8Lang.AST.Expression.Value.TaskLangValue taskReceiver)
        {
            switch (memberName)
            {
                case "Status":
                    return taskReceiver.UseUnderlyingStatus
                        ? (int)taskReceiver.Task.Status
                        : (int)taskReceiver.Status;
                case "IsCompleted":
                    return taskReceiver.IsCompleted;
                case "Result":
                {
                    var taskResultValue = taskReceiver.Result;
                    if (taskReceiver.WhenAllResultAsArray &&
                        taskResultValue is Old8Lang.AST.Expression.Value.ListLangValue listValue)
                    {
                        return listValue.Values.Select(IlValueBridge.Unwrap).ToArray();
                    }
                    return taskResultValue is null
                        ? null
                        : IlDynamicIntrinsics.UnwrapResult(taskResultValue);
                }
            }
        }

        if (receiver is Old8Lang.AST.Expression.Value.LockedVariableLangValue lockedVariable)
        {
            if (memberName == "Value")
            {
                return lockedVariable.GetIlValue();
            }

            return GetMember(lockedVariable.GetLockedValue(), memberName, position, manager);
        }

        if (receiver is IlClassInstance classInstance)
        {
            if (classInstance.TryGetField(memberName, out var fieldValue)) return fieldValue;
            if (classInstance.TryInvokeMethodValue(Old8Lang.AST.PropertyRuntime.GetterName(memberName),
                    new IlCallArguments([], []), out var getterValue))
            {
                return getterValue;
            }

            throw new AttributeError(position, memberName, classInstance.ClassName);
        }

        switch (memberName)
        {
            case "Length":
            case "Count":
                return receiver switch
                {
                    string text => text.Length,
                    Array array => array.Length,
                    System.Collections.ICollection collection => collection.Count,
                    ILangList list => list.GetLength(),
                    _ => IlDynamicIntrinsics.UnwrapResult(IlValueBridge.Wrap(receiver).Dot(new LangId(memberName), manager ?? RuntimeContexts.CreateIsolated()))
                };
            case "IsEmpty":
                return receiver switch
                {
                    string text => text.Length == 0,
                    Array array => array.Length == 0,
                    System.Collections.ICollection collection => collection.Count == 0,
                    ILangList list => list.GetLength() == 0,
                    _ => false
                };
            default:
                return IlDynamicIntrinsics.UnwrapResult(IlValueBridge.Wrap(receiver).Dot(
                    new LangId(memberName, position: position), manager ?? RuntimeContexts.CreateIsolated()));
        }
    }

    public static object? CastToClass(object? value, string className,
        Func<IlCallArguments, object?> factory, SourcePosition position)
    {
        if (value is IlClassInstance existing)
        {
            return existing.IsAssignableTo(className) ? existing : null;
        }

        List<(object? Key, object? Value)>? entries = null;
        if (value is IDictionary rawDictionary)
        {
            entries = [];
            foreach (DictionaryEntry entry in rawDictionary)
            {
                entries.Add((entry.Key, entry.Value));
            }
        }
        else if (value is DictionaryLangValue languageDictionary)
        {
            entries = [];
            foreach (var (key, item) in languageDictionary.Value)
            {
                entries.Add((key is StringLangValue { Value: var text } ? text : key, item));
            }
        }

        if (entries is null) return null;
        var instance = factory(new IlCallArguments([], []));
        if (instance is not IlClassInstance classInstance) return null;
        foreach (var (key, item) in entries)
        {
            var memberName = key switch
            {
                string text => text,
                StringLangValue stringValue => stringValue.Value,
                _ => null
            };
            if (memberName is null) continue;
            var normalized = item is LangValueType langValue ? IlDynamicIntrinsics.UnwrapResult(langValue) : item;
            if (classInstance.GetConstrainedFieldAnnotation(memberName) is { } constraint)
                normalized = IlDynamicIntrinsics.ValidateFieldType(normalized, constraint, memberName, position);
            if (!classInstance.TrySetField(memberName, normalized))
            {
                throw new AttributeError(position, memberName, className);
            }

            classInstance.MarkRequiredAssigned(memberName);
        }

        return classInstance;
    }
}
