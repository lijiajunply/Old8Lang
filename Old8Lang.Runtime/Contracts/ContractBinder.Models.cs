using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Runtime.Contracts;

public static partial class ContractBinder
{
    private static void CollectOldFields(
        ContractPredicate predicate,
        Dictionary<string, ContractScalarKind> oldFields,
        ContractClassModel model)
    {
        switch (predicate)
        {
            case ContractOldFieldPredicate old:
                oldFields[old.FieldName] = old.ScalarKind;
                model.ProtectedFieldNames.Add(old.FieldName);
                break;
            case ContractNotPredicate not:
                CollectOldFields(not.Operand, oldFields, model);
                break;
            case ContractAndPredicate and:
                CollectOldFields(and.Left, oldFields, model);
                CollectOldFields(and.Right, oldFields, model);
                break;
            case ContractOrPredicate or:
                CollectOldFields(or.Left, oldFields, model);
                CollectOldFields(or.Right, oldFields, model);
                break;
            case ContractComparisonPredicate comparison:
                CollectOldFields(comparison.Left, oldFields, model);
                CollectOldFields(comparison.Right, oldFields, model);
                break;
            case ContractArithmeticPredicate arithmetic:
                CollectOldFields(arithmetic.Left, oldFields, model);
                if (arithmetic.Right is not null)
                    CollectOldFields(arithmetic.Right, oldFields, model);
                break;
        }
    }

    private static ContractFieldModel ValidateFieldAccess(
        ContractClassModel model,
        string fieldName,
        SourcePosition position)
    {
        if (!model.IsPlainClass)
        {
            Throw(position, "成员规约中的字段读取仅支持无继承、无 mixin、非泛型的普通类");
        }

        if (!model.Fields.TryGetValue(fieldName, out var field))
        {
            Throw(position,
                $"字段 '{fieldName}' 不是本类直接声明的字段；属性或外部绑定不能用于规约谓词");
        }

        if (field.IsHidden)
        {
            Throw(position,
                $"字段 '{fieldName}' 是属性隐藏存储，不能在规约谓词中直接读取");
        }

        if (field.IsStatic)
        {
            Throw(position, $"字段 '{fieldName}' 是静态字段；规约谓词只能读取非静态字段");
        }

        if (!field.IsPrivate)
        {
            Throw(position, $"字段 '{fieldName}' 必须是 private 才能用于规约谓词");
        }

        if (field.Kind is null)
        {
            Throw(position, $"字段 '{fieldName}' 必须显式标注 int 或 bool 类型才能用于规约谓词");
        }

        return field;
    }

    private static void CollectUsedParameters(ContractPredicate predicate, SortedSet<int> indices)
    {
        switch (predicate)
        {
            case ContractParameterPredicate parameter:
                indices.Add(parameter.ParameterIndex);
                break;
            case ContractNotPredicate not:
                CollectUsedParameters(not.Operand, indices);
                break;
            case ContractAndPredicate and:
                CollectUsedParameters(and.Left, indices);
                CollectUsedParameters(and.Right, indices);
                break;
            case ContractOrPredicate or:
                CollectUsedParameters(or.Left, indices);
                CollectUsedParameters(or.Right, indices);
                break;
            case ContractComparisonPredicate comparison:
                CollectUsedParameters(comparison.Left, indices);
                CollectUsedParameters(comparison.Right, indices);
                break;
            case ContractArithmeticPredicate arithmetic:
                CollectUsedParameters(arithmetic.Left, indices);
                if (arithmetic.Right is not null)
                    CollectUsedParameters(arithmetic.Right, indices);
                break;
        }
    }

    private static void CollectUsedFields(
        ContractPredicate predicate,
        Dictionary<string, ContractScalarKind> fieldKinds,
        ContractClassModel model)
    {
        switch (predicate)
        {
            case ContractFieldPredicate field:
                fieldKinds[field.FieldName] = field.ScalarKind;
                model.ProtectedFieldNames.Add(field.FieldName);
                break;
            case ContractNotPredicate not:
                CollectUsedFields(not.Operand, fieldKinds, model);
                break;
            case ContractAndPredicate and:
                CollectUsedFields(and.Left, fieldKinds, model);
                CollectUsedFields(and.Right, fieldKinds, model);
                break;
            case ContractOrPredicate or:
                CollectUsedFields(or.Left, fieldKinds, model);
                CollectUsedFields(or.Right, fieldKinds, model);
                break;
            case ContractComparisonPredicate comparison:
                CollectUsedFields(comparison.Left, fieldKinds, model);
                CollectUsedFields(comparison.Right, fieldKinds, model);
                break;
            case ContractArithmeticPredicate arithmetic:
                CollectUsedFields(arithmetic.Left, fieldKinds, model);
                if (arithmetic.Right is not null)
                    CollectUsedFields(arithmetic.Right, fieldKinds, model);
                break;
        }
    }

    [DoesNotReturn]
    private static void Throw(SourcePosition position, string message)
        => throw new ContractDeclarationError(position, message);

    private sealed record FunctionBindContext(
        FunctionSyntax? Syntax,
        ContractScalarKind ReturnKind,
        Dictionary<string, (int Index, ContractScalarKind Kind)> Parameters,
        ContractClassModel? ClassModel,
        bool IsStaticMethod,
        bool InvariantBinding = false,
        bool HasResultValue = true);

    private sealed record ContractFieldModel(
        string Name,
        string TypeAnnotation,
        bool IsPrivate,
        bool IsStatic,
        bool IsHidden,
        ContractScalarKind? Kind,
        SourcePosition Position);

    private sealed class ContractClassModel(ClassSyntax syntax)
    {
        public ClassSyntax Syntax { get; } = syntax;
        public string ClassName => Syntax.ClassName;
        public bool IsGeneric { get; init; }
        public bool HasInheritanceOrMixin { get; init; }
        public bool IsPlainClass => !Syntax.IsInterface && !Syntax.IsMixin && !Syntax.IsRecord &&
                                    !Syntax.IsUnion && !Syntax.IsAbstract && !IsGeneric && !HasInheritanceOrMixin;
        public Dictionary<string, ContractFieldModel> Fields { get; } = new(StringComparer.Ordinal);
        public List<(FunctionSyntax Syntax, bool IsStatic)> Methods { get; } = [];
        public List<FunctionSyntax> AsyncMethods { get; } = [];
        public HashSet<string> InstanceMethodNames { get; } = new(StringComparer.Ordinal);
        public HashSet<string> StaticMethodNames { get; } = new(StringComparer.Ordinal);
        public HashSet<string> PropertyNames { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ProtectedFieldNames { get; } = new(StringComparer.Ordinal);
        public BoundClassContract? InvariantContract { get; set; }
    }
}
