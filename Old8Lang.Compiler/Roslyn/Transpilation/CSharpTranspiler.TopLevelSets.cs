using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private static bool CanInferLambdaParameterAnnotations(SetStatement set, LambdaExpression lambda)
    {
        var annotation = NormalizeAnnotation(set.Id?.AssumptionType);
        return !string.IsNullOrWhiteSpace(annotation) &&
               FunctionTypeCompatibility.TryParseShape(annotation, out var shape) &&
               shape.Parameters.Count == lambda.Parameters.Count;
    }

    private void EmitSet(CSharpSourceWriter writer, SetStatement set)
    {
        if (TryEmitDestructuringSet(writer, set))
        {
            return;
        }

        if (set.LeftExpression is not null)
        {
            EmitLeftSet(writer, set);
            return;
        }

        if (set.Id is null)
        {
            throw Unsupported("赋值缺少目标", set.Position);
        }

        if (set.Id.IdName == "_")
        {
            writer.WriteLine($"_ = {EmitExpression(set.Value)};");
            return;
        }

        if (set.Value is LambdaExpression assignedLambda)
        {
            var unannotated = assignedLambda.Parameters
                .FirstOrDefault(parameter => parameter.IdName != "_" &&
                                             string.IsNullOrEmpty(parameter.AssumptionType));
            if (unannotated is not null && !CanInferLambdaParameterAnnotations(set, assignedLambda))
            {
                throw new CompilerException(
                    $"Lambda表达式 '{set.Id.IdName}' 的参数 '{unannotated.IdName}' 缺少类型注解",
                    unannotated.Position.Line > 0 ? unannotated.Position : set.Position);
            }
        }

        var name = set.Id.IdName;
        if (FindDirectLambda(name) is { } directLambda && ReferenceEquals(directLambda.Declaration, set))
        {
            return;
        }

        ValidateCollectionAnnotationLiteral(set.Id.AssumptionType, set.Value, set.Position);
        if (set.IsLocalDeclaration ||
            (!string.IsNullOrEmpty(set.Id.AssumptionType) && FindLocal(name) is null &&
             _currentClassName is not null && _classes.TryGetValue(_currentClassName, out var owner) &&
             FindFieldDecl(owner, name) is not null))
        {
            var shadowSlot = DeclareLocal(writer, name, set.Id.AssumptionType);
            EmitLocalSet(writer, shadowSlot, name, set);
            return;
        }

        if (FindLocal(name) is { } local)
        {
            if (local.IsConst && !_constDeclarations.Contains(set))
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ThrowConstAssignment(" +
                    $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(set.Position)});");
                return;
            }

            EmitLocalSet(writer, local, name, set);
            return;
        }

        if (_plan.TopLevel.TryGetValue(name, out var global))
        {
            if (_constNames.Contains(name) && !_constDeclarations.Contains(set))
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ThrowConstAssignment(" +
                    $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(set.Position)});");
                return;
            }

            RecordTopLevelLambda(name, set);
            EmitTopLevelSet(writer, name, set);
            if (global.HasDeletion) writer.WriteLine($"{GlobalAliveName(name)} = true;");
            return;
        }

        if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
            TryFindMember(currentClass, name, out var classField, out _, out var fieldOwner) &&
            classField is not null)
        {
            if (!CanAccessMember(classField.IsPrivate, classField.IsProtected, fieldOwner))
            {
                throw new AccessViolationError(set, name, _currentClassName,
                    classField.IsPrivate ? "private" : "protected");
            }

            if (!classField.IsStatic && CurrentLayout is { } layout &&
                TryEmitFieldStore(writer, new Lowered("this", layout.Type), layout, name, set))
                return;
            _needsMark = true;
            var fieldValue = EmitExpression(set.Value);
            var runtimeFieldAnnotation = RuntimeAnnotation(classField.Annotation);
            if (runtimeFieldAnnotation is not null)
            {
                var validated = "__val_" + _localCounter++;
                writer.WriteLine($"object? {validated} = {fieldValue};");
                writer.WriteLine(
                    $"{validated} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateFieldType(" +
                    $"{validated}, {CSharpLiteralEncoder.String(runtimeFieldAnnotation)}, " +
                    $"{CSharpLiteralEncoder.String(name)}, {PositionExpression(set.Position)});");
                fieldValue = validated;
            }

            if (classField.IsStatic)
            {
                writer.WriteLine(StaticFieldWriteStatement(fieldOwner, classField, fieldValue));
            }
            else
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.SetProperty(this, " +
                    $"{CSharpLiteralEncoder.String(name)}, {fieldValue}, {PositionExpression(set.Position)});");
            }

            return;
        }

        if (_imports.Variables.TryGetValue(name, out var importedVariable))
        {
            var importedTarget = ProviderMember(importedVariable, "__g_" + importedVariable.Name);
            var importedValue = "__val_" + _localCounter++;
            writer.WriteLine($"object? {importedValue} = {EmitExpression(set.Value)};");
            var providerType = ProviderVariableSlotType(importedVariable);
            writer.WriteLine($"{importedTarget} = {ConvertValueToSlotType(providerType, importedValue)};");
            return;
        }

        var slot = DeclareLocal(writer, name, set.Id.AssumptionType);
        EmitLocalSet(writer, slot, name, set);
    }

    private string EmitTopLevelAssignExpression(string name, LangExpression value, SourcePosition position)
    {
        _ = position;
        return EmitTopLevelAssignValue(name, EmitExpression(value));
    }

    private readonly Dictionary<string, string> _providerSlotTypes = new(StringComparer.Ordinal);

    private string ProviderVariableSlotType(ImportedModuleSymbol symbol)
    {
        var key = symbol.ModulePrefix + symbol.Name;
        if (_providerSlotTypes.TryGetValue(key, out var cached)) return cached;
        var info = _imports.ImportedModules.Values.FirstOrDefault(candidate =>
            string.Equals(candidate.ModulePrefix, symbol.ModulePrefix, StringComparison.Ordinal));
        if (info is not null)
        {
            var plan = VariableSlotPlanner.Plan(info.Program);
            if (plan.TopLevel.TryGetValue(symbol.Name, out var slot))
            {
                _providerSlotTypes[key] = slot.CSharpType;
                return slot.CSharpType;
            }
        }

        _providerSlotTypes[key] = "object?";
        return "object?";
    }

    private static string ConvertValueToSlotType(string slotType, string expr) => slotType switch
    {
        "int" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({expr})",
        "double" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToDouble({expr})",
        "bool" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToBool({expr})",
        "string" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToStringValue({expr})",
        "char" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToChar({expr})",
        _ => expr
    };

    private string EmitTopLevelAssignValue(string name, string expr)
    {
        var slot = _plan.TopLevel[name];
        return $"{GlobalFieldName(name)} = {ConvertValueToSlotType(slot.CSharpType, expr)}";
    }
}
