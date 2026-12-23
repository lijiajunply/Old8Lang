using System.Text;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    /// <summary>把当前类型别名表快照写进生成入口，保证独立进程加载产物时别名校验仍可用。</summary>
    private void EmitAliasSnapshotRegistrations(CSharpSourceWriter writer)
    {
        var aliases = TypeAliasRuntime.ExportAliases();
        if (aliases.Count == 0) return;

        var builder = new StringBuilder();
        builder.Append("global::Old8Lang.TypeSystem.TypeAliasRuntime.ImportAliasDescriptors(new global::Old8Lang.TypeSystem.TypeAliasRuntime.AliasDescriptor[] { ");
        foreach (var info in aliases)
        {
            builder.Append("new global::Old8Lang.TypeSystem.TypeAliasRuntime.AliasDescriptor(");
            builder.Append(CSharpLiteralEncoder.String(string.IsNullOrEmpty(info.Key) ? info.Name : info.Key)).Append(", ");
            builder.Append(CSharpLiteralEncoder.String(info.Name)).Append(", ");
            builder.Append("new string[] { ")
                .Append(string.Join(", ", info.TypeParameters.Select(CSharpLiteralEncoder.String)))
                .Append(" }, ");
            builder.Append(CSharpLiteralEncoder.String(info.TargetType)).Append(", ");
            builder.Append("new global::Old8Lang.TypeSystem.TypeAliasRuntime.LiteralDescriptor[] { ");
            builder.Append(string.Join(", ", info.Literals.Select(literal =>
                $"new global::Old8Lang.TypeSystem.TypeAliasRuntime.LiteralDescriptor({(int)literal.Kind}, " +
                $"{CSharpLiteralEncoder.String(literal.Value?.ToString() ?? string.Empty)}, " +
                $"{literal.Position.Line}, {literal.Position.Column}, " +
                $"{CSharpLiteralEncoder.String(literal.Position.FileName ?? string.Empty)})")));
            builder.Append(" }, ");
            builder.Append("new string[] { ")
                .Append(string.Join(", ", info.BroadTypes.Select(CSharpLiteralEncoder.String)))
                .Append(" }, ");
            builder.Append(info.Refinement is null
                ? "null"
                : CSharpLiteralEncoder.String(TypeAliasRuntime.FormatRefinement(info.Refinement))).Append(", ");
            builder.Append(info.IsDistinct ? "true" : "false").Append(", ");
            builder.Append(info.BaseType is null ? "null" : CSharpLiteralEncoder.String(info.BaseType)).Append(", ");
            builder.Append(CSharpLiteralEncoder.String(info.Identity)).Append(", ");
            builder.Append(info.Position.Line).Append(", ").Append(info.Position.Column).Append(", ");
            builder.Append(CSharpLiteralEncoder.String(info.Position.FileName ?? string.Empty)).Append("), ");
        }

        builder.Append("});");
        writer.WriteLine(builder.ToString());
    }
}
