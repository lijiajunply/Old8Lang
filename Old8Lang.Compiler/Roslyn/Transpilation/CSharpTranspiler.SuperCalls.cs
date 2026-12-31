using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitSuperMember(Operation operation)
    {
        ClassDecl? currentClass = null;
        if (_currentClassName is null || !_classes.TryGetValue(_currentClassName, out currentClass) ||
            currentClass.ParentName is null)
        {
            var className = currentClass?.Name ?? _currentClassName ?? "unknown";
            return "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.ThrowInvalidOperation(" +
                   $"{CSharpLiteralEncoder.String($"类 '{className}' 没有父类")}, {PositionExpression(operation.Position)})";
        }

        _classes.TryGetValue(currentClass.ParentName, out var parent);
        if (parent is null && !currentClass.IsBusinessError)
        {
            return "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.ThrowInvalidOperation(" +
                   $"{CSharpLiteralEncoder.String($"类 '{currentClass.Name}' 没有父类")}, {PositionExpression(operation.Position)})";
        }

        if (operation.Right is LangId fieldId)
        {
            if (parent is not null && TryFindMember(parent, fieldId.IdName, out var field, out _, out var fieldOwner) &&
                field is not null)
            {
                return field.IsStatic
                    ? StaticFieldReadExpression(fieldOwner, field)
                    : $"global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.GetMember(this, " +
                      $"{CSharpLiteralEncoder.String(fieldId.IdName)}, {PositionExpression(operation.Position)}, {_managerExpression})";
            }

            return "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.ThrowAttributeError(" +
                   $"{CSharpLiteralEncoder.String(parent?.Name ?? currentClass.ParentName)}, " +
                   $"{CSharpLiteralEncoder.String(fieldId.IdName)}, {PositionExpression(operation.Position)})";
        }

        var (methodName, arguments, namedArguments, position) = ExtractCall(operation.Right, operation.Position);
        if (parent is not null && string.Equals(methodName, parent.Name, StringComparison.Ordinal))
        {
            methodName = "init";
        }

        if (methodName == "init" && currentClass.IsBusinessError &&
            (parent is null ||
             !TryFindMember(parent, "init", out _, out var parentInit, out _) ||
             parentInit is null))
        {
            return "global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.InitializeBusinessBaseFromArgs(" +
                   $"this, {EmitCallArguments(arguments, namedArguments, position)}, " +
                   $"{PositionExpression(position)})";
        }

        var superMethods = parent is null ? [] : CollectClassMethods(parent, methodName, false);
        if (parent is null || superMethods.Count == 0)
        {
            return "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.ThrowMethodNotFound(" +
                   $"{CSharpLiteralEncoder.String(parent?.Name ?? currentClass.ParentName)}, " +
                   $"{CSharpLiteralEncoder.String(methodName)}, {PositionExpression(position)})";
        }

        if (superMethods.Count > 1)
        {
            return EmitMethodOverloadCall(methodName, position, superMethods, arguments, namedArguments,
                method => $"base.{method.CSharpMethodName}");
        }

        return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
               $"base.{superMethods[0].CSharpMethodName}(" +
               $"{EmitCallArguments(arguments, namedArguments, position)}))";
    }

}
