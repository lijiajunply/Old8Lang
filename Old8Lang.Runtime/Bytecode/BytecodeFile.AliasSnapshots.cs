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
        BytecodeReadScope.CheckCount(count,
            BytecodeReadScope.Options?.MaxCollectionEntries ?? 100_000, "类型别名快照");
        var aliases = new List<TypeSystem.TypeAliasRuntime.AliasInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var key = BytecodeReadScope.ReadString(reader, "元数据字符串");
            var name = BytecodeReadScope.ReadString(reader, "元数据字符串");
            var typeParameterCount = reader.ReadInt32();
            BytecodeReadScope.CheckCount(typeParameterCount,
                Math.Min(1_000, BytecodeReadScope.Options?.MaxCollectionEntries ?? 1_000), "类型参数");
            var typeParameters = new List<string>(typeParameterCount);
            for (var index = 0; index < typeParameterCount; index++)
                typeParameters.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));

            var targetType = BytecodeReadScope.ReadString(reader, "元数据字符串");
            var literalCount = reader.ReadInt32();
            BytecodeReadScope.CheckCount(literalCount,
                Math.Min(10_000, BytecodeReadScope.Options?.MaxCollectionEntries ?? 10_000), "字面量约束");
            var literals = new List<Old8Lang.AST.Statement.TypeAliasLiteralConstraint>(literalCount);
            for (var index = 0; index < literalCount; index++)
            {
                var kind = (Old8Lang.Syntax.LiteralKind)reader.ReadInt32();
                var valueType = BytecodeReadScope.ReadString(reader, "元数据字符串");
                var valueText = BytecodeReadScope.ReadString(reader, "元数据字符串");
                var literalPosition = new SourcePosition(reader.ReadInt32(), reader.ReadInt32(),
                    EmptyToNull(BytecodeReadScope.ReadString(reader, "元数据字符串")));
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
            BytecodeReadScope.CheckCount(broadCount,
                Math.Min(10_000, BytecodeReadScope.Options?.MaxCollectionEntries ?? 10_000), "基础类型约束");
            var broadTypes = new List<string>(broadCount);
            for (var index = 0; index < broadCount; index++)
                broadTypes.Add(BytecodeReadScope.ReadString(reader, "元数据字符串"));

            var hasRefinement = reader.ReadBoolean();
            var refinementText = hasRefinement ? BytecodeReadScope.ReadString(reader, "元数据字符串") : null;
            var isDistinct = reader.ReadBoolean();
            var baseTypeText = BytecodeReadScope.ReadString(reader, "元数据字符串");
            var identity = BytecodeReadScope.ReadString(reader, "元数据字符串");
            var position = new SourcePosition(reader.ReadInt32(), reader.ReadInt32(),
                EmptyToNull(BytecodeReadScope.ReadString(reader, "元数据字符串")));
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
