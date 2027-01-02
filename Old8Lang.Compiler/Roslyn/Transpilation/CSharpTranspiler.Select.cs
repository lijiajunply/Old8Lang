using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitSelect(CSharpSourceWriter writer, SelectStatement statement)
    {
        var done = "__selectDone_" + _localCounter++;
        var allClosed = "__selectAllClosed_" + _localCounter++;
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"bool {done} = false;");
        writer.WriteLine($"while (!{done})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"bool {allClosed} = true;");
        foreach (var selectCase in statement.Cases)
        {
            EmitSelectCase(writer, selectCase, done, allClosed);
        }

        if (statement.DefaultCase is not null)
        {
            writer.WriteLine($"if (!{done})");
            writer.WriteLine("{");
            writer.Indent();
            EmitBlock(writer, statement.DefaultCase);
            writer.WriteLine($"{done} = true;");
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.WriteLine($"if ({done}) break;");
        if (statement.Cases.Count > 0)
        {
            writer.WriteLine($"if ({allClosed})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlControlSignalException.ThrowAllClosed(" +
                $"{RuntimePositionExpression(statement.Position)});");
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.WriteLine("global::Old8Lang.Runtime.IlSupport.IlThreadIntrinsics.Sleep(1);");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitSelectCase(CSharpSourceWriter writer, SelectCase selectCase, string done, string allClosed)
    {
        var channelName = "__selectChannel_" + _localCounter++;
        writer.WriteLine($"if (!{done})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"int {channelName} = global::Old8Lang.AST.Expression.StaticValues.ConcurrencyResourceLangValue.ResolveResourceId(" +
            $"{EmitExpression(selectCase.ChannelExpression)}, {PositionExpression(selectCase.Position)});");
        if (selectCase.IsReceive)
        {
            var resultName = "__selectReceive_" + _localCounter++;
            writer.WriteLine(
                $"var {resultName} = global::Old8Lang.Concurrency.ResourceManager.TryReceiveChannel({channelName}, 0);");
            writer.WriteLine($"if (!{resultName}.IsChannelClosed)");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"{allClosed} = false;");
            writer.WriteLine($"if ({resultName}.Success)");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                if (!string.IsNullOrEmpty(selectCase.VariableName) && selectCase.VariableName != "_")
                {
                    var variableName = selectCase.VariableName;
                    if (FindLocal(variableName) is { } existingSlot)
                    {
                        writer.WriteLine($"{existingSlot.CSharpName} = {SlotStore(existingSlot, resultName + ".Value")};");
                    }
                    else if (_plan.TopLevel.TryGetValue(variableName, out var globalSlot))
                    {
                        writer.WriteLine(
                            EmitTopLevelAssignValue(variableName, $"{resultName}.Value") + ";");
                        writer.WriteLine($"{GlobalInitName(variableName)} = true;");
                        if (globalSlot.HasDeletion) writer.WriteLine($"{GlobalAliveName(variableName)} = true;");
                    }
                    else
                    {
                        var slot = DeclareLocal(writer, variableName);
                        writer.WriteLine($"{slot.CSharpName} = {resultName}.Value;");
                    }
                }

                EmitBlock(writer, selectCase.BlockStatement);
                writer.WriteLine($"{done} = true;");
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }

            writer.Dedent();
            writer.WriteLine("}");
        }
        else
        {
            writer.WriteLine(
                $"if (!global::Old8Lang.Concurrency.ResourceManager.IsChannelClosed({channelName}))");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"{allClosed} = false;");
            writer.WriteLine(
                $"if (global::Old8Lang.Concurrency.ResourceManager.TrySendChannel({channelName}, " +
                $"{EmitExpression(selectCase.SendValueExpression!)}, 0))");
            writer.WriteLine("{");
            writer.Indent();
            EmitBlock(writer, selectCase.BlockStatement);
            writer.WriteLine($"{done} = true;");
            writer.Dedent();
            writer.WriteLine("}");
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.Dedent();
        writer.WriteLine("}");
    }
}
