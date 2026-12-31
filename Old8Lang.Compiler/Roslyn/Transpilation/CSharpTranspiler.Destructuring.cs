using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private bool TryEmitDestructuringSet(CSharpSourceWriter writer, SetStatement set)
    {
        if (set.DestructuringPattern is { } pattern)
        {
            EmitArrayRestDestructuring(writer, set.Value, pattern, set.Position);
            return true;
        }

        switch (set.LeftExpression)
        {
            case Operation { Left: LangId { IdName: "array_destruct" }, Opera: LangTokenType.LeftBracket } operation:
                EmitArrayFixedDestructuring(writer, set.Value, operation, set.Position);
                return true;
            case Operation { Left: LangId { IdName: "object_destruct" }, Opera: LangTokenType.LeftBrace } operation:
                EmitObjectDestructuring(writer, set.Value, operation, set.Position);
                return true;
            case TupleLiteralExpression tuple:
                EmitTupleDestructuring(writer, set.Value, tuple, set.Position);
                return true;
            default:
                return false;
        }
    }

    private void EmitArrayFixedDestructuring(
        CSharpSourceWriter writer,
        LangExpression value,
        Operation operation,
        SourcePosition position)
    {
        var identifiersText = operation.Right?.ToString() ?? string.Empty;
        var names = identifiersText.Split(',');
        var rhs = NewTemp();
        writer.WriteLine($"object? {rhs} = {EmitExpression(value)};");
        var staged = NewTemp();
        writer.WriteLine(
            $"object?[] {staged} = global::Old8Lang.Execution.RestDestructuringRuntime.StageArrayFixed({rhs}, {names.Length}, null, true);");
        var targets = new List<(string Name, string Value, SourcePosition Position)>();
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i].Trim();
            if (name is "null" or "" or "_") continue;
            targets.Add((name, $"{staged}[{i}]", position));
        }

        EmitValidateDestructureTargets(writer, targets);
        foreach (var target in targets)
        {
            EmitDestructuringAssign(writer, target.Name, target.Value, target.Position);
        }
    }

    private void EmitArrayRestDestructuring(
        CSharpSourceWriter writer,
        LangExpression value,
        ArrayDestructuringPattern pattern,
        SourcePosition position)
    {
        var rhs = NewTemp();
        writer.WriteLine($"object? {rhs} = {EmitExpression(value)};");
        var staged = NewTemp();
        var captureTail = !pattern.Rest.IsDiscard;
        writer.WriteLine(
            $"object?[] {staged} = global::Old8Lang.Execution.RestDestructuringRuntime.Stage({rhs}, " +
            $"{pattern.Targets.Count}, {(captureTail ? "true" : "false")});");
        var targets = new List<(string Name, string Value, SourcePosition Position)>();
        for (var i = 0; i < pattern.Targets.Count; i++)
        {
            var target = pattern.Targets[i];
            if (target.IsDiscard) continue;
            targets.Add((target.Name, $"{staged}[{i}]", position));
        }

        if (captureTail)
        {
            targets.Add((pattern.Rest.Name, $"{staged}[{pattern.Targets.Count}]", position));
        }

        EmitValidateDestructureTargets(writer, targets);
        foreach (var target in targets)
        {
            EmitDestructuringAssign(writer, target.Name, target.Value, target.Position);
        }
    }

    private void EmitTupleDestructuring(
        CSharpSourceWriter writer,
        LangExpression value,
        TupleLiteralExpression pattern,
        SourcePosition position)
    {
        var rhs = NewTemp();
        writer.WriteLine($"object? {rhs} = {EmitExpression(value)};");
        var targets = new List<(string Name, string Value, SourcePosition Position)>();
        StageTuplePattern(writer, pattern.Elements, rhs, position, targets);
        EmitValidateDestructureTargets(writer, targets);
        foreach (var target in targets)
        {
            EmitDestructuringAssign(writer, target.Name, target.Value, target.Position);
        }
    }

    private void StageTuplePattern(
        CSharpSourceWriter writer,
        IReadOnlyList<LangExpression> pattern,
        string valueExpression,
        SourcePosition position,
        List<(string Name, string Value, SourcePosition Position)> targets)
    {
        var staged = NewTemp();
        writer.WriteLine(
            $"object?[] {staged} = global::Old8Lang.Execution.RestDestructuringRuntime.StageTupleFixed(" +
            $"{valueExpression}, {pattern.Count}, null, true);");
        for (var i = 0; i < pattern.Count; i++)
        {
            var element = pattern[i];
            var elementValue = $"{staged}[{i}]";
            switch (element)
            {
                case LangId id:
                    if (id.IdName != "_") targets.Add((id.IdName, elementValue, position));
                    break;
                case TupleLiteralExpression nested:
                    StageTuplePattern(writer, nested.Elements, elementValue, nested.Position, targets);
                    break;
                default:
                    throw Unsupported("元组解构赋值只支持变量名和嵌套元组", position);
            }
        }
    }

    private void EmitObjectDestructuring(
        CSharpSourceWriter writer,
        LangExpression value,
        Operation operation,
        SourcePosition position)
    {
        var properties = (operation.Right?.ToString() ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rhs = NewTemp();
        writer.WriteLine($"object? {rhs} = {EmitExpression(value)};");
        foreach (var property in properties)
        {
            var parts = property.Split(':', 2, StringSplitOptions.TrimEntries);
            var propertyName = parts[0];
            var aliasName = parts.Length > 1 ? parts[1] : propertyName;
            var member = NewTemp();
            writer.WriteLine(
                $"object? {member} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.GetProperty(" +
                $"{rhs}, {CSharpLiteralEncoder.String(propertyName)}, {PositionExpression(position)}, {_managerExpression});");
            if (aliasName == "_") continue;
            // 按属性顺序逐个校验并立即写回：后续属性读取失败时已完成的绑定保留（与解释器一致）。
            EmitValidateDestructureTargets(writer, [(aliasName, member, position)]);
            EmitDestructuringAssign(writer, aliasName, member, position);
        }
    }

    private void EmitValidateDestructureTargets(
        CSharpSourceWriter writer,
        List<(string Name, string Value, SourcePosition Position)> targets)
    {
        foreach (var target in targets)
        {
            var annotation = ResolveDestructureTargetAnnotation(target.Name);
            if (string.IsNullOrWhiteSpace(annotation) ||
                annotation.Equals("const", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            writer.WriteLine(
                $"global::Old8Lang.Execution.RestDestructuringRuntime.ValidateFixedTarget(" +
                $"{target.Value}, {CSharpLiteralEncoder.String(annotation)}, " +
                $"{CSharpLiteralEncoder.String(target.Name)}, {PositionExpression(target.Position)});");
        }
    }

    private string? ResolveDestructureTargetAnnotation(string name)
    {
        if (FindLocal(name) is { } local)
        {
            return local.AnnotationText;
        }

        if (_topLevelAnnotations.TryGetValue(name, out var topLevel) &&
            !string.IsNullOrWhiteSpace(topLevel))
        {
            return topLevel;
        }

        if (_plan.TopLevel.TryGetValue(name, out var global))
        {
            return global.CSharpType == "object?" ? null : global.CSharpType;
        }

        if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
            TryFindMember(currentClass, name, out var field, out _, out _) && field is not null)
        {
            return field.Annotation;
        }

        return null;
    }

    private void EmitDestructuringAssign(
        CSharpSourceWriter writer,
        string name,
        string valueExpression,
        SourcePosition position)
    {
        if (name == "_") return;
        if (FindLocal(name) is { } local)
        {
            if (local.IsConst) EmitConstDestructureFailure(writer, name, position);
            if (local.HasDeletion) writer.WriteLine($"{local.AliveName} = true;");
            var assigned = local.ClrType is null
                ? SlotStore(local, valueExpression)
                : ConvertObjectToScalar(valueExpression, local.ClrType);
            writer.WriteLine($"{local.CSharpName} = {assigned};");
            return;
        }

        if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
            TryFindMember(currentClass, name, out var classField, out _, out var owner) && classField is not null)
        {
            if (!CanAccessMember(classField.IsPrivate, classField.IsProtected, owner))
            {
                throw new AccessViolationError(position, name, _currentClassName,
                    classField.IsPrivate ? "private" : "protected");
            }

            if (classField.IsStatic)
            {
                writer.WriteLine(StaticFieldWriteStatement(owner, classField, valueExpression));
            }
            else
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SetProperty(" +
                    $"this, {CSharpLiteralEncoder.String(name)}, {valueExpression}, {PositionExpression(position)});");
            }

            return;
        }

        if (_plan.TopLevel.ContainsKey(name))
        {
            if (_constNames.Contains(name)) EmitConstDestructureFailure(writer, name, position);
            writer.WriteLine(EmitTopLevelAssignValue(name, valueExpression) + ";");
            writer.WriteLine($"{GlobalInitName(name)} = true;");
            _topLevelAssignedInEmit.Add(name);
            if (_plan.TopLevel[name].HasDeletion) writer.WriteLine($"{GlobalAliveName(name)} = true;");
            return;
        }

        var slot = DeclareLocal(null, name);
        if (slot.HasDeletion) writer.WriteLine($"bool {slot.AliveName} = true;");
        writer.WriteLine($"object? {slot.CSharpName} = {valueExpression};");
    }

    private void EmitConstDestructureFailure(CSharpSourceWriter writer, string name, SourcePosition position)
    {
        writer.WriteLine(
            "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ThrowConstAssignment(" +
            $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(position)});");
    }

    private string NewTemp() => "__tmp_" + _localCounter++;
}
