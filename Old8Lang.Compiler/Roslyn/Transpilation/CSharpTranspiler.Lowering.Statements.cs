using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.LangParser;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>语句级降级：标量赋值与返回直接使用原生类型，位置标记只在可能需要时发射。</summary>
public sealed partial class CSharpTranspiler
{
    /// <summary>当前语句是否含有依赖环境位置的动态操作。</summary>
    private bool _needsMark;

    /// <summary>当前函数体内是否出现过需要位置标记的语句，即可能进入动态运行时。</summary>
    private bool _functionUsesRuntime;

    private SourcePosition _statementPosition;

    /// <summary>顶层直线代码中已经赋值的变量，后续顶层代码读取无需检查初始化。</summary>
    private HashSet<string> _definiteTopLevel = new(StringComparer.Ordinal);

    /// <summary>lambda 创建时已确定赋值的顶层变量；其函数体只能依赖这份快照。</summary>
    private readonly Dictionary<BlockStatement, HashSet<string>> _definiteAtCreation =
        new(ReferenceEqualityComparer.Instance);

    private bool _straightLineTopLevel;

    private string LocationMark(SourcePosition position)
    {
        var file = !string.IsNullOrEmpty(position.FileName) ? position.FileName : _sourcePath;
        return "global::Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.Mark(" +
               $"{CSharpLiteralEncoder.String(file)}, {position.Line}, {Math.Max(0, position.Column)});";
    }

    private void WriteLineDirective(CSharpSourceWriter writer, SourcePosition position)
    {
        var file = !string.IsNullOrEmpty(position.FileName) ? position.FileName : _sourcePath;
        writer.WriteRaw($"#line {position.Line} {CSharpLiteralEncoder.String(file)}\n");
    }

    private void EmitLoweredStatement(CSharpSourceWriter writer, OldStatement statement)
    {
        var outerNeedsMark = _needsMark;
        var outerPosition = _statementPosition;
        var outerStraightLine = _straightLineTopLevel;
        _needsMark = !CanOmitMark(statement);
        if (statement.Position.Line > 0) _statementPosition = statement.Position;
        _straightLineTopLevel = outerStraightLine && statement is SetStatement;
        var start = writer.Checkpoint();
        if (statement.Position.Line > 0) WriteLineDirective(writer, statement.Position);
        try
        {
            EmitStatementCore(writer, statement);
            if (!_needsMark) return;
            _functionUsesRuntime = true;
            if (statement.Position.Line > 0) writer.InsertLine(start, LocationMark(statement.Position));
        }
        finally
        {
            _needsMark = outerNeedsMark;
            _statementPosition = outerPosition;
            _straightLineTopLevel = outerStraightLine;
        }
    }

    /// <summary>这些语句是否需要位置，完全由其中的表达式决定；其余语句一律保留标记。</summary>
    private static bool CanOmitMark(OldStatement statement) => statement switch
    {
        SetStatement { Id: not null, LeftExpression: null, DestructuringPattern: null, Value: not ResultPropagationExpression }
            => true,
        ReturnStatement or FuncRunStatement or IfStatement or BlockStatement or BreakStatement or ContinueStatement
            => true,
        SetStatement
        {
            LeftExpression: Operation { Opera: LangTokenType.Dot, Right: LangId }, DestructuringPattern: null,
            Value: not ResultPropagationExpression
        } => true,
        SetStatement
        {
            LeftExpression: IndexExpression or NestedIndexExpression, DestructuringPattern: null,
            Value: not ResultPropagationExpression
        } => true,
        WhileStatement { Invariants.Count: 0 } => true,
        FuncInit or AsyncFuncInit or ClassInit or ExtensionDeclaration or EnumInit or NativeStatement
            or ExternStatement or ImportStatement or TypeAliasDeclaration => true,
        _ => false
    };

    private string ExpressionStatement(LangExpression expression)
    {
        var code = EmitExpression(expression);
        // 降级后的运算不再是调用表达式，不能单独成句。
        return _typedLowering && expression is Operation { Opera: not (LangTokenType.Dot or LangTokenType.QuestionDot) }
            or TernaryExpression
            ? $"_ = {code};"
            : code + ";";
    }

    private void MarkTopLevelAssigned(string name)
    {
        _topLevelAssignedInEmit.Add(name);
        if (_straightLineTopLevel && _functionDepth == 0) _definiteTopLevel.Add(name);
    }

    /// <summary>别名可能遮蔽标量注解名，须保留运行期校验，不走标量快速路径。</summary>
    private static bool IsPlainScalarAnnotation(string? annotation) =>
        !string.IsNullOrWhiteSpace(annotation) && !TypeAliasRuntime.MayRequireValidation(annotation);

    private bool TryEmitLoweredLocalSet(CSharpSourceWriter writer, LocalSlot slot, string name, SetStatement set)
    {
        var annotation = NormalizeAnnotation(set.Id?.AssumptionType) ?? slot.AnnotationText;
        if (slot.IsPrivateList)
        {
            writer.WriteLine($"{slot.CSharpName} = ({ListType}?){EmitExpression(set.Value)};");
            return true;
        }

        if (slot.ClassType is not null)
        {
            var type = SlotType(slot);
            var value = Lower(set.Value, default);
            writer.WriteLine($"{slot.CSharpName} = " + (TryCoerce(value, type, out var code)
                ? $"{code};"
                : $"{AssignNative(value.Code, type, annotation!, name, set)};"));
            return true;
        }

        if (slot.ClrType is null) return false;
        if (!IsPlainScalarAnnotation(annotation)) return false;
        EmitScalarAssignment(writer, slot.CSharpName, StaticType.FromClr(slot.ClrType), annotation!, name, set);
        return true;
    }

    private void EmitScalarAssignment(CSharpSourceWriter writer, string target, StaticType type, string annotation,
        string name, SetStatement set)
    {
        writer.WriteLine($"{target} = {LowerScalarValue(set.Value, type, annotation, name, set)};");
    }

    private string AssignmentArguments(string annotation, string name, SetStatement set) =>
        $"{CSharpLiteralEncoder.String(annotation)}, {CSharpLiteralEncoder.String(name)}, " +
        SourceArguments(set.Position);

    /// <summary>把值降级为目标标量类型：已证明的直接使用，动态值经 <c>IlFast.AssignXxx</c> 校验拆箱。</summary>
    private string LowerScalarValue(LangExpression value, StaticType type, string annotation, string name,
        SetStatement set, bool isField = false)
    {
        if (type.Kind == StaticKind.Int &&
            value is Operation { Opera: LangTokenType.Plus, Left: { } leftOperand, Right: { } rightOperand })
        {
            var left = Lower(leftOperand, default);
            var right = Lower(rightOperand, default);
            if (left.Type.Kind == StaticKind.Int && right.Type.IsObject)
            {
                return $"{FastOps}.AddAssignInt({left.Code}, {right.Code}, " +
                       $"{AssignmentArguments(annotation, name, set)})";
            }

            _loweredLeaves[leftOperand] = left;
            _loweredLeaves[rightOperand] = right;
        }

        var lowered = LowerForSlot(value, type);
        var suffix = isField && type.Kind == StaticKind.Int ? "Field" : string.Empty;
        return TryCoerce(lowered, type, out var code)
            ? code
            : $"{FastOps}.Assign{type.Kind}{suffix}({lowered.Code}, {AssignmentArguments(annotation, name, set)})";
    }

    private bool TryEmitLoweredTopLevelSet(CSharpSourceWriter writer, string name, SetStatement set)
    {
        var slot = _plan.TopLevel[name];
        var type = StaticType.FromClr(slot.CSharpType);
        if (!type.IsScalar) return false;
        var annotation = NormalizeAnnotation(set.Id?.AssumptionType);
        // 标量槽位只来自同名标量注解或一致的推断；没有注解时以槽位类型为准，二者的校验结果相同。
        var effective = annotation ?? (_topLevelAnnotations.TryGetValue(name, out var known) ? known : null);
        if (effective is null)
        {
            var inferred = LowerForSlot(set.Value, type);
            if (!TryCoerce(inferred, type, out var code))
            {
                _loweredLeaves[set.Value] = inferred;
                return false;
            }

            WriteTopLevelScalar(writer, name, type, code);
            return true;
        }

        if (!IsPlainScalarAnnotation(effective) || TryScalarClrType(effective) != slot.CSharpType) return false;
        if (annotation is not null)
            writer.WriteLine($"{GlobalAnnotationFieldName(name)} = {CSharpLiteralEncoder.String(annotation)};");
        WriteTopLevelScalar(writer, name, type, LowerScalarValue(set.Value, type, effective, name, set));
        return true;
    }

    private void WriteTopLevelScalar(CSharpSourceWriter writer, string name, StaticType type, string code)
    {
        writer.WriteLine($"{GlobalFieldName(name)} = " +
                         $"{(type.Kind == StaticKind.String ? $"{FastOps}.TopLevelString({code})" : code)};");
        if (!_definiteTopLevel.Contains(name)) writer.WriteLine($"{GlobalInitName(name)} = true;");
        MarkTopLevelAssigned(name);
    }

    private string EmitLoweredReturnValue(ReturnStatement statement)
    {
        var annotation = _currentReturnAnnotation?.Trim();
        var value = Lower(statement.Expression!, default);
        if (_coreReturn.IsNative)
        {
            // int 不自动视为 double：动态形态保留返回值的 int 身份。
            if (value.Type.Kind != StaticKind.Int || _coreReturn.Kind == StaticKind.Int)
            {
                if (TryCoerce(value, _coreReturn, out var code)) return code;
            }

            _returnProven = false;
            _needsMark = true;
            return ConvertNative(ConvertReturn(value.Code, annotation!, statement), _coreReturn);
        }

        if (string.IsNullOrEmpty(annotation) || annotation is "void" or "any" or "object" or "function" or "null")
            return value.Code;
        if (IsPlainScalarAnnotation(annotation) && value.Type.IsScalar &&
            value.Type == StaticType.FromClr(TryScalarClrType(annotation)))
        {
            return value.Code;
        }

        _needsMark = true;
        return ConvertReturn(value.Code, annotation, statement);
    }

    private string ConvertReturn(string code, string annotation, ReturnStatement statement) =>
        $"{DynamicOps}.ConvertReturnValue({code}, {CSharpLiteralEncoder.String(annotation)}, " +
        $"{PositionExpression(statement.Position)})";

    /// <summary>直接 lambda 的返回类型推断：允许减、乘、除等新降级的标量运算。</summary>
    private bool TryInferLoweredScalar(LangExpression expression, out string type)
    {
        type = string.Empty;
        if (!_typedLowering) return false;
        var needsMark = _needsMark;
        var lowered = Lower(expression, default);
        _needsMark = needsMark;
        if (!lowered.Type.IsScalar) return false;
        type = lowered.Type.ClrText.TrimEnd('?');
        return true;
    }
}
