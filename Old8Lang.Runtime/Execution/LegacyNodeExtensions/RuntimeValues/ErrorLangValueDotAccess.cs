using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>ErrorLangValue 点操作访问辅助：读取错误对象的属性、方法与内部数据视图。</summary>
internal static class ErrorLangValueDotAccess
{
    internal static LangValueType Execute(ErrorLangValue target, LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId langId)
        {
            var member = LangErrorAccess.ReadProperty(target.Capture, langId.IdName);
            if (member.Kind != LangErrorMemberKind.None)
                return ConvertMember(target, member, langId.Position);

            if (langId.IdName is "ToStr" or "ToString" or "GetType")
            {
                return ConvertMember(target,
                    LangErrorAccess.ReadOrInvoke(target.Capture, langId.IdName, [], langId.Position),
                    langId.Position);
            }

            throw new AttributeError(langId.Position, langId.IdName, target.Body.TypeName);
        }

        if (dotExpression is Instance instance)
        {
            var args = new List<object?>();
            foreach (var arg in instance.Ids)
                args.Add(arg.Accept(RuntimeVisitors.CreateInterpreter(manager)));

            if (instance.NamedArgs.Count > 0)
            {
                if (instance.NamedArgs.Count == 1 && instance.NamedArgs[0].Name == "note" &&
                    instance.Id.IdName == "AddNote")
                {
                    args.Add(instance.NamedArgs[0].Value.Accept(RuntimeVisitors.CreateInterpreter(manager)));
                }
                else
                {
                    throw new ArgumentError(instance.Position,
                        $"错误对象方法 '{instance.Id.IdName}' 不支持参数 '{instance.NamedArgs[0].Name}'");
                }
            }

            var member = LangErrorAccess.ReadOrInvoke(target.Capture, instance.Id.IdName, args, instance.Position);
            if (member.Kind != LangErrorMemberKind.None)
                return ConvertMember(target, member, instance.Position);

            // 兼容旧行为：属性名后加 () 访问（如 e.Message() 不是标准用法）
            if (args.Count == 0)
            {
                member = LangErrorAccess.ReadProperty(target.Capture, instance.Id.IdName);
                if (member.Kind != LangErrorMemberKind.None && instance.Id.IdName is "ToStr" or "ToString")
                    return ConvertMember(target, member, instance.Position);
            }

            throw new AttributeError(instance.Id.Position, instance.Id.IdName, target.Body.TypeName, isMethod: true);
        }

        throw new AttributeError(dotExpression.Position, dotExpression.ToString() ?? string.Empty, target.Body.TypeName);
    }

    private static LangValueType ConvertMember(ErrorLangValue target, LangErrorMember member, SourcePosition position)
    {
        switch (member.Kind)
        {
            case LangErrorMemberKind.String:
                return StringLangValue.Create((string)(member.Value ?? string.Empty), position);
            case LangErrorMemberKind.Int:
                return IntLangValue.Create((int)(member.Value ?? 0), position);
            case LangErrorMemberKind.Bool:
                return BoolLangValue.Create((bool)(member.Value ?? false), position);
            case LangErrorMemberKind.Null:
                return new NullLangValue(position);
            case LangErrorMemberKind.Capture:
                return member.Value is CapturedLangError capture
                    ? new ErrorLangValue(capture.Body, capture.Record)
                    : new NullLangValue(position);
            case LangErrorMemberKind.Value:
                return ToLangValue(target.Body.RawValue, position);
            case LangErrorMemberKind.Data:
                return member.Value is LangErrorBody body
                    ? (DictionaryLangValue)body.GetOrCreateDataView(() => new DictionaryLangValue())
                    : member.Value is Dictionary<string, object?> dictionary
                        ? ToDictionaryValue(dictionary, position)
                        : (DictionaryLangValue)target.Body.GetOrCreateDataView(() => new DictionaryLangValue());
            case LangErrorMemberKind.Notes:
            {
                var notes = (List<string>)member.Value!;
                return new ListLangValue(notes.Select(note => (LangValueType)new StringLangValue(note, position)).ToList(),
                    position: position);
            }
            case LangErrorMemberKind.Frames:
            {
                var frames = (List<LangErrorFrame>)member.Value!;
                var frameValues = frames.Select(frame =>
                {
                    var dict = new DictionaryLangValue();
                    dict.Value.Add((new StringLangValue("FunctionName"), ToNullableString(frame.FunctionName)));
                    dict.Value.Add((new StringLangValue("ClassName"), ToNullableString(frame.ClassName)));
                    dict.Value.Add((new StringLangValue("ModuleName"), ToNullableString(frame.ModuleName)));
                    dict.Value.Add((new StringLangValue("FileName"), ToNullableString(frame.FileName)));
                    dict.Value.Add((new StringLangValue("Line"), new IntLangValue(frame.Line)));
                    dict.Value.Add((new StringLangValue("Column"), new IntLangValue(frame.Column)));
                    dict.Value.Add((new StringLangValue("IsAsync"), new BoolLangValue(frame.IsAsync)));
                    return (LangValueType)dict;
                }).ToList();
                return new ListLangValue(frameValues, position: position);
            }
            case LangErrorMemberKind.CaptureList:
            {
                var captures = (List<CapturedLangError>)member.Value!;
                return new ListLangValue(captures
                    .Select(c => (LangValueType)new ErrorLangValue(c.Body, c.Record))
                    .ToList(), position: position);
            }
            case LangErrorMemberKind.Errors:
            {
                var captures = (List<CapturedLangError>)member.Auxiliary!;
                return new ListLangValue(captures
                    .Select(c => (LangValueType)new ErrorLangValue(c.Body, c.Record))
                    .ToList(), position: position);
            }
            default:
                return new NullLangValue(position);
        }
    }

    private static LangValueType ToNullableString(string? value) =>
        value is null ? new NullLangValue() : new StringLangValue(value);

    private static LangValueType ToLangValue(object? value, SourcePosition position = default)
    {
        return value switch
        {
            null => new NullLangValue(position),
            NullLangValue => new NullLangValue(position),
            LangValueType langValue => langValue,
            string text => new StringLangValue(text, position),
            int integer => new IntLangValue(integer, position),
            long longValue => new IntLangValue((int)longValue, position),
            double dbl => new DoubleLangValue(dbl, position),
            bool boolean => new BoolLangValue(boolean, position),
            char ch => new CharLangValue(ch, position),
            List<string> strings => new ListLangValue(strings
                .Select(item => (LangValueType)new StringLangValue(item, position)).ToList(), position: position),
            Dictionary<string, object?> dictionary => ToDictionaryValue(dictionary, position),
            List<object?> list => new ListLangValue(list
                .Select(item => ToLangValue(item, position)).ToList(), position: position),
            _ => new StringLangValue(value.ToString() ?? string.Empty, position)
        };
    }

    private static DictionaryLangValue ToDictionaryValue(Dictionary<string, object?> dictionary,
        SourcePosition position = default)
    {
        var result = new DictionaryLangValue();
        foreach (var (key, value) in dictionary)
            result.Value.Add((new StringLangValue(key, position), ToLangValue(value, position)));
        return result;
    }
}
