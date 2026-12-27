using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeFile
{
    private static void WriteAliasSnapshots(BinaryWriter writer, IReadOnlyList<TypeSystem.TypeAliasRuntime.AliasInfo> aliases)
    {
        writer.Write(aliases.Count);
        foreach (var info in aliases)
        {
            writer.Write(string.IsNullOrEmpty(info.Key) ? info.Name : info.Key);
            writer.Write(info.Name);
            writer.Write(info.TypeParameters.Count);
            foreach (var parameter in info.TypeParameters) writer.Write(parameter);
            writer.Write(info.TargetType);
            writer.Write(info.Literals.Count);
            foreach (var literal in info.Literals)
            {
                writer.Write((int)literal.Kind);
                writer.Write(literal.Value?.GetType().Name ?? string.Empty);
                writer.Write(literal.Value?.ToString() ?? string.Empty);
                writer.Write(literal.Position.Line);
                writer.Write(literal.Position.Column);
                writer.Write(literal.Position.FileName ?? string.Empty);
            }
            writer.Write(info.BroadTypes.Count);
            foreach (var broad in info.BroadTypes) writer.Write(broad);
            writer.Write(info.Refinement is not null);
            if (info.Refinement is not null) writer.Write(TypeSystem.TypeAliasRuntime.FormatRefinement(info.Refinement));
            writer.Write(info.IsDistinct);
            writer.Write(info.BaseType ?? string.Empty);
            writer.Write(info.Identity);
            writer.Write(info.Position.Line);
            writer.Write(info.Position.Column);
            writer.Write(info.Position.FileName ?? string.Empty);
        }
    }

    private static List<TypeSystem.TypeAliasRuntime.AliasInfo> ReadAliasSnapshots(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > 100_000)
            throw new InvalidDataException($"无效的类型别名快照数量: {count}");
        var aliases = new List<TypeSystem.TypeAliasRuntime.AliasInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var key = reader.ReadString();
            var name = reader.ReadString();
            var typeParameterCount = reader.ReadInt32();
            if (typeParameterCount is < 0 or > 1_000)
                throw new InvalidDataException($"无效的类型参数数量: {typeParameterCount}");
            var typeParameters = new List<string>(typeParameterCount);
            for (var index = 0; index < typeParameterCount; index++)
                typeParameters.Add(reader.ReadString());

            var targetType = reader.ReadString();
            var literalCount = reader.ReadInt32();
            if (literalCount is < 0 or > 10_000)
                throw new InvalidDataException($"无效的字面量约束数量: {literalCount}");
            var literals = new List<Old8Lang.AST.Statement.TypeAliasLiteralConstraint>(literalCount);
            for (var index = 0; index < literalCount; index++)
            {
                var kind = (Old8Lang.Syntax.LiteralKind)reader.ReadInt32();
                var valueType = reader.ReadString();
                var valueText = reader.ReadString();
                var literalPosition = new SourcePosition(reader.ReadInt32(), reader.ReadInt32(),
                    EmptyToNull(reader.ReadString()));
                object? value = kind switch
                {
                    Old8Lang.Syntax.LiteralKind.Int => int.Parse(valueText, System.Globalization.CultureInfo.InvariantCulture),
                    Old8Lang.Syntax.LiteralKind.Bool => bool.Parse(valueText),
                    Old8Lang.Syntax.LiteralKind.String => valueText,
                    _ => valueText
                };
                _ = valueType;
                literals.Add(new Old8Lang.AST.Statement.TypeAliasLiteralConstraint(kind, value, literalPosition));
            }

            var broadCount = reader.ReadInt32();
            if (broadCount is < 0 or > 10_000)
                throw new InvalidDataException($"无效的基础类型约束数量: {broadCount}");
            var broadTypes = new List<string>(broadCount);
            for (var index = 0; index < broadCount; index++)
                broadTypes.Add(reader.ReadString());

            var hasRefinement = reader.ReadBoolean();
            var refinementText = hasRefinement ? reader.ReadString() : null;
            var isDistinct = reader.ReadBoolean();
            var baseTypeText = reader.ReadString();
            var identity = reader.ReadString();
            var position = new SourcePosition(reader.ReadInt32(), reader.ReadInt32(),
                EmptyToNull(reader.ReadString()));
            var refinement = refinementText is not null
                ? TypeSystem.TypeAliasRuntime.ParseRefinement(refinementText, position)
                : null;
            aliases.Add(new TypeSystem.TypeAliasRuntime.AliasInfo(
                name, typeParameters, targetType, literals, broadTypes, refinement, isDistinct,
                string.IsNullOrEmpty(baseTypeText) ? null : baseTypeText, identity, position)
            {
                Key = key
            });
        }

        return aliases;
    }
}
