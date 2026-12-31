using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>
/// 列表操作与函数值调用的降级：生成 <c>IlFast</c> 的内联快速路径，位置随实参传入冷路径，
/// 因此所在语句不必标记位置。
/// </summary>
public sealed partial class CSharpTranspiler
{
    /// <summary>通用发射路径返回的代码自带位置，不依赖语句标记。</summary>
    private bool _selfLocated;

    private string SelfLocated(string code)
    {
        _selfLocated = true;
        // 冷路径与被调函数可能进入动态运行时，所在函数仍需要处理器作用域。
        _functionUsesRuntime = true;
        return code;
    }

    /// <summary>通用路径发射；除非结果自带位置，否则所在语句须标记位置。</summary>
    private string EmitUnloweredExpression(LangExpression expression)
    {
        var outerNeedsMark = _needsMark;
        _needsMark = false;
        _selfLocated = false;
        var code = EmitExpressionCore(expression);
        _needsMark |= outerNeedsMark || !_selfLocated;
        _selfLocated = false;
        return code;
    }

    /// <summary>语句位置与调用位置，供冷路径先标记语句、再以调用位置报错。</summary>
    private string CallSiteArguments(SourcePosition call) =>
        $"{SourceArguments(_statementPosition)}, {(call.Line > 0 ? call.Line : 1)}, {Math.Max(0, call.Column)}";

    /// <summary><c>char</c> 可隐式转换为 <c>int</c>，除 int 外的下标须显式按 object 传递。</summary>
    private static string IndexArgument(Lowered key) =>
        key.Type.Kind is StaticKind.Int or StaticKind.Object ? key.Code : $"(object?)({key.Code})";

    private Lowered LowerIndexRead(LangExpression target, LangExpression key)
    {
        var collection = Lower(target, default);
        var index = Lower(key, default);
        _functionUsesRuntime = true;
        return new Lowered($"{FastOps}.GetItem({collection.Code}, {IndexArgument(index)}, " +
                           $"{SourceArguments(_statementPosition)})", StaticType.Object);
    }

    private bool TryEmitItemWrite(CSharpSourceWriter writer, SetStatement set)
    {
        var (target, key) = set.LeftExpression switch
        {
            IndexExpression index => (index.Target, index.Key),
            NestedIndexExpression nested => (nested.Target, nested.Index),
            _ => default((LangExpression?, LangExpression?))
        };
        if (target is null || key is null) return false;
        var collection = Lower(target, default);
        var subscript = Lower(key, default);
        var value = Lower(set.Value, default);
        var elementAnnotation = RuntimeAnnotation(TryGetListElementAnnotation(TryGetDeclaredAnnotation(target)));
        if (elementAnnotation is not null)
        {
            value = new Lowered("global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                                $"{value.Code}, {CSharpLiteralEncoder.String(elementAnnotation)}, " +
                                $"\"列表元素\", {PositionExpression(set.Position)})", StaticType.Object);
            _needsMark = true;
        }
        _functionUsesRuntime = true;
        writer.WriteLine($"{FastOps}.SetItem({collection.Code}, {IndexArgument(subscript)}, {value.Code}, " +
                         $"{SourceArguments(_statementPosition)});");
        return true;
    }

    private bool TryEmitListAdd(LangExpression target, string receiver, string methodName,
        IReadOnlyList<LangExpression> arguments, IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position, out string code)
    {
        code = string.Empty;
        if (!_typedLowering || methodName != "Add" || namedArguments.Count != 0 ||
            arguments is not [not SpreadElementExpression])
            return false;
        var value = Lower(arguments[0], default);
        var method = (IsPrivateList(target) ? "Private" : string.Empty) + "ListAdd" +
                     (value.Type.IsNative ? "Value" : string.Empty);
        code = SelfLocated($"{FastOps}.{method}({receiver}, {value.Code}, {_managerExpression}, " +
                           $"{CallSiteArguments(position)})");
        return true;
    }

    /// <summary>列表的 <c>Count</c> / <c>Length</c>，属性与方法两种写法；其他接收者走原有桥接。</summary>
    private bool TryEmitListCount(string receiver, string name, string method, SourcePosition position,
        out string code)
    {
        code = string.Empty;
        if (!_typedLowering || name is not ("Count" or "Length")) return false;
        code = SelfLocated($"{FastOps}.{method}({receiver}, {CSharpLiteralEncoder.String(name)}, " +
                           $"{_managerExpression}, {CallSiteArguments(position)})");
        return true;
    }

    private bool TryEmitFixedInvocation(string callable, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position, out string code)
    {
        code = string.Empty;
        if (!_typedLowering || namedArguments.Count != 0 || arguments.Count > MaxFixedParameters ||
            arguments.Any(static argument => argument is SpreadElementExpression))
            return false;
        code = SelfLocated($"{FastOps}.Invoke({string.Join(", ", arguments.Select(EmitExpression).Prepend(callable))}, " +
                           $"{CallSiteArguments(position)})");
        return true;
    }
}
