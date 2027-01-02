using System.Text;

namespace Old8Lang.Bytecode;

public partial class BytecodeFile
{
    /// <summary>写入 2.7 的被重绑定函数名段（按名字去重，保留嵌套作用域标记）。</summary>
    private void WriteReboundFunctions(BinaryWriter writer)
    {
        var groups = Functions
            .Where(static function => function.IsNameRebound || function.IsNestedRebound)
            .GroupBy(static function => function.Name, StringComparer.Ordinal)
            .Select(static group => (Name: group.Key, Nested: group.Any(static function => function.IsNestedRebound)))
            .ToList();
        writer.Write(groups.Count);
        foreach (var rebound in groups)
        {
            writer.Write(rebound.Name);
            writer.Write(rebound.Nested);
        }
    }

    private void ReadReboundFunctions(BinaryReader reader)
    {
        var reboundCount = reader.ReadInt32();
        BytecodeReadScope.CheckCount(reboundCount,
            BytecodeReadScope.Options?.MaxCollectionEntries ?? 100_000, "重绑定函数");
        var names = new Dictionary<string, bool>(StringComparer.Ordinal);
        for (var i = 0; i < reboundCount; i++)
        {
            var name = BytecodeReadScope.ReadString(reader, "元数据字符串");
            var nested = reader.ReadBoolean();
            names[name] = names.TryGetValue(name, out var existing) ? existing || nested : nested;
        }

        if (names.Count == 0) return;
        foreach (var function in Functions)
        {
            if (!names.TryGetValue(function.Name, out var nested)) continue;
            function.IsNameRebound = true;
            if (nested) function.IsNestedRebound = true;
        }
    }
}
