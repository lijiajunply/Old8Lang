using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private readonly HashSet<string> _constNames = new(StringComparer.Ordinal);
    private readonly HashSet<SetStatement> _constDeclarations = [];

    private void InitializeConstants()
    {
        _constNames.Clear();
        _constDeclarations.Clear();
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            if (statement is SetStatement { Id: { } id } set &&
                NormalizeAnnotation(id.AssumptionType) is { } annotation &&
                annotation.Equals("const", StringComparison.OrdinalIgnoreCase))
            {
                _constNames.Add(id.IdName);
            }
        }

        CollectConstDeclarations(_program);
    }

    private void CollectConstDeclarations(OldStatement statement)
    {
        switch (statement)
        {
            case SetStatement { Id: { } id } set:
                var annotation = NormalizeAnnotation(id.AssumptionType);
                if (annotation is not null && annotation.Equals("const", StringComparison.OrdinalIgnoreCase))
                {
                    _constDeclarations.Add(set);
                }

                CollectConstDeclarationsInExpression(set.Value);
                break;
            case DeferStatement defer:
                CollectConstDeclarations(defer.Statement);
                break;
            case ClassInit classInit:
                CollectConstDeclarations(classInit.Body);
                break;
            case ClassFuncInitStatement classMethod:
                CollectConstDeclarations(classMethod.Function.Body);
                break;
            case UsingStatement usingStatement:
                CollectConstDeclarations(usingStatement.BlockStatement);
                break;
            case AsyncForInStatement asyncForIn:
                CollectConstDeclarations(asyncForIn.Body);
                break;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements)) CollectConstDeclarations(child);
                break;
            case FuncInit func:
                CollectConstDeclarations(func.Body);
                break;
            case AsyncFuncInit asyncFunc:
                CollectConstDeclarations(asyncFunc.Body);
                break;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children) CollectConstDeclarations(child.Block);
                if (ifStatement.ElseBlock is not null) CollectConstDeclarations(ifStatement.ElseBlock);
                break;
            case WhileStatement whileStatement:
                CollectConstDeclarations(whileStatement.Block);
                break;
            case ForStatement forStatement:
                CollectConstDeclarations(forStatement.Block);
                break;
            case ForInStatement forIn:
                CollectConstDeclarations(forIn.Body);
                break;
            case TryStatement tryStatement:
                CollectConstDeclarations(tryStatement.TryBlock);
                foreach (var clause in tryStatement.CatchClauses) CollectConstDeclarations(clause.Body);
                if (tryStatement.ElseBlock is not null) CollectConstDeclarations(tryStatement.ElseBlock);
                if (tryStatement.FinallyBlock is not null) CollectConstDeclarations(tryStatement.FinallyBlock);
                break;
        }
    }

    private void CollectConstDeclarationsInExpression(LangExpression? expression)
    {
        switch (expression)
        {
            case LambdaExpression lambda:
                CollectConstDeclarations(lambda.Body);
                break;
            case TupleLiteralExpression tuple:
                foreach (var element in tuple.Elements)
                    CollectConstDeclarationsInExpression(element);
                break;
            case Operation operation:
                CollectConstDeclarationsInExpression(operation.Left);
                CollectConstDeclarationsInExpression(operation.Right);
                break;
            case CallExpression call:
                foreach (var argument in call.Arguments)
                    CollectConstDeclarationsInExpression(argument);
                break;
            case FunctionCallExpression functionCall:
                CollectConstDeclarationsInExpression(functionCall.FunctionExpression);
                foreach (var argument in functionCall.Arguments)
                    CollectConstDeclarationsInExpression(argument);
                break;
        }
    }

    private static string? NormalizeAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return null;
        return annotation.Trim();
    }

    private bool IsConstAssignment(string name, SetStatement set) =>
        _constNames.Contains(name) && !_constDeclarations.Contains(set);

    private void EmitTopLevelSet(CSharpSourceWriter writer, string name, SetStatement set)
    {
        if (_typedLowering && TryEmitLoweredTopLevelSet(writer, name, set)) return;
        _needsMark = true;
        var annotation = NormalizeAnnotation(set.Id?.AssumptionType);
        var effectiveAnnotation = annotation ??
                                  (_topLevelAnnotations.TryGetValue(name, out var known) ? known : null);
        var field = GlobalFieldName(name);
        var annotationField = GlobalAnnotationFieldName(name);
        var valueTemp = "__val_" + _localCounter++;
        writer.WriteLine($"object? {valueTemp} = {EmitExpression(set.Value)};");
        if (annotation is not null)
        {
            writer.WriteLine(
                $"{valueTemp} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                $"{valueTemp}, {CSharpLiteralEncoder.String(annotation)}, {CSharpLiteralEncoder.String(name)}, " +
                $"{PositionExpression(set.Position)});");
            writer.WriteLine($"{annotationField} = {CSharpLiteralEncoder.String(annotation)};");
        }
        else
        {
            writer.WriteLine(
                $"{valueTemp} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                $"{valueTemp}, {annotationField}, {CSharpLiteralEncoder.String(name)}, " +
                $"{PositionExpression(set.Position)});");
        }

        writer.WriteLine(EmitTopLevelAssignValue(name, valueTemp) + ";");
        writer.WriteLine($"{GlobalInitName(name)} = true;");
        MarkTopLevelAssigned(name);
    }

    private void EmitLocalSet(CSharpSourceWriter writer, LocalSlot slot, string name, SetStatement set)
    {
        if (_typedLowering && TryEmitLoweredLocalSet(writer, slot, name, set)) return;
        var annotation = RuntimeAnnotation(NormalizeAnnotation(set.Id?.AssumptionType));
        if (annotation is not null || slot.AnnotationText is not null) _needsMark = true;
        if (slot.ClrType is not null)
        {
            var effectiveAnnotation = annotation ?? RuntimeAnnotation(slot.AnnotationText);
            if (TryEmitTypedExpression(set.Value, slot.ClrType, out var typedValue))
            {
                writer.WriteLine($"{slot.CSharpName} = {typedValue};");
                return;
            }

            var valueTemp = "__val_" + _localCounter++;
            writer.WriteLine(
                $"object? {valueTemp} = {EmitExpression(set.Value)};");
            if (!string.IsNullOrWhiteSpace(effectiveAnnotation))
            {
                writer.WriteLine(
                    $"{valueTemp} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                    $"{valueTemp}, {CSharpLiteralEncoder.String(effectiveAnnotation)}, " +
                    $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(set.Position)});");
            }

            writer.WriteLine($"{slot.CSharpName} = {ConvertObjectToScalar(valueTemp, slot.ClrType)};");
            return;
        }

        var valueTemp2 = "__val_" + _localCounter++;
        writer.WriteLine(
            $"object? {valueTemp2} = {EmitExpression(set.Value)};");
        if (annotation is not null)
        {
            writer.WriteLine(
                $"{valueTemp2} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                $"{valueTemp2}, {CSharpLiteralEncoder.String(annotation)}, {CSharpLiteralEncoder.String(name)}, " +
                $"{PositionExpression(set.Position)});");
            if (slot.AnnotationName is not null)
            {
                writer.WriteLine($"{slot.AnnotationName} = {CSharpLiteralEncoder.String(annotation)};");
            }
        }
        else if (slot.AnnotationName is not null ||
                 RuntimeAnnotation(slot.AnnotationText) is not null)
        {
            var constraint = slot.AnnotationName ??
                             CSharpLiteralEncoder.String(RuntimeAnnotation(slot.AnnotationText));
            writer.WriteLine(
                $"{valueTemp2} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                $"{valueTemp2}, {constraint}, {CSharpLiteralEncoder.String(name)}, " +
                $"{PositionExpression(set.Position)});");
        }

        if (slot.HasDeletion) writer.WriteLine($"{slot.AliveName} = true;");
        writer.WriteLine($"{slot.CSharpName} = {valueTemp2};");
    }
    private void EmitLeftSet(CSharpSourceWriter writer, SetStatement set)
    {
        if (_typedLowering && (TryEmitFieldWrite(writer, set) || TryEmitItemWrite(writer, set))) return;
        _needsMark = true;
        if (set.LeftExpression is Operation { Opera: LangTokenType.Dot, Left: { } staticReceiver, Right: LangId staticMember } &&
            TryResolveStaticClassReceiver(staticReceiver, out var staticClass, out _))
        {
            if (!TryFindStaticField(staticClass, staticMember.IdName, out var staticField, out var staticOwner))
            {
                if (TryFindPropertySetter(staticClass, staticMember.IdName, out var staticSetter, out var setterOwner) &&
                    staticSetter.IsStatic)
                {
                    if (!CanAccessMember(staticSetter.IsPrivate, staticSetter.IsProtected, setterOwner))
                    {
                        throw new AccessViolationError(set.LeftExpression, staticMember.IdName, staticClass.Name,
                            staticSetter.IsPrivate ? "private" : "protected");
                    }

                    writer.WriteLine(
                        $"{_globalPrefix}{staticSetter.CSharpMethodName}(" +
                        $"new global::Old8Lang.Runtime.IlSupport.IlCallArguments(" +
                        $"new object?[] {{ {EmitExpression(set.Value)} }}, " +
                        $"global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>()));");
                    return;
                }

                throw new FieldNotDeclaredError(set.LeftExpression, staticMember.IdName, staticClass.Name);
            }

            if (!CanAccessMember(staticField.IsPrivate, staticField.IsProtected, staticOwner))
            {
                throw new AccessViolationError(set.LeftExpression, staticMember.IdName, staticClass.Name,
                    staticField.IsPrivate ? "private" : "protected");
            }

            var staticValue = EmitExpression(set.Value);
            var staticAnnotation = RuntimeAnnotation(staticField.Annotation);
            if (staticAnnotation is not null)
            {
                staticValue = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                              $"{staticValue}, {CSharpLiteralEncoder.String(staticAnnotation)}, " +
                              $"{CSharpLiteralEncoder.String(staticMember.IdName)}, {PositionExpression(set.Position)})";
            }

            writer.WriteLine(StaticFieldWriteStatement(staticOwner, staticField, staticValue));
            return;
        }

        if (set.LeftExpression is Operation { Opera: LangTokenType.Dot, Left: SuperExpression, Right: LangId superMember })
        {
            ClassDecl? currentClass = null;
            if (_currentClassName is null || !_classes.TryGetValue(_currentClassName, out currentClass) ||
                currentClass.ParentName is null)
            {
                var className = currentClass?.Name ?? _currentClassName ?? "unknown";
                writer.WriteLine(
                    "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.ThrowInvalidOperation(" +
                    $"{CSharpLiteralEncoder.String($"类 '{className}' 没有父类")}, {PositionExpression(set.Position)});");
                return;
            }

            if (TryFindMember(currentClass, superMember.IdName, out _, out _, out _))
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SetProperty(" +
                    $"this, {CSharpLiteralEncoder.String(superMember.IdName)}, {EmitExpression(set.Value)}, " +
                    $"{PositionExpression(set.Position)});");
                return;
            }

            throw new FieldNotDeclaredError(set.LeftExpression, superMember.IdName, currentClass.Name);
        }

        string? fieldAnnotation = null;
        if (set.LeftExpression is Operation { Opera: LangTokenType.Dot, Left: { } leftExpr, Right: LangId memberId })
        {
            var receiverClass = ResolveKnownReceiverClass(leftExpr);
            if (receiverClass is not null)
            {
                if (_classes.TryGetValue(receiverClass, out var knownReceiver) &&
                    !TryFindMember(knownReceiver, memberId.IdName, out var knownField, out var knownMethod, out _) &&
                    !TryFindPropertySetter(knownReceiver, memberId.IdName, out _, out _) &&
                    (knownMethod is not null ||
                     TryFindMember(knownReceiver, PropertyRuntime.GetterName(memberId.IdName), out _, out _, out _)))
                {
                    writer.WriteLine(
                        "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.ThrowFieldNotDeclared(" +
                        $"{CSharpLiteralEncoder.String(receiverClass)}, " +
                        $"{CSharpLiteralEncoder.String(memberId.IdName)}, {PositionExpression(set.Position)});");
                    return;
                }

                if (_classes.TryGetValue(receiverClass, out var invariantReceiver) &&
                    TryFindMember(invariantReceiver, memberId.IdName, out var invariantField, out _, out var invariantOwner) &&
                    invariantField is { IsPrivate: true } &&
                    !CanAccessMember(invariantField.IsPrivate, invariantField.IsProtected, invariantOwner) &&
                    invariantOwner.InvariantContract?.FieldKinds.ContainsKey(memberId.IdName) == true)
                {
                    writer.WriteLine(
                        $"throw new global::Old8Lang.Error.AccessViolationError(" +
                        $"{PositionExpression(set.Position)}, " +
                        $"{CSharpLiteralEncoder.String(memberId.IdName)}, " +
                        $"{CSharpLiteralEncoder.String(receiverClass)}, \"private\");");
                    return;
                }

                ValidateFieldAssignment(
                    (Operation)set.LeftExpression,
                    receiverClass,
                    memberId.IdName);
                if (_classes.TryGetValue(receiverClass, out var receiverDecl))
                {
                    fieldAnnotation = FindFieldDecl(receiverDecl, memberId.IdName)?.Annotation;
                    if (!string.IsNullOrWhiteSpace(fieldAnnotation) && leftExpr is LangId receiverId &&
                        receiverDecl.Node.Syntax.GenericParameters is { Count: > 0 } genericParameters &&
                        TryResolveReceiverClassTypeArguments(receiverId, out var typeArguments))
                    {
                        fieldAnnotation = ReplaceGenericTypeParameters(fieldAnnotation!, genericParameters,
                            typeArguments);
                    }
                }
            }
        }

        var value = EmitExpression(set.Value);
        if (set.LeftExpression is IndexExpression indexWrite &&
            TryGetListElementAnnotation(TryGetDeclaredAnnotation(indexWrite.Target)) is { } indexElementAnnotation)
        {
            var runtimeElementAnnotation = RuntimeAnnotation(indexElementAnnotation);
            if (runtimeElementAnnotation is not null)
            {
                value = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateType(" +
                        $"{value}, {CSharpLiteralEncoder.String(runtimeElementAnnotation)}, " +
                        $"\"列表元素\", {PositionExpression(set.Position)})";
            }
        }
        var runtimeFieldAnnotation = RuntimeAnnotation(fieldAnnotation);
        if (runtimeFieldAnnotation is not null &&
            set.LeftExpression is Operation { Right: LangId annotatedMember })
        {
            var validated = NewTemp();
            writer.WriteLine($"object? {validated} = {value};");
            writer.WriteLine(
                $"{validated} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateFieldType(" +
                $"{validated}, {CSharpLiteralEncoder.String(runtimeFieldAnnotation)}, " +
                $"{CSharpLiteralEncoder.String(annotatedMember.IdName)}, {PositionExpression(set.Position)});");
            value = validated;
        }
        switch (set.LeftExpression)
        {
            case IndexExpression index:
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SetIndex({EmitExpression(index.Target)}, {EmitExpression(index.Key)}, {value});");
                break;
            case NestedIndexExpression nested:
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SetIndex({EmitExpression(nested.Target)}, {EmitExpression(nested.Index)}, {value});");
                break;
            case SliceExpression slice:
                writer.WriteLine(
                    "global::Old8Lang.Execution.SliceAssignmentRuntime.Assign(" +
                    $"{EmitIdentifier(slice.Id)}, " +
                    $"{(slice.Start is null ? "0" : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({EmitExpression(slice.Start)})")}, " +
                    $"{(slice.End is null ? "0" : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({EmitExpression(slice.End)})")}, " +
                    $"{(slice.Step is null ? "1" : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({EmitExpression(slice.Step)})")}, " +
                    $"{(slice.Start is not null ? "true" : "false")}, {(slice.End is not null ? "true" : "false")}, {value});");
                break;
            case NestedSliceExpression nestedSlice:
                writer.WriteLine(
                    "global::Old8Lang.Execution.SliceAssignmentRuntime.Assign(" +
                    $"{EmitExpression(nestedSlice.Target)}, " +
                    $"{(nestedSlice.Start is null ? "0" : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({EmitExpression(nestedSlice.Start)})")}, " +
                    $"{(nestedSlice.End is null ? "0" : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({EmitExpression(nestedSlice.End)})")}, " +
                    $"{(nestedSlice.Step is null ? "1" : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({EmitExpression(nestedSlice.Step)})")}, " +
                    $"{(nestedSlice.Start is not null ? "true" : "false")}, {(nestedSlice.End is not null ? "true" : "false")}, {value});");
                break;
            case Operation { Opera: LangTokenType.Dot, Left: { } left, Right: LangId member }:
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SetProperty(" +
                    $"{EmitExpression(left)}, {CSharpLiteralEncoder.String(member.IdName)}, {value}, " +
                    $"{PositionExpression(set.Position)});");
                break;
            default:
                throw Unsupported($"R1 转译器暂不支持赋值目标 {set.LeftExpression!.GetType().Name}", set.Position);
        }
    }

    private void EmitDel(CSharpSourceWriter writer, DelStatement del)
    {
        var name = del.Id.IdName;
        if (_lockedNames.Contains(name) && FindLocal(name) is null)
        {
            throw new InvalidOperationError(del.Position, $"不能删除被锁定的变量 '{name}'");
        }
        if (FindLocal(name) is { IsConst: true })
        {
            throw new CompilerException($"只读变量 '{name}' 不能删除", del.Position);
        }
        if (_constNames.Contains(name) && FindLocal(name) is null)
        {
            throw new CompilerException($"只读变量 '{name}' 不能删除", del.Position);
        }

        if (FindLocal(name) is { } localSlot)
        {
            if (!localSlot.HasDeletion)
            {
                throw Unsupported($"局部变量 '{name}' 未规划删除守卫", del.Position);
            }

            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlDeleteIntrinsics.Delete(ref {localSlot.AliveName}, " +
                $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(del.Position)});");
            if (localSlot.AnnotationName is not null) writer.WriteLine($"{localSlot.AnnotationName} = null;");
            return;
        }

        if (_plan.TopLevel.TryGetValue(name, out var global))
        {
            if (!global.HasDeletion)
            {
                throw Unsupported($"变量 '{name}' 未规划删除守卫", del.Position);
            }

            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlDeleteIntrinsics.Delete(ref {GlobalAliveName(name)}, " +
                $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(del.Position)});");
            writer.WriteLine($"{GlobalAnnotationFieldName(name)} = null;");
            return;
        }

        var local = FindLocal(name) ?? throw new CompilerException($"变量 '{name}' 未声明", del.Position);
        if (!local.HasDeletion)
        {
            throw Unsupported($"局部变量 '{name}' 未规划删除守卫", del.Position);
        }

        writer.WriteLine(
            $"global::Old8Lang.Runtime.IlSupport.IlDeleteIntrinsics.Delete(ref {local.AliveName}, " +
            $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(del.Position)});");
        if (local.AnnotationName is not null) writer.WriteLine($"{local.AnnotationName} = null;");
    }

}
