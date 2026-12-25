using Old8Lang.AST.Expression;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// 携带原始语言值的抛出载体。
/// </summary>
public sealed class LangThrownException : Exception, ILanguageThrow
{
    public LangThrownException(LangValueType value, CapturedLangError? diagnostic = null)
        : this(value, value, false, diagnostic)
    {
    }

    public LangThrownException(LangValueType value)
        : this(value, value, false, null)
    {
    }

    public LangThrownException(object? nativePayload, LangValueType displayValue,
        CapturedLangError diagnostic)
        : this(displayValue, nativePayload, true, diagnostic)
    {
    }

    private LangThrownException(LangValueType value, object? nativePayload, bool hasNativePayload,
        CapturedLangError? diagnostic)
        : base(value.ToDisplayString())
    {
        Value = value;
        NativePayload = nativePayload;
        HasNativePayload = hasNativePayload;
        Diagnostic = diagnostic;
    }

    /// <summary>被抛出的原始语言值（用于显示与类型匹配）。</summary>
    public LangValueType Value { get; }

    public object? NativePayload { get; }

    public bool HasNativePayload { get; }

    /// <summary>本次抛出的共享诊断记录（位置、帧与原始载荷）。</summary>
    public CapturedLangError? Diagnostic { get; }

    public object? GetNativePayload() =>
        HasNativePayload && NativePayload is not null ? NativePayload : Value;

    public CapturedLangError GetOrCreateDiagnostic(SourcePosition position) =>
        Diagnostic ?? LangErrorRuntime.CreateRawThrowDiagnostic(Value, position);
}
