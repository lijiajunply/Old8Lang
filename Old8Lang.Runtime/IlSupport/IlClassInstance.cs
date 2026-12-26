using Old8Lang.AST;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译生成的用户类实例基类：动态成员读写与实例方法分派。</summary>
public enum IlMemberAccess
{
    Public,
    Protected,
    Private
}

public abstract class IlClassInstance
{
    /// <summary>构造或对象初始化器的嵌套深度，供 init 属性写入约束使用。</summary>
    internal int InitializationDepth;

    public abstract string ClassName { get; }
    public override string ToString() => ClassName;
    public virtual bool IsRecordInstance => RecordFields is not null;
    public virtual IReadOnlyList<(string Name, string Type)>? RecordFields => null;
    public virtual bool IsUnionInstance => false;
    public virtual string? UnionTypeName => null;
    public virtual string? UnionTagName => null;
    public virtual IReadOnlyList<object?>? UnionPayload => null;
    public virtual string[] UnionTypeArguments => [];
    public virtual string[] UnionGenericParameters => [];
    public virtual string? UnionDeclarationIdentity => null;
    public virtual IReadOnlyList<(string Name, IReadOnlyList<(string Name, string Type)> Fields)>? UnionTags => null;
    public virtual void SetUnionTypeArguments(string[] typeArguments) { }
    public virtual object CreateUnionFromTemplate(string tagName, IReadOnlyList<object?> payload) =>
        throw new InvalidOperationException($"类型 '{ClassName}' 不是 union，不能恢复实例");
    public virtual bool IsAssignableTo(string typeName) =>
        string.Equals(ClassName, typeName, StringComparison.Ordinal);
    public virtual void MarkRequiredAssigned(string memberName) { }
    public virtual bool HasMethodNamed(string name) => false;
    public virtual bool HasInstanceMethodWithParameterCount(string name, int parameterCount) => false;
    public virtual string? GetInstanceMethodReturnAnnotation(string name, int parameterCount) => null;
    /// <summary>需要运行期约束校验（别名/精化/强类型/字面量）的字段注解；普通字段返回 null。</summary>
    public virtual string? GetConstrainedFieldAnnotation(string name) => null;
    public virtual IlMemberAccess? GetFieldAccess(string name) => null;
    public virtual IlMemberAccess? GetMethodAccess(string name) => null;
    public virtual IEnumerable<KeyValuePair<string, object?>> GetJsonMembers() => [];
    public virtual bool TryGetMissingRequired(out string memberName)
    {
        memberName = string.Empty;
        return false;
    }
    public virtual IlClassInstance CloneRecord() =>
        throw new InvalidOperationException($"类型 '{ClassName}' 不是 record，不能执行 with 复制");
    /// <summary>浅复制实例；副本不继承初始化状态。</summary>
    protected IlClassInstance CloneInstance()
    {
        var clone = (IlClassInstance)MemberwiseClone();
        clone.InitializationDepth = 0;
        return clone;
    }

    public abstract bool TryGetField(string name, out object? value);
    public abstract bool TrySetField(string name, object? value);
    protected abstract bool TryInvokeMethod(string name, IlCallArguments call, out object? result);

    public object? GetField(string name, SourcePosition position)
    {
        if (TryGetField(name, out var value)) return value;
        throw new AttributeError(position, name, ClassName);
    }

    public void SetField(string name, object? value, SourcePosition position)
    {
        if (TrySetField(name, value)) return;
        throw new AttributeError(position, name, ClassName);
    }

    public object? InvokeMethod(string name, object?[] arguments, SourcePosition position) =>
        InvokeMethod(name, new IlCallArguments(arguments, []), position);

    public object? InvokeMethod(string name, IlCallArguments call, SourcePosition position)
    {
        if (TryInvokeMethod(name, call, out var result)) return result;
        throw new AttributeError(position, name, ClassName, true);
    }

    public bool TryInvokeMethodValue(string name, IlCallArguments call, out object? result) =>
        TryInvokeMethod(name, call, out result);

    public bool HasMethod(string name)
    {
        if (TryInvokeMethod(name, new IlCallArguments([], []), out _)) return true;
        return false;
    }
}
