using System.Text.Json;
using System.Text.Json.Serialization;
using Old8Lang.AST.Statement;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// 字节码持久化用的规约契约编解码器（与外部导出格式分离，保证内部字段完整往返）。
/// </summary>
public static class ContractCodec
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>序列化函数契约与可选所属类不变量为单个 JSON 文本；均为空时返回 null。</summary>
    public static string? SerializeFunctionPayload(BoundFunctionContract? contract, BoundClassContract? ownerContract)
    {
        if (contract is null && ownerContract is null)
        {
            return null;
        }

        var payload = new FunctionPayloadDto
        {
            Function = contract is null ? null : ToDto(contract),
            Owner = ownerContract is null ? null : ToDto(ownerContract)
        };
        return JsonSerializer.Serialize(payload, Options);
    }

    /// <summary>从函数载荷 JSON 恢复函数契约与所属类不变量。</summary>
    public static (BoundFunctionContract? Function, BoundClassContract? Owner) DeserializeFunctionPayload(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, null);
        }

        FunctionPayloadDto? payload;
        try
        {
            payload = JsonSerializer.Deserialize<FunctionPayloadDto>(json, Options);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"无效的函数规约字节码元数据: {ex.Message}", ex);
        }

        return (payload?.Function is null ? null : FromDto(payload.Function),
            payload?.Owner is null ? null : FromDto(payload.Owner));
    }

    /// <summary>序列化类型不变量契约；无契约时返回 null。</summary>
    public static string? SerializeClassContract(BoundClassContract? contract)
        => contract is null ? null : JsonSerializer.Serialize(ToDto(contract), Options);

    /// <summary>从类不变量 JSON 恢复契约。</summary>
    public static BoundClassContract? DeserializeClassContract(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var dto = JsonSerializer.Deserialize<ClassContractDto>(json, Options);
            return dto is null ? null : FromDto(dto);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"无效的类型不变量字节码元数据: {ex.Message}", ex);
        }
    }

    private static FunctionContractDto ToDto(BoundFunctionContract contract) => new()
    {
        FunctionName = contract.FunctionName,
        QualifiedName = contract.QualifiedName,
        ReturnType = contract.ReturnType,
        ReturnKind = contract.ReturnKind,
        Parameters = [.. contract.Parameters.Select(p => new ParameterDto
        {
            Name = p.Name,
            Kind = p.Kind,
            Index = p.Index
        })],
        Clauses = [.. contract.Clauses.Select(ToDto)],
        UsedParameterIndices = [.. contract.UsedParameterIndices],
        OldFieldKinds = contract.OldFieldKinds.ToDictionary(pair => pair.Key, pair => pair.Value),
        HasImplicitThis = contract.HasImplicitThis,
        OwnerClassName = contract.OwnerClassName,
        IsConstructor = contract.IsConstructor,
        HasResultValue = contract.HasResultValue,
        Declaration = ToDto(contract.DeclarationPosition)
    };

    private static ClassContractDto ToDto(BoundClassContract contract) => new()
    {
        ClassName = contract.ClassName,
        Invariants = [.. contract.Invariants.Select(ToDto)],
        FieldKinds = contract.FieldKinds.ToDictionary(p => p.Key, p => p.Value),
        Declaration = ToDto(contract.DeclarationPosition)
    };

    private static ClauseDto ToDto(BoundContractClause clause) => new()
    {
        Kind = clause.Kind,
        KindIndex = clause.KindIndex,
        OverallIndex = clause.OverallIndex,
        Predicate = ToDto(clause.Predicate),
        Position = ToDto(clause.Position),
        EndPosition = ToDto(clause.EndPosition),
        Text = clause.Text
    };

    private static PositionDto ToDto(SourcePosition position) => new()
    {
        Line = position.Line,
        Column = position.Column,
        File = position.FileName
    };

    private static SourcePosition ToPosition(PositionDto? dto) =>
        dto is null ? default : new SourcePosition(dto.Line, dto.Column, dto.File);

    private static PredicateDto ToDto(ContractPredicate predicate)
    {
        switch (predicate)
        {
            case ContractLiteralPredicate literal:
                return new PredicateDto
                {
                    Kind = literal.Value.Kind == ContractScalarKind.Int ? "int" : "bool",
                    IntValue = literal.Value.Kind == ContractScalarKind.Int ? literal.Value.IntValue : null,
                    BoolValue = literal.Value.Kind == ContractScalarKind.Bool ? literal.Value.BoolValue : null,
                    Position = ToDto(literal.Position)
                };
            case ContractParameterPredicate parameter:
                return new PredicateDto
                {
                    Kind = "param",
                    Index = parameter.ParameterIndex,
                    Name = parameter.ParameterName,
                    ScalarKind = parameter.ScalarKind,
                    Position = ToDto(parameter.Position)
                };
            case ContractResultPredicate result:
                return new PredicateDto
                {
                    Kind = "result",
                    ScalarKind = result.ScalarKind,
                    Position = ToDto(result.Position)
                };
            case ContractFieldPredicate field:
                return new PredicateDto
                {
                    Kind = "field",
                    Name = field.FieldName,
                    ScalarKind = field.ScalarKind,
                    Position = ToDto(field.Position)
                };
            case ContractNotPredicate not:
                return new PredicateDto
                {
                    Kind = "not",
                    Operand = ToDto(not.Operand),
                    Position = ToDto(not.Position)
                };
            case ContractAndPredicate and:
                return new PredicateDto
                {
                    Kind = "and",
                    Left = ToDto(and.Left),
                    Right = ToDto(and.Right),
                    Position = ToDto(and.Position)
                };
            case ContractOrPredicate or:
                return new PredicateDto
                {
                    Kind = "or",
                    Left = ToDto(or.Left),
                    Right = ToDto(or.Right),
                    Position = ToDto(or.Position)
                };
            case ContractOldFieldPredicate oldField:
                return new PredicateDto
                {
                    Kind = "old",
                    Name = oldField.FieldName,
                    ScalarKind = oldField.ScalarKind,
                    Position = ToDto(oldField.Position)
                };
            case ContractArithmeticPredicate arithmetic:
                return new PredicateDto
                {
                    Kind = arithmetic.Operator switch
                    {
                        ContractArithmeticOperator.Add => "add",
                        ContractArithmeticOperator.Subtract => "sub",
                        ContractArithmeticOperator.Multiply => "mul",
                        _ => "neg"
                    },
                    Left = ToDto(arithmetic.Left),
                    Right = arithmetic.Right is null ? null : ToDto(arithmetic.Right),
                    Position = ToDto(arithmetic.Position)
                };
            case ContractComparisonPredicate comparison:
                return new PredicateDto
                {
                    Kind = comparison.Operator switch
                    {
                        ContractComparisonOperator.Equal => "eq",
                        ContractComparisonOperator.NotEqual => "ne",
                        ContractComparisonOperator.Greater => "gt",
                        ContractComparisonOperator.Less => "lt",
                        ContractComparisonOperator.GreaterEqual => "ge",
                        _ => "le"
                    },
                    Left = ToDto(comparison.Left),
                    Right = ToDto(comparison.Right),
                    Position = ToDto(comparison.Position)
                };
            default:
                throw new InvalidDataException($"未知的规约谓词类型: {predicate.GetType().Name}");
        }
    }

    private static ContractPredicate FromDto(PredicateDto dto)
    {
        var position = ToPosition(dto.Position);
        switch (dto.Kind)
        {
            case "int":
                return new ContractLiteralPredicate(ContractScalar.FromInt(dto.IntValue ?? 0), position);
            case "bool":
                return new ContractLiteralPredicate(ContractScalar.FromBool(dto.BoolValue ?? false), position);
            case "param":
                return new ContractParameterPredicate(dto.Index ?? 0, dto.Name ?? string.Empty,
                    dto.ScalarKind ?? ContractScalarKind.Int, position);
            case "result":
                return new ContractResultPredicate(dto.ScalarKind ?? ContractScalarKind.Int, position);
            case "field":
                return new ContractFieldPredicate(dto.Name ?? string.Empty,
                    dto.ScalarKind ?? ContractScalarKind.Int, position);
            case "old":
                return new ContractOldFieldPredicate(dto.Name ?? string.Empty,
                    dto.ScalarKind ?? ContractScalarKind.Int, position);
            case "add":
            case "sub":
            case "mul":
            case "neg":
            {
                var arithmeticOp = dto.Kind switch
                {
                    "add" => ContractArithmeticOperator.Add,
                    "sub" => ContractArithmeticOperator.Subtract,
                    "mul" => ContractArithmeticOperator.Multiply,
                    _ => ContractArithmeticOperator.Negate
                };
                return new ContractArithmeticPredicate(arithmeticOp,
                    FromDto(dto.Left ?? throw new InvalidDataException("算术谓词缺少左操作数")),
                    dto.Right is null ? null : FromDto(dto.Right), position);
            }
            case "not":
                return new ContractNotPredicate(FromDto(dto.Operand ??
                    throw new InvalidDataException("not 谓词缺少操作数")), position);
            case "and":
                return new ContractAndPredicate(FromDto(dto.Left ??
                    throw new InvalidDataException("and 谓词缺少左操作数")),
                    FromDto(dto.Right ?? throw new InvalidDataException("and 谓词缺少右操作数")), position);
            case "or":
                return new ContractOrPredicate(FromDto(dto.Left ??
                    throw new InvalidDataException("or 谓词缺少左操作数")),
                    FromDto(dto.Right ?? throw new InvalidDataException("or 谓词缺少右操作数")), position);
            case "eq":
            case "ne":
            case "gt":
            case "lt":
            case "ge":
            case "le":
            {
                var op = dto.Kind switch
                {
                    "eq" => ContractComparisonOperator.Equal,
                    "ne" => ContractComparisonOperator.NotEqual,
                    "gt" => ContractComparisonOperator.Greater,
                    "lt" => ContractComparisonOperator.Less,
                    "ge" => ContractComparisonOperator.GreaterEqual,
                    _ => ContractComparisonOperator.LessEqual
                };
                return new ContractComparisonPredicate(op,
                    FromDto(dto.Left ?? throw new InvalidDataException("比较谓词缺少左操作数")),
                    FromDto(dto.Right ?? throw new InvalidDataException("比较谓词缺少右操作数")), position);
            }
            default:
                throw new InvalidDataException($"未知的规约谓词种类: '{dto.Kind}'");
        }
    }

    private static BoundContractClause FromDto(ClauseDto dto) => new()
    {
        Kind = dto.Kind,
        KindIndex = dto.KindIndex,
        OverallIndex = dto.OverallIndex,
        Predicate = FromDto(dto.Predicate ?? throw new InvalidDataException("子句缺少谓词")),
        Position = ToPosition(dto.Position),
        EndPosition = ToPosition(dto.EndPosition),
        Text = dto.Text ?? string.Empty
    };

    private static BoundFunctionContract FromDto(FunctionContractDto dto) => new()
    {
        FunctionName = dto.FunctionName ?? string.Empty,
        QualifiedName = dto.QualifiedName ?? dto.FunctionName ?? string.Empty,
        ReturnType = dto.ReturnType ?? ContractScalar.KindName(dto.ReturnKind),
        ReturnKind = dto.ReturnKind,
        Parameters = [.. (dto.Parameters ?? []).Select(p => new ContractParameterInfo(
            p.Name ?? string.Empty, p.Kind, p.Index))],
        Clauses = [.. (dto.Clauses ?? []).Select(FromDto)],
        UsedParameterIndices = dto.UsedParameterIndices ?? [],
        OldFieldKinds = dto.OldFieldKinds ?? new Dictionary<string, ContractScalarKind>(StringComparer.Ordinal),
        HasImplicitThis = dto.HasImplicitThis,
        OwnerClassName = dto.OwnerClassName,
        IsConstructor = dto.IsConstructor,
        HasResultValue = dto.HasResultValue,
        DeclarationPosition = ToPosition(dto.Declaration)
    };

    private static BoundClassContract FromDto(ClassContractDto dto) => new()
    {
        ClassName = dto.ClassName ?? string.Empty,
        Invariants = [.. (dto.Invariants ?? []).Select(FromDto)],
        FieldKinds = dto.FieldKinds ?? new Dictionary<string, ContractScalarKind>(StringComparer.Ordinal),
        DeclarationPosition = ToPosition(dto.Declaration)
    };

    private sealed class FunctionPayloadDto
    {
        public FunctionContractDto? Function { get; set; }
        public ClassContractDto? Owner { get; set; }
    }

    private sealed class FunctionContractDto
    {
        public string? FunctionName { get; set; }
        public string? QualifiedName { get; set; }
        public string? ReturnType { get; set; }
        public ContractScalarKind ReturnKind { get; set; }
        public List<ParameterDto>? Parameters { get; set; }
        public List<ClauseDto>? Clauses { get; set; }
        public List<int>? UsedParameterIndices { get; set; }
        public Dictionary<string, ContractScalarKind>? OldFieldKinds { get; set; }
        public bool HasImplicitThis { get; set; }
        public string? OwnerClassName { get; set; }
        public bool IsConstructor { get; set; }
        public bool HasResultValue { get; set; }
        public PositionDto? Declaration { get; set; }
    }

    private sealed class ClassContractDto
    {
        public string? ClassName { get; set; }
        public List<ClauseDto>? Invariants { get; set; }
        public Dictionary<string, ContractScalarKind>? FieldKinds { get; set; }
        public PositionDto? Declaration { get; set; }
    }

    private sealed class ParameterDto
    {
        public string? Name { get; set; }
        public ContractScalarKind Kind { get; set; }
        public int Index { get; set; }
    }

    private sealed class ClauseDto
    {
        public ContractClauseKind Kind { get; set; }
        public int KindIndex { get; set; }
        public int OverallIndex { get; set; }
        public PredicateDto? Predicate { get; set; }
        public PositionDto? Position { get; set; }
        public PositionDto? EndPosition { get; set; }
        public string? Text { get; set; }
    }

    private sealed class PredicateDto
    {
        public string? Kind { get; set; }
        public int? IntValue { get; set; }
        public bool? BoolValue { get; set; }
        public int? Index { get; set; }
        public string? Name { get; set; }
        public ContractScalarKind? ScalarKind { get; set; }
        public PositionDto? Position { get; set; }
        public PredicateDto? Operand { get; set; }
        public PredicateDto? Left { get; set; }
        public PredicateDto? Right { get; set; }
    }

    private sealed class PositionDto
    {
        public int Line { get; set; }
        public int Column { get; set; }
        public string? File { get; set; }
    }
}
